using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LedgeRPG.Scaled;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Self-test for the brick-chunk demo (BrickChunkDemo.unity). Round 8 checks walking on the cube terrain: cells
    /// on walkable surfaces, Walk and Blocked links, the bridge over the tunnel, the cutaway and the provisional
    /// costs. Round 9 adds turning the view and the wheel-linked coarse view. Round 10 grows the board to 15 x 12
    /// columns round the round-8 scene and makes the wheel change what a CELL is: fine hexes, parents (7 hexes) and
    /// grandparents (49 hexes), each coarse cell with its list of surfaces (BrickScales). It is inert unless the
    /// process was launched with --brickchunk-selftest, so a normal launch never runs it.
    ///
    /// Legs, in order:
    ///  1. Layout: every solid cube of BrickTerrain.Round10Board is drawn, filling exactly its own cell in its tier;
    ///     face-sharing cubes meet; none overlap; each wears its terrain tint and the shipped URP material. The walk
    ///     grid has the board's 181 cells; the round-8 scene's 13 designed cells are among them, two of them at column
    ///     [1,2] (tunnel f1, bridge f5), with its 28 links.
    ///  2. Overlay: every cell outlined at its own floor, each edge in its style (level, step, ledge), each quad on
    ///     its hexagon edge at the right height.
    ///  3. Hovers, through a virtual Input System mouse and the demo's own picking (a ray against the real cubes):
    ///     the bridge deck, then the tunnel under a cutaway at floor 3 (the shallowest cut that shows it). Each time
    ///     the lit outline, the lit neighbours (only the cells you can walk to) and the HUD must match the rules.
    ///  4. Cutaway, through a virtual keyboard (C, V): it shows and hides exactly the cubes and cells it should (and
    ///     the marker with its floor, the HUD saying so), and every press leaves the marker's position, spent cost and
    ///     step count unchanged (A2: a view costs nothing).
    ///  5. Movement: a 13-click session through production code. Before each click the hovered preview is read
    ///     (link kind and cost, as the HUD shows it); after it, the walker. A step taken must spend exactly the
    ///     preview; a refused one must change nothing. Every attempt is recorded in the report's steps table.
    ///     After the refused hop up to the bridge, a probe clicks the bridge again and presses C on the very next
    ///     frame, through the real handlers: no red refusal outline may be left on the floor that cut hides.
    ///  The HUD's two text blocks must each sit on their dark backing panel (round 8 review: contrast).
    ///  7. Scales (round 10, as amended: 2 x 2 x 2 per scale), with the marker on the bridge deck after step 9, through
    ///     the zoom controller's real wheel handler. At the parent and the grandparent scale: the terrain is drawn in
    ///     that scale's own blocks (whole blocks under the cut), every cell at its display height, the scale's hexagons
    ///     (pitch 4, 8) laid on every shown floor exactly as BrickScales projects them; pointing at the deck and, under
    ///     a cut at floor 2, at the tunnel floor picks the cell by that scale's pitch, names the right one of its
    ///     surfaces and the fine hex, and outlines that surface's true footprint; a click does not move (the provisional
    ///     choice). The terrain drawn is counted at one viewpoint both ways. Back in through every scale: the fine state
    ///     is exactly as before.
    ///  8. Turn (round 9), after the session: a middle-drag, then Q, E, Page Up, Page Down and R through the virtual
    ///     devices: the camera turns and tilts within its clamps, nothing is spent and nothing is clicked; R returns
    ///     exactly to the zoom pose; turned, the parent scale is shown and captured; in a turned view a step and a
    ///     refusal behave as in the session. Turned and tilted to the top, the wheel zooms out to Scale2 and back: the
    ///     turn and the tilt asked for are kept, and back at Scale0 the camera is exactly where it was.
    ///  6. Render (only with a graphics device, i.e. not under -nographics): frames through the demo camera into a
    ///     RenderTexture; each gets a magenta count; the scanned frames also get a missing-geometry scan and a line
    ///     scan (fine outlines; at a coarse scale its glyph lines and the scale below), on extra renders with a black
    ///     background (the one with the lines is saved as *-scan.png). Hover and click frames carry a small crosshair at
    ///     the virtual pointer, drawn into the PNG after analysis: the demo itself draws no cursor.
    ///
    /// Writes JSON to the path after --brickchunk-selftest-out and PNGs to the directory after
    /// --brickchunk-selftest-capture. Quits with 0 on PASS, nonzero on any failed check.
    [DefaultExecutionOrder(-10000)]
    public sealed class BrickChunkSelfTest : MonoBehaviour
    {
        /// Round 19: the end-turn key's name (BrickControls.EndTurnKey: Enter), for the check labels and the report.
        private static string EK => BrickControls.EndTurnKey;

        public const string FlagArg = "--brickchunk-selftest";
        public const string OutArg = "--brickchunk-selftest-out";
        public const string CaptureArg = "--brickchunk-selftest-capture";

        private const string LogPrefix = "[BrickChunkSelfTest] ";
        private const float TimeoutSeconds = 900f; // round 14: orders walked frame by frame, eight steps, two moves at five of them
        private const int ProbeFrames = 5;
        private const int CaptureWidth = 1280;
        private const int CaptureHeight = 720;

        private const int ExitPass = 0;
        private const int ExitCheckFailed = 1;
        private const int ExitSetupFailed = 2;
        private const int ExitTimeout = 3;
        private const int ExitException = 4;

        // The round-8 scene's cells, as designed (BrickTerrain.Round8Demo).
        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);
        private static readonly WalkCell Deck = C(1, 2, 5);
        private static readonly WalkCell TunnelCell = C(1, 2, 1);
        private static readonly WalkCell RoadSouth = C(1, 1, 1);
        private static readonly WalkCell RoadNorth = C(1, 3, 1);
        private static readonly WalkCell WayDown = C(1, 0, 2);
        private static readonly WalkCell RampWest = C(0, 2, 4);
        private static readonly WalkCell RampEast = C(2, 2, 4);
        private static readonly WalkCell Rubble = C(2, 1, 3);
        private static readonly WalkCell[] DesignedCells =
        {
            C(0, 0, 3), WayDown, C(2, 0, 3),
            C(0, 1, 3), RoadSouth, Rubble,
            RampWest, TunnelCell, Deck, RampEast,
            C(0, 3, 3), RoadNorth, C(2, 3, 3),
        };

        // Round 10's board, as designed (BrickTerrain.Round10Board; LedgeRPG.BrickChunks.Tests pins the same numbers).
        // Round 11: the coarse scales' terrain meshes at start (no cut), as BrickScaleMesh derives them from this board
        // (after review: tops cut at the tier planes, a cliff winning at four corners).
        private const int ParentMeshCubes = 68, GrandparentMeshCubes = 15; // round 11: the board's own (round 14 adds the ring's)
        private HashSet<WalkCell> _startCells;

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
            public string file;
            public bool withHud;
            public int width;
            public int height;
            public int cutawayLayer;
            public int magentaPixels;
            public int distinctColours;
            public string pointerPixel = "";
            public string note = "";
            public string scanFile = "";
            public List<SampleRecord> samples = new List<SampleRecord>();
        }

        /// One attempted step: the numbers behind "preview equals actual" and "a refusal changes nothing".
        /// Round 13: one visual step as the ladder probe found it (counts are counts; buildMs is one spot timing).
        [Serializable]
        private sealed class LadderRecord
        {
            public int step;
            public long visualFactor;
            public int gameplayScale;
            public long gameplayFactor;
            public string ratio;
            public float cameraDistance;
            public float distanceOverX4;
            public float nearClip;
            public float farClip;
            public int groundPoints;
            public int groundTriangles;
            public int visualHexes;
            public int boardTriangles;
            public int worldTriangles;
            public double spacing;
            public float markerPixels;
            public int visualSegments;
            public int lineVertices;
            public int renderersEnabled;
            public double buildMs;
            public double stepChangeMs;
            public string frame = "";
        }

        /// Round 14: one click or the end-turn key as the order saw it, and the marker's walk, frame by frame.
        [Serializable]
        private sealed class OrderRecord
        {
            public string label, view, kind, from, destination, stopCell, before, after, animFrames = "";
            public int pathSteps, pathTenths, turnsForecast, walkedSteps, walkedTenths, tier, allowance, animSamples, animInBetween;
            public int animDistinctInBetween;  // round 14 correction pass: distinct marker places among the in-between frames
            public bool arrived;
            public float animSeconds;
        }

        /// Round 14 correction pass: one leg of the three-turn probe (the click, or one end-turn press), as the walker and the marker did it.
        [Serializable]
        private sealed class ThreeTurnLeg
        {
            public string kind, from, stop, frames = "";
            public int turnBefore, turnAfter, walkedSteps, walkedTenths, ordersArrivedAfter, animSamples, animInBetween, animDistinctInBetween, picturesTaken;
            public bool arrived, hasOrderAfter, picturesBetweenAndApart;
        }

        /// Round 14 correction pass (the owner's acceptance wording: "click a 3-turn destination once -> visibly animate segment to stop 1,
        /// wait, next explicit advance -> stop 2; next -> stop 3, exactly once"): the click, the two end-turn presses, and what each walked.
        [Serializable]
        private sealed class ThreeTurnRecord
        {
            public string view = "", from = "", destination = "", forecast = "", stops = "", previewLabels = "", selection = "", stills = "";
            public int turnAtClick, movementAtClickTenths, allowanceTenths, forecastTurns;
            public bool pass;
            public List<ThreeTurnLeg> legs = new List<ThreeTurnLeg>();
        }

        /// Round 14 A.6: one hover at an overview step: the aimed point, the drawn hit, the hex lit and this test's own answer.
        [Serializable]
        private sealed class IdentityRecord
        {
            public int step, outlineCorners;
            public string probe, cell, expected, aimedCell, destination;
            public double px, pz, hx, hy, hz, aimToHit, cubeCentreDx, cubeCentreDz, cubeSide, outlineMaxOff;
            public bool match;
        }

        /// Round 14 C.4: a move at a step, as measured in this run (the route's own steps and costs; the turns it took).
        [Serializable]
        private sealed class RateRecord
        {
            public string step, from, to, mix, kind;
            public int leg, tier, allowance, steps, tenths, turnsUsed, turnsForecastAtClick, firstTurnLeft, planExpanded, planComponentProbe;
            public double planMs;
        }

        /// Round 13: a route as checked (CheckRoute): its stops and its labels where they were drawn.
        [Serializable]
        private sealed class RouteRecord
        {
            public string label;
            public string plan;
            public string stops;
            public string labels;
        }

        [Serializable]
        private sealed class StepRecord
        {
            public int index;
            public string kind;                // round 12: "move" or "end turn"
            public string scale;               // the scale the move was made at
            public int pathSteps;              // the path's steps (a refusal: the refused path's)
            public string path;
            public int remainingBeforeTenths;  // this turn's movement before and after
            public int remainingAfterTenths;
            public int turn;
            public string from;
            public string to;
            public string terrain;
            public string previewKind;
            public int previewTenths;
            public int actualTenths;
            public int accumulatedTenths;
            public bool accepted;
            public string reason;
            public string before;
            public string after;
            public int cutawayLayer;
            public bool hudShowedPreview;
            public bool hudShowedResult;
            public string view;
        }

        /// One view change: the A2 check that it moved and spent nothing.
        [Serializable]
        private sealed class ViewRecord
        {
            public string key;
            public int cutBefore;
            public int cutAfter;
            public string before;
            public string after;
            public bool unchanged;
        }

        /// The terrain drawn from one viewpoint, both ways (round 9; round 10: once per coarse scale). Counts of what is
        /// submitted for drawing (enabled renderers inside the camera's view, and their triangles), and of what each
        /// scale reasons about; not a timing, a frame rate or a memory figure.
        [Serializable]
        private sealed class MetricRecord
        {
            public string scale = "";
            public string zoomLevel = "";
            public string viewpoint = "";
            public int fineRenderers;
            public int fineTriangles;
            public int coarseRenderers;
            public int coarseTriangles;
            public int coarseMeshes;          // the scale's terrain meshes at this cut: one per cube that has terrain (generated)
            public int coarseMeshesInView;    // of those, enabled and touching the view frustum (drawn)
            public int coarseTrianglesTotal;  // all the scale's terrain triangles at this cut
            public int meshSetsBuilt;         // (scale, cut) meshes derived and kept so far in this run
            public int fineCells;
            public int coarseCells;
            public int coarseSurfaces;
            public int coarseLinePieces;
            public string fineNote = "";
            public string coarseNote = "";
            public string method =
                "At the scale's camera pose, with nothing turned: counted once as drawn (the scale's terrain meshes), then with the " +
                "terrain switched to the fine cubes by the self-test, the camera unmoved. A renderer counts when it is enabled " +
                "and its bounds touch the camera's view frustum.";
        }

        /// Round 10: a click at a coarse scale (my provisional choice: it never moves, never refuses).
        [Serializable]
        private sealed class ClickRecord
        {
            public string scale;
            public string target;
            public string surface;
            public string before;
            public string after;
            public bool unchanged;
            public string hud;
        }

        /// Round 10 review (Codex's blocker): one target's floor as a coarse scale draws it, pointed at from points chosen
        /// from the drawn geometry (not by any picker), each checked against what the demo hovers.
        [Serializable]
        private sealed class DisplayedPickRecord
        {
            public string scale;
            public string view;           // which pose and cut the points were aimed in (round 11: the turned and tilted view added)
            public string target;
            public string cutaway;
            public double displayHeight;
            public string drawnAs;        // where the target's drawn top is: "its own top" or "a merged top" (grandparent LOD)
            public int candidates;        // a 4 x 4 grid over its chunk column at its display height (+ Codex's point for the parent deck)
            public int inView;            // projected inside the screen
            public int unobstructed;      // Unity's physics (MeshColliders of the drawn meshes) meets the point first along the camera ray
            public int picked;            // the demo hovered the target there, with the hexagon's cell, the owned surface and the hit at that point
            public int cubeHolds;         // of those, the lit cube held the hit point (none lit for a cell off the board): round 11 review
            public int preReviewWrong;    // of those points, how many the ray against the fine cubes (round 10's first rule) resolves elsewhere
            public string failures = "";
        }

        [Serializable]
        private sealed class Report
        {
            // Round 19: /14: the end-turn key is BrickControls.EndTurnKey (Enter), its order records are kind "end-turn" (were "space"),
            // and every end of turn first presses the reserved key (Space) and checks it changed nothing.
            public string schema = "brickchunk-selftest/14";
            public string result = "FAIL";
            public int exitCode = -1;
            public string failureReason = "";
            public string unityVersion;
            public bool isBatchMode;
            public string graphicsDevice;
            public string commandLine;
            public string scenePath;
            public int chunkRows;
            public int chunkColumns;
            public int chunks;
            public int cubes;
            public string tiers = "";
            public float pitch;
            public float cubeEdge;
            public string faceContacts = "";
            public string cells = "";
            public string floors = "";
            public int walkLinks;
            public string outline = "";
            public string costProvenance = "";
            public string costTable = "";
            public string sourced =
                "A2, an inherited constraint on future design (HANDOFF-TO-LEDGE-RPG-TRACK-B-20261207.md:294, :298-305): the " +
                "first move after a zoom is priced on the actual path walked from the exact, unsnapped position; nothing snaps; " +
                "the rules are 3D and a flat map is a view; switching view costs nothing; the UI shows what flattening hides.";
            public string exercised =
                "Round 15: W/A/S/D pan the view's focus relative to the view (it then settles on the ground in the middle, the camera at the zoom " +
                "pose's own offset from it); the middle-drag, Q/E and Page Up/Down turn and tilt round it; the wheel zooms over it (x128 to x1 and " +
                "back over a 39-cube summit); F centres the unit as drawn; R is home; L switches turn-based (the default) and live (an order walks " +
                "on through its turn stops, each stop starting the next turn as " + EK + " would), the same route walked both ways and switched " +
                "mid-route. Round 14: one click commits the whole route to a destination (over budget too); this turn's part is walked at once and each " +
                "" + EK + " (a new turn at the time tier of the zoom on screen: 8.0, 16.0 or 128.0) walks the next; Esc or a right-click cancels. " +
                "Correction pass: at x4 one click on a destination exactly three turns away, then two " + EK + " presses, walked to its three numbered " +
                "stops and arrived once (threeTurn); the hex identity probed at x8 as at x16 .. x128. " +
                "Round 12's terms still hold for the pricing: a unit stands on whole cells; a " +
                "click moves it along the cheapest walkable path to the cell (Scale0) or to the hex's centre (a coarse scale), each " +
                "step charged the provisional rate of the cell stepped onto, one nominal step whether level or one cube up or down; " +
                "one movement pool per turn, in tenths, spent step by step (a step is indivisible); only a destination with no path is refused; " +
                "" + EK + " is the only refresh. Not modelled: distance within a cell, per-metre pricing. Checked directly: nothing snaps, " +
                "no view change (cut, turn, tilt, zoom) moves the unit or touches its movement, a refusal changes nothing, the preview " +
                "is the plan a click carries out, and the HUD names both floors of a column.";
            public string flashCutProbe = "";
            public string scaleProbe = "";
            public string movesProbe = "";
            public string ownCellProbe = "";   // round 12 review (Codex B1)
            public string tierProbe = "";      // round 12 review (Codex B2)
            public string routeProbe = "";     // round 13: the numbered multi-turn route
            public string ladderProbe = "";    // round 13: the visual steps x1 .. x128 and the gameplay scales they show
            public string ladderTable = "";    // round 13: BrickScaleLadder.LadderTable(), logged
            public string designTable = "";    // round 13: BrickScaleLadder.DesignTable(), logged
            public List<LadderRecord> ladder = new List<LadderRecord>();
            public string timeTierTable = "";   // round 14: BrickScaleLadder.TimeTierTable(), logged
            public string boundaryProbe = "";   // round 14 B: the route across the old edge
            public string threeTurnProbe = "";  // round 14 correction pass: one click, two end-turn presses, three numbered stops
            public ThreeTurnRecord threeTurn = new ThreeTurnRecord();
            public string worldNumbers = "";    // round 14: the world, the detail region, the start's spot timings
            public List<OrderRecord> orders = new List<OrderRecord>();
            public List<IdentityRecord> identity = new List<IdentityRecord>();
            public List<RateRecord> rates = new List<RateRecord>();
            public List<string> nesting = new List<string>();  // round 14 review (Codex 3): fixed points across the steps
            public string panProbe = "";       // round 15: the pan, the orbit round the new centre, the zoom over it, picking there
            public List<string> pan = new List<string>();      // round 15: the pan probe step by step, with its numbers
            public string modeProbe = "";      // round 15 (Amendment 2): turn-based and live, the same route both ways, switches mid-route
            public ModeRecord modeRecord = new ModeRecord();
            public List<RouteRecord> routes = new List<RouteRecord>();
            public string hiddenDestinationProbe = "";  // round 12 review (Codex, AGY: the cutaway can hide the destination)
            public string scales = "";
            public string turnProbe = "";
            public List<MetricRecord> metrics = new List<MetricRecord>();
            public List<StepRecord> extraSteps = new List<StepRecord>();
            public List<ClickRecord> coarseClicks = new List<ClickRecord>();
            public List<DisplayedPickRecord> displayedPicking = new List<DisplayedPickRecord>();
            public string materialSource = "";
            public string baseShader = "";
            public bool baseShaderSupported;
            public string screen = "";
            public string pickingRule =
                "PICKING: the pointer's camera ray against the real cubes (BrickWalkPicking), skipping cubes hidden by " +
                "the cutaway; only a top face is a place; the cell is the hexagon containing the hit point at that floor, " +
                "else the hit cube's own column at that floor, else nothing. At a coarse scale (round 11): the same ray against " +
                "the triangles that scale draws (BrickScaleMesh.Pick, front faces only, the cutaway's slice included); only a " +
                "floor's top is a place; a merged top resolves to the floor under the hit point.";
            public string pointerPath =
                "InputSystem.QueueStateEvent(virtual Mouse / Keyboard) -> Mouse.current / Keyboard.current -> " +
                "BrickChunkBootstrap.Update (keys C/V -> cutaway; Camera.ScreenPointToRay -> BrickWalkPicking.Pick at Scale0, BrickScaleMesh.Pick at a coarse scale -> " +
                "hover, preview (BrickWalker.Plan); click -> BrickWalker.TryMove; " + EK + " -> BrickWalker.EndTurn; wheel read here, inverted, " +
                "-> ScaleZoomController.SetScale)";
            public string hoverPlan = "";
            public int inputUpdatesInProbe;
            public string inputPump = "";
            public List<StepRecord> steps = new List<StepRecord>();
            public List<ViewRecord> viewChanges = new List<ViewRecord>();
            public int sessionSpentTenths;
            public int sessionSteps;
            public string sessionDistinctCosts = "";
            public bool renderCaptured;
            public string renderSkippedReason = "";
            public List<FrameRecord> frames = new List<FrameRecord>();
            public int checksPassed;
            public int checksFailed;
            public List<CheckRecord> checks = new List<CheckRecord>();
            public List<CheckRecord> observations = new List<CheckRecord>();
            public List<string> errorsLogged = new List<string>();
            public int framesElapsed;
            public float realtimeSeconds;
        }

        private readonly Report _report = new Report();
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

        private BrickChunkBootstrap _boot;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private Camera _cam;
        private RenderTexture _pickingTarget;
        private bool _render;

        private static bool CanRender =>
            SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return; // normal launches: nothing happens

            var go = new GameObject(nameof(BrickChunkSelfTest));
            DontDestroyOnLoad(go);
            var selfTest = go.AddComponent<BrickChunkSelfTest>();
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

        /// The session (round 12, multi-step moves and a turn's movement): every action, in order (BrickMovementTests pins the
        /// same numbers), with the cutaway level to use (NoCut, or the layer to cut at), the frame to take afterwards, if any,
        /// and whether the flash-then-cut probe follows it. A move: the target clicked, whether it is made, its path's cost in
        /// tenths and steps (a refusal names the same path's cost), the refusal's reason. EndTurn: the end-turn key, nothing clicked.
        /// The turn's movement is 8.0; the end-turn key is the only refresh.
        private static readonly (WalkCell target, bool arrives, int cut, string frame, bool endTurn)[] Session =
        {
            (RoadSouth, true, 2, null, false),                                   // down into the sunken road: arrives at once
            (TunnelCell, true, 2, "step-tunnel", false),                         // into the tunnel: arrives at once, 5.0 left
            (Deck, false, BrickWalkPicking.NoCut, "order-deck", false),         // round by the ramp, 5.3 > 5.0: walks to stop 1 and waits
            (default, true, BrickWalkPicking.NoCut, "order-deck-arrived", true), // the end-turn key: walks on to the deck, arrives exactly once
        };

        private IEnumerator Run()
        {
            _report.unityVersion = Application.unityVersion;
            _report.isBatchMode = Application.isBatchMode;
            _report.graphicsDevice = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName;
            Log($"enabled; unity={Application.unityVersion} batchmode={Application.isBatchMode} gfx={_report.graphicsDevice}");

            // Headless accommodations, only under the flag (see LedgeRPGSelfTest for why).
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
            yield return null; // let the first Update and HUD refresh run
            _cam = _boot.ViewCamera;
            if (!Guard(CheckLayout, ExitSetupFailed)) yield break;
            _shadow = new BrickWalker(new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList()), BrickChunkBootstrap.MarkerStart);
            if (!Guard(CheckOverlay, ExitCheckFailed)) yield break;

            _step = "input-probe";
            _mouse = InputSystem.AddDevice<Mouse>("BrickChunkSelfTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("BrickChunkSelfTestKeyboard");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < ProbeFrames && !_finished; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (_finished) yield break;
            _report.inputUpdatesInProbe = updates;
            if (updates == 0)
            {
                _manualPump = true;
                InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";

            if (!Guard(PrepareScreen, ExitCheckFailed)) yield break;

            // Park the pointer off the board, then check nothing is lit.
            _step = "pointer-parked";
            QueueMouse(OffBoardPoint());
            yield return null;
            yield return null;
            if (_finished) yield break;
            if (!Guard(() => CheckCleared("pointer parked off the board"), ExitCheckFailed)) yield break;

            bool render = CanRender && !string.IsNullOrEmpty(_captureDir);
            _render = render;
            if (render)
            {
                _step = "render-overview";
                if (!Guard(() => Capture("overview", false, OverviewSamples(), null, ScanScene), ExitCheckFailed)) yield break;
                if (!Guard(() => Capture("overview", true, null), ExitCheckFailed)) yield break;
            }
            else
            {
                _report.renderSkippedReason = !CanRender
                    ? "no graphics device (launched with -nographics): nothing is drawn, so this run cannot check colour"
                    : "no " + CaptureArg + " directory was given";
                Log("render leg skipped: " + _report.renderSkippedReason);
            }

            // The bridge deck, cutaway off.
            _step = "hover-bridge";
            var aim = AimAt(Deck);
            _report.hoverPlan += $"bridge deck {Deck} at {Point(aim)}";
            if (!Guard(() => CheckAimable(Deck, aim), ExitCheckFailed)) yield break;
            QueueMouse(aim.Value.screen);
            yield return null;
            yield return null;
            if (_finished) yield break;
            if (!Guard(() => CheckHover(Deck, new[] { RampWest, RampEast }), ExitCheckFailed)) yield break;
            if (render && !Guard(() => Capture("bridge-hover", true, HoverSamples(Deck, aim.Value.world), aim.Value.world), ExitCheckFailed)) yield break;

            // The cutaway, through the keyboard: C cuts one floor deeper each press, down to floor 3, which shows the
            // tunnel (round 10's board has floors up to 7, so that takes four presses: 6, 5, 4, 3).
            _step = "cutaway";
            QueueMouse(OffBoardPoint());
            yield return null;
            yield return null;
            while (_boot.CutawayLayer != 3)
            {
                var before = Triple();
                int cutBefore = _boot.CutawayLayer;
                int expected = _boot.NextCutDown(cutBefore);
                yield return PressKey(Key.C);
                if (_finished) yield break;
                if (!Guard(() => CheckView("C", before, cutBefore, expected), ExitCheckFailed)) yield break;
                if (expected < 3) break;
            }
            if (!Guard(() => CheckCutaway(3), ExitCheckFailed)) yield break;
            if (render && !Guard(() => Capture("cutaway", false, null, null, ScanScene), ExitCheckFailed)) yield break;

            // The tunnel, under the cutaway.
            _step = "hover-tunnel";
            aim = AimAt(TunnelCell);
            _report.hoverPlan += $"; tunnel {TunnelCell} at {Point(aim)} (cutaway at floor 3)";
            if (!Guard(() => CheckAimable(TunnelCell, aim), ExitCheckFailed)) yield break;
            QueueMouse(aim.Value.screen);
            yield return null;
            yield return null;
            if (_finished) yield break;
            if (!Guard(() => CheckHover(TunnelCell, new[] { RoadSouth, RoadNorth }), ExitCheckFailed)) yield break;
            if (render && !Guard(() => Capture("tunnel-hover-cutaway", true, HoverSamples(TunnelCell, aim.Value.world), aim.Value.world), ExitCheckFailed)) yield break;

            // One floor deeper: floor 2 hides the ground's top layer, the clearer view into the road and tunnel.
            _step = "cutaway-f2";
            QueueMouse(OffBoardPoint());
            yield return null;
            yield return null;
            {
                var before = Triple();
                int cutBefore = _boot.CutawayLayer;
                yield return PressKey(Key.C);
                if (_finished) yield break;
                if (!Guard(() => CheckView("C", before, cutBefore, 2), ExitCheckFailed)) yield break;
            }
            if (!Guard(() => CheckCutaway(2), ExitCheckFailed)) yield break;
            if (render && !Guard(() => Capture("cutaway-f2", false, null, null, ScanScene), ExitCheckFailed)) yield break;

            // The movement session (round 14: orders), every click and the end-turn key through production code, each checked against an
            // independent walker given the same clicks and end-turn presses (the shadow), every part walked watched frame by frame.
            for (int i = 0; i < Session.Length; i++)
            {
                var s = Session[i];
                _step = $"session-{i + 1}-{s.target}";
                while (_boot.CutawayLayer != s.cut)
                {
                    var key = s.cut == BrickWalkPicking.NoCut ? Key.V : Key.C;
                    var before = Triple();
                    int cutBefore = _boot.CutawayLayer;
                    int expected = key == Key.V ? BrickWalkPicking.NoCut : _boot.NextCutDown(cutBefore);
                    yield return PressKey(key);
                    if (_finished) yield break;
                    if (!Guard(() => CheckView(key == Key.V ? "V" : "C", before, cutBefore, expected), ExitCheckFailed)) yield break;
                }
                if (s.endTurn)
                {
                    yield return EndTurnStep(i + 1, "", s.frame);
                    if (_finished) yield break;
                }
                else
                {
                    var attempt = new AttemptState { Index = i + 1, Target = s.target, ExpectArrive = s.arrives, Frame = s.frame };
                    if (s.target == Deck)
                    {
                        attempt.MidWalk = MidWalkClampedWheelAndEmptyClick;
                        attempt.MidWalkLabel = "a wheel notch up at x1 (no finer step) and a click on no hex";
                    }
                    yield return Attempt(attempt);
                    if (_finished) yield break;
                    if (!Guard(() => CheckAttempt(attempt), ExitCheckFailed)) yield break;
                    if (render && s.frame != null)
                    {
                        _step = "render-" + s.frame;
                        if (!Guard(() => Capture(s.frame, true, null, attempt.World), ExitCheckFailed)) yield break;
                    }
                    if (!s.arrives)
                    {
                        yield return NoAutoAdvance($"session {i + 1}: the order to {s.target} waits at its first stop", 1.2f);
                        if (_finished) yield break;
                    }
                }
                if (i + 1 == ScaleProbeAfterStep)
                {
                    yield return ScaleProbe();
                    if (_finished) yield break;
                }
            }
            if (!Guard(CheckSessionTotals, ExitCheckFailed)) yield break;
            yield return TurnLeg();
            if (_finished) yield break;
            yield return MovesProbe();     // round 12's moves at x2 and x4, as orders (round 14)
            if (_finished) yield break;
            yield return RouteProbe();     // round 13's numbered route; round 14: committed, cancelled, reissued, view-only inputs
            if (_finished) yield break;
            yield return ThreeTurnProbe(); // round 14 correction pass: one click, two end-turn presses, the three numbered stops; then back
            if (_finished) yield break;
            yield return ModeProbe();      // round 15 (Amendment 2): turn-based / live, the same route both ways, switches mid-route; then home
            if (_finished) yield break;
            yield return BoundaryProbe();  // round 14 B: a committed route across the old board's edge, and the seam in pictures
            if (_finished) yield break;
            yield return LadderProbe();    // round 14: x1 .. x128: one actionable grid, the world's LOD, movement and time tiers
            if (_finished) yield break;
            yield return PanProbe();       // round 15: W/A/S/D pan, keyboard and middle-drag orbit, zoom over the new centre, picking there
            if (_finished) yield break;

            _step = "pointer-off-board";
            QueueMouse(OffBoardPoint());
            yield return null;
            yield return null;
            if (_finished) yield break;
            if (!Guard(() => CheckCleared("pointer moved off the board"), ExitCheckFailed)) yield break;

            if (render)
            {
                _step = "render-closeup";
                if (!Guard(CaptureCloseUp, ExitCheckFailed)) yield break;
            }

            _step = "done";
            Finish(ExitPass, "");
        }

        /// Round 12: every field of the walker, so "changes nothing" covers the pool and the turn too (a view change, a
        /// refusal, a planning hover). Kept under round 8's name; the first three fields are round 8's triple.
        private readonly struct WalkerState : IEquatable<WalkerState>
        {
            public readonly WalkCell pos;
            public readonly int spent, steps, moves, turn, remaining;
            public WalkerState(WalkCell pos, int spent, int steps, int moves, int turn, int remaining)
            {
                this.pos = pos; this.spent = spent; this.steps = steps; this.moves = moves; this.turn = turn; this.remaining = remaining;
            }
            public bool Equals(WalkerState o) => pos == o.pos && spent == o.spent && steps == o.steps && moves == o.moves && turn == o.turn && remaining == o.remaining;
            public override bool Equals(object obj) => obj is WalkerState o && Equals(o);
            public override int GetHashCode() => pos.GetHashCode() ^ (spent * 397) ^ (steps * 31) ^ (moves * 17) ^ (turn * 7) ^ remaining;
            public static bool operator ==(WalkerState a, WalkerState b) => a.Equals(b);
            public static bool operator !=(WalkerState a, WalkerState b) => !a.Equals(b);
        }

        private WalkerState Triple() => new WalkerState(_boot.MarkerCell, _boot.SpentTenths, _boot.Steps, _boot.Moves, _boot.Turn, _boot.RemainingTenths);

        private static string Show(WalkerState t) =>
            $"({t.pos}, spent {BrickTerrainCosts.Format(t.spent)}, {t.steps} steps, {t.moves} moves, turn {t.turn}, {BrickTerrainCosts.Format(t.remaining)} left)";

        private static string Point((Vector2 screen, Vector3 world)? aim) =>
            aim.HasValue ? $"({F(aim.Value.world.x)}, {F(aim.Value.world.y)}, {F(aim.Value.world.z)})" : "nowhere visible";

        // ------------------------------------------------------------------ layout and overlay

        private bool CheckLayout()
        {
            _step = "layout";
            var scene = SceneManager.GetActiveScene();
            var terrain = _boot.Terrain;
            var grid = _boot.BoardGrid; // round 14: the board alone, as rounds 8-13 had it; the detail grid holds it unchanged (below)
            _report.scenePath = scene.path;
            _report.chunkRows = _boot.ChunkRows;
            _report.chunkColumns = _boot.ChunkColumns;
            _report.chunks = grid.Columns.Count;
            _report.cubes = _boot.CubeCount;
            _report.pitch = _boot.CellSize;
            _report.cubeEdge = _boot.CubeEdge;
            _report.costProvenance = BrickTerrainCosts.Provenance;
            _report.costTable = string.Join(", ", BrickTerrainCosts.Table.Select(p => $"{BrickTerrainCosts.NameOf(p.Key)} {BrickTerrainCosts.Format(p.Value)}"));

            Check("active scene is BrickChunkDemo.unity", (scene.path ?? "").EndsWith("BrickChunkDemo.unity", StringComparison.Ordinal), scene.path);
            Check($"board of {_boot.ChunkColumns} x {_boot.ChunkRows} chunk columns (round 10: 15 x 12 round the round-8 scene)",
                grid.Columns.Count == _boot.ChunkColumns * _boot.ChunkRows && grid.Columns.Count == 180, grid.Columns.Count + " columns");
            Check("every solid cube of BrickTerrain.Round10Board is drawn", _boot.CubeCount == terrain.Count && terrain.Count == 2584,
                $"{_boot.CubeCount} renderers for {terrain.Count} cubes");

            var baseMaterial = PaperMaterials.Base;
            _report.materialSource = PaperMaterials.Source;
            _report.baseShader = baseMaterial.shader != null ? baseMaterial.shader.name : "null";
            _report.baseShaderSupported = baseMaterial.shader != null && baseMaterial.shader.isSupported;

            const float eps = 1e-4f;
            float p = _boot.CellSize;
            int missing = 0, misplaced = 0, wrongTint = 0, wrongMaterial = 0;
            var tiers = new SortedSet<int>();
            var boxes = new List<Bounds>();
            foreach (var cube in terrain.SortedCubes())
            {
                tiers.Add(BrickTerrain.TierOf(cube.Y));
                if (!_boot.TryGetCubeRenderer(cube, out var r)) { missing++; continue; }
                var b = r.bounds;
                boxes.Add(b);
                bool fills = Mathf.Abs(b.min.x - cube.X * p) <= eps && Mathf.Abs(b.max.x - (cube.X + 1) * p) <= eps &&
                             Mathf.Abs(b.min.y - cube.Y * p) <= eps && Mathf.Abs(b.max.y - (cube.Y + 1) * p) <= eps &&
                             Mathf.Abs(b.min.z - cube.Z * p) <= eps && Mathf.Abs(b.max.z - (cube.Z + 1) * p) <= eps;
                if (!fills) misplaced++;
                terrain.TryGetKind(cube, out var kind);
                if (!SameColour(PaperMaterials.GetColor(r), BrickChunkBootstrap.TerrainTint(kind))) wrongTint++;
                if (r.sharedMaterial != baseMaterial) wrongMaterial++;
            }
            _report.tiers = "chunk tiers " + string.Join(", ", tiers) + " (layers 2t and 2t+1)";
            Check("every cube has a renderer", missing == 0, missing + " missing");
            Check("every cube fills exactly its own cell of the cube grid, in every tier (no gaps)", misplaced == 0,
                misplaced + " misplaced; " + _report.tiers);
            Check("every cube wears its terrain kind's tint", wrongTint == 0, wrongTint + " wrong");
            Check("every cube uses the URP material shipped under Resources",
                wrongMaterial == 0 && _report.materialSource.StartsWith("Resources/", StringComparison.Ordinal),
                $"{wrongMaterial} on another material; source {_report.materialSource}; shader {_report.baseShader}");

            // Face-sharing cubes meet over the whole face, in every tier and across chunk borders.
            int meet = 0, apart = 0;
            var steps = new[] { new Vector3Int(1, 0, 0), new Vector3Int(0, 1, 0), new Vector3Int(0, 0, 1) };
            foreach (var cube in terrain.SortedCubes())
            {
                if (!_boot.TryGetCubeRenderer(cube, out var ra)) continue;
                foreach (var d in steps)
                {
                    var other = new BrickCube(cube.X + d.x, cube.Y + d.y, cube.Z + d.z);
                    if (!_boot.TryGetCubeRenderer(other, out var rb)) continue;
                    Bounds a = ra.bounds, b = rb.bounds;
                    bool meets = true;
                    for (int k = 0; k < 3; k++)
                        meets &= d[k] != 0
                            ? Mathf.Abs(b.min[k] - a.max[k]) <= eps
                            : Mathf.Abs(b.min[k] - a.min[k]) <= eps && Mathf.Abs(b.max[k] - a.max[k]) <= eps;
                    if (meets) meet++;
                    else apart++;
                }
            }
            _report.faceContacts = $"face-sharing pairs {meet + apart}; meeting within {eps} world units: {meet}";
            Check("every pair of face-sharing cubes meets over the whole shared face", apart == 0 && meet > 0, _report.faceContacts);
            int overlapping = 0;
            for (int i = 0; i < boxes.Count; i++)
                for (int j = i + 1; j < boxes.Count; j++)
                {
                    var o = Vector3.Min(boxes[i].max, boxes[j].max) - Vector3.Max(boxes[i].min, boxes[j].min);
                    if (o.x > eps && o.y > eps && o.z > eps) overlapping++;
                }
            Check("no two cubes overlap", overlapping == 0, $"{overlapping} of {boxes.Count * (boxes.Count - 1) / 2} pairs overlap");

            // The walk grid comes from the cubes and is the designed one.
            _report.cells = string.Join(" ", grid.Cells);
            _report.floors = string.Join(",", grid.Floors);
            _report.walkLinks = grid.Cells.Sum(c => grid.WalkLinksFrom(c).Count);
            _startCells = new HashSet<WalkCell>(grid.Cells);
            var block = new HashSet<BrickChunk>(BrickTerrain.DemoColumnsList());
            Check("the walkable cells derived from the cubes: 181 on the board, and in the round-8 scene exactly its 13 designed ones",
                grid.Cells.Count == 181 && new HashSet<WalkCell>(grid.Cells.Where(c => block.Contains(c.Column))).SetEquals(DesignedCells),
                $"{grid.Cells.Count} cells; in the round-8 scene: {string.Join(" ", grid.Cells.Where(c => block.Contains(c.Column)))}");
            var bridgeColumn = grid.CellsIn(new BrickChunk(1, 2));
            Check("one horizontal position carries two walkable surfaces: the tunnel floor (f1) and the bridge deck (f5)",
                bridgeColumn.Count == 2 && bridgeColumn[0] == TunnelCell && bridgeColumn[1] == Deck,
                string.Join(", ", bridgeColumn.Select(c => BrickChunkBootstrap.CellName(c, grid))));
            Check("between them is solid: layer 3 rock and layer 4 timber over two cubes of tunnel air",
                BrickChunkLayout.CellsOf(new BrickChunk(1, 2)).All(f =>
                    terrain.IsSolid(f.X, 0, f.Z) && !terrain.IsSolid(f.X, 1, f.Z) && !terrain.IsSolid(f.X, 2, f.Z) &&
                    terrain.IsSolid(f.X, 3, f.Z) && terrain.IsSolid(f.X, 4, f.Z)), "column [1,2]");
            int blockLinks = grid.Cells.Where(c => block.Contains(c.Column)).Sum(c => grid.WalkLinksFrom(c).Count(l => block.Contains(l.To.Column)));
            Check("878 walk links on the board; inside the round-8 scene its 28 (14 pairs, both ways), all others blocked",
                _report.walkLinks == 878 && blockLinks == 28, $"{_report.walkLinks} walk links, {blockLinks} inside the round-8 scene");

            // Round 14: the board inside one world: the detail grid (the board and a ring of BrickWorld.RingColumns chunk columns,
            // as real cubes) holds the board's cells and links exactly; the world beyond continues it.
            var detail = _boot.Grid;
            var world = _boot.World;
            int boardLinksInDetail = 0;
            bool boardSame = true;
            foreach (var column in grid.Columns)
            {
                if (!detail.CellsIn(column).SequenceEqual(grid.CellsIn(column))) boardSame = false;
                foreach (var cell in grid.CellsIn(column))
                    foreach (var link in detail.WalkLinksFrom(cell))
                        if (world.IsBoard(link.To.Column)) boardLinksInDetail++;
            }
            var (dminC, dmaxC, dminR, dmaxR) = world.DetailRange;
            _report.worldNumbers = $"detail columns {dminC}..{dmaxC} x {dminR}..{dmaxR}: {detail.Columns.Count} columns, {detail.Cells.Count} cells, " +
                                   $"{world.DetailTerrain.Count} cubes ({terrain.Count} on the board); floors {string.Join(",", detail.Floors)}; world bound +-{BrickWorld.HalfExtentColumns} " +
                                   $"chunk columns; spot timings (one run each, ms): world {_boot.WorldBuildMs:0.0}, levels {_boot.LevelsBuildMs:0.0}, ring mesh {_boot.RingMeshBuildMs:0.0}, " +
                                   $"far ground {_boot.FarGroundBuildMs:0.0}; far ground {(_boot.FarGrid != null ? _boot.FarGrid.DrawnTriangles : 0)} triangles";
            Log("world: " + _report.worldNumbers);
            Check("round 14: the board sits inside one world unchanged: the detail grid (board and ring) holds exactly the board's cells, with its 878 links among them",
                boardSame && boardLinksInDetail == 878 && detail.Columns.Count == (dmaxC - dminC + 1) * (dmaxR - dminR + 1), _report.worldNumbers);
            Check("round 14: the ring's cubes are drawn as one mesh and the far ground beyond the detail region as another, at x1",
                _boot.RingCubesRenderer.enabled && _boot.FarGroundRenderer.enabled && _boot.FarGrid != null && _boot.FarGrid.DrawnTriangles > 0, "");
            var renderers = _boot.GetComponentsInChildren<Renderer>(true);
            Check("nothing else exists to draw at Scale0: the board's cubes, 3 grid meshes, 2 coarse-line meshes, 3 highlight meshes, the lit-cube mesh, " +
                  "the route's two lines and its underpass line (x8 out), the committed route's line, the marker, the ring's cubes and the far ground " +
                  "(a coarse scale's terrain meshes, and the sampled world's, are made when first shown)",
                renderers.Length == _boot.CubeCount + 16 && _boot.TerrainMeshRenderers.Count == 0,
                $"{renderers.Length} renderers for {_boot.CubeCount} cubes; {_boot.TerrainMeshRenderers.Count} terrain meshes");
            var pm = _boot.MeshOf(BrickScale.Parent, BrickWalkPicking.NoCut);
            var gm = _boot.MeshOf(BrickScale.Grandparent, BrickWalkPicking.NoCut);
            Check($"both coarse scales' terrain is derived from the fine cubes as meshes, one per cube, over the board and the ring alike " +
                  $"(parent {pm.Triangles.Count} triangles in {pm.ByCube.Count} cubes; grandparent {gm.Triangles.Count} in {gm.ByCube.Count}, {gm.MergedGroups.Count} merged tops); none is drawn at Scale0",
                pm.ByCube.Count > ParentMeshCubes && pm.MergedGroups.Count == 0 && gm.ByCube.Count > GrandparentMeshCubes && gm.MergedGroups.Count > 0 &&
                _boot.TerrainScale == BrickScale.Fine && _boot.ZoomLevel == ScaleLevel.Scale0,
                $"parent {pm.Triangles.Count} triangles in {pm.ByCube.Count} cubes; grandparent {gm.Triangles.Count} in {gm.ByCube.Count}, {gm.MergedGroups.Count} merged tops");
            var parents = _boot.LevelOf(BrickScale.Parent);
            var grands = _boot.LevelOf(BrickScale.Grandparent);
            _report.scales = $"fine: {grid.Cells.Count} cells on {grid.Columns.Count} hexes (pitch 2); parents (2x2x2 chunks, pitch 4): " +
                             $"{parents.Cells.Count} ({parents.Cells.Count(parents.IsComplete)} whole), {parents.Surfaces.Count} surfaces, " +
                             $"terrain {pm.Triangles.Count} triangles in {pm.ByCube.Count} cube meshes; grandparents (2x2x2 parents, pitch 8): {grands.Cells.Count} " +
                             $"({grands.Cells.Count(grands.IsComplete)} whole), {grands.Surfaces.Count} surfaces, terrain {gm.Triangles.Count} triangles in " +
                             $"{gm.ByCube.Count} cube meshes ({gm.MergedGroups.Count} merged tops)";
            Check("the scales are derived at start over the detail grid (round 10's 48 parents and 15 grandparents of the board among them)",
                parents.Cells.Count > 48 && grands.Cells.Count > 15 && grid.Columns.All(c => parents.IsOnBoard(parents.CellOf(c)) && grands.IsOnBoard(grands.CellOf(c))), _report.scales);
            if (CanRender)
                Check("URP/Lit is supported on this graphics device", _report.baseShaderSupported, SystemInfo.graphicsDeviceType.ToString());

            string status = _boot.StatusText.text ?? "";
            var unlisted = BrickTerrainCosts.Table.Where(p => !status.Contains($"{BrickTerrainCosts.NameOf(p.Key)} {BrickTerrainCosts.Format(p.Value)}"))
                                                  .Select(p => p.Key.ToString()).ToList();
            Check("HUD labels the sizes and costs PROVISIONAL - not inherited, awaiting owner review, and lists every cost in the table",
                status.Contains(BrickTerrainCosts.Provenance) && unlisted.Count == 0,
                (unlisted.Count > 0 ? "missing: " + string.Join(", ", unlisted) + "; " : "") + Shown(status));
            Log($"costs: {BrickTerrainCosts.Provenance}: {_report.costTable}; step {BrickWalkGrid.MaxStep}, headroom {BrickWalkGrid.Headroom}");
            Check("HUD states the walking rule and that the cutaway is a view that costs nothing",
                status.Contains("1-cube step") && status.Contains("2 cubes of headroom") && status.Contains("Views (cut, pan, turn, zoom) cost nothing"),
                Shown(status));
            Check("HUD says column [1,2] has two floors", status.Contains("[1,2] has 2 cells: f1 and f5"), Shown(status));
            string help0 = _boot.HelpText.text ?? "";
            Check("round 12/14: the HUD says the wheel's direction (up in, down out), a turn's movement at each time tier (8.0, 16.0, 128.0, provisional) " +
                  "and that " + EK + " ends the turn; and, for the unit, turn 1 at time tier 0 with 8.0 of 8.0 left, the zoom only drawing, selected",
                status.Contains("Wheel: up zooms in, down zooms out.") && status.Contains("Movement a turn: tier 0 8.0, tier 1 16.0, tier 2 128.0\n  (provisional). " + EK + ": end the turn.") &&
                help0.Contains("TIME: turn 1, time tier 0 (zooms x1-x8): a turn = 1 base turn (8.0 movement).") && help0.Contains("THIS TURN: 8.0 of 8.0 movement left.") &&
                help0.Contains("ZOOM: visual step 0 = x1: drawing only (moves nothing, spends nothing).") && help0.Contains("Selected."),
                Shown(status) + " | " + Excerpt(help0, "TIME"));
            Check("HUD lists the turn controls, the hexes and what is drawn",
                status.Contains("Pan: W/A/S/D. Turn/tilt: middle-drag, Q/E, PgUp/PgDn.") && status.Contains("R: view home. F: to the unit. L: live/turn-based.") && status.Contains($"Hexes: FINE (chunk columns), pitch 2:\n  181 cells on the board, {detail.Cells.Count} with the ring.") &&
                status.Contains("Terrain: 2584 board cubes + the ring's cubes (one mesh),"), Shown(status));
            CheckHudPanels("at start");
            Check("the marker starts on [1,0] f2, nothing spent, no steps",
                _boot.MarkerCell == BrickChunkBootstrap.MarkerStart && _boot.SpentTenths == 0 && _boot.Steps == 0, Show(Triple()));
            return true;
        }

        /// PRESENTATION, cutaway off: every cell outlined at its own floor in the right style, each edge once.
        private bool CheckOverlay()
        {
            _step = "overlay";
            var grid = _boot.Grid;
            var drawn = _boot.GridEdgesDrawn;
            var expected = grid.OutlineEdges(null);
            int level = drawn.Count(e => e.Style == WalkEdgeStyle.Level), step = drawn.Count(e => e.Style == WalkEdgeStyle.Step),
                ledge = drawn.Count(e => e.Style == WalkEdgeStyle.Ledge);
            _report.outline = $"{level} level, {step} step (dashed), {ledge} ledge (heavy); {drawn.Count} edges drawn";
            Check("with the cutaway off, every cell is outlined: the edges drawn are BrickWalkGrid.OutlineEdges",
                drawn.Select(e => (e.Edge, e.Cell, e.Style)).SequenceEqual(expected.Select(e => (e.Edge, e.Cell, e.Style))), _report.outline);
            // Round 14: inside the board every edge keeps round 8's style; at the old edge the style is the world's (a walk across it is
            // a level line or a step mark, not a ledge: no fence drawn where you can walk, none hidden where you cannot).
            var board = _boot.BoardGrid;
            var world = _boot.World;
            int inside = 0, insideSame = 0, seamLevel = 0, seamStep = 0, seamLedge = 0, seamWrong = 0;
            foreach (var e in drawn)
            {
                if (!world.IsBoard(e.Cell.Column)) continue;
                var across = BrickHexGrid.NeighbourAcross(e.Cell.Column, e.Index);
                if (world.IsBoard(across))
                {
                    inside++;
                    if (board.StyleOf(e.Cell, e.Index) == e.Style) insideSame++;
                    continue;
                }
                bool walks = grid.CellsIn(across).Any(o => world.Classify(e.Cell, o).IsWalk);
                if (e.Style == WalkEdgeStyle.Level) seamLevel++; else if (e.Style == WalkEdgeStyle.Step) seamStep++; else seamLedge++;
                if (walks == (e.Style == WalkEdgeStyle.Ledge)) seamWrong++;
            }
            _report.outline += $"; on the board: {inside} edges inside it (round 8's styles kept: {insideSame}); at the old edge {seamLevel} level, {seamStep} step, {seamLedge} ledge";
            Check($"inside the board every edge keeps round 8's style ({inside} edges); at the old edge ({seamLevel + seamStep + seamLedge} edges) a walkable crossing is drawn " +
                  "as a level line or step mark, a cliff as a ledge: no fence drawn where you can walk, none missing where you cannot",
                inside > 0 && insideSame == inside && seamWrong == 0 && seamLevel + seamStep > 0, _report.outline);
            Check("nothing drawn twice at the same height", drawn.Select(e => (e.Edge, e.Cell.Floor)).Distinct().Count() == drawn.Count, "");
            Check("where floors differ, the edge is a ledge mark, never a plain line: every level edge has the same floor across it",
                drawn.Where(e => e.Style == WalkEdgeStyle.Level).All(e =>
                    grid.CellsIn(BrickHexGrid.NeighbourAcross(e.Cell.Column, e.Index)).Any(c => c.Floor == e.Cell.Floor)), "");

            string levelDetail = CheckSegments(_boot.GridLevelRenderer, drawn.Where(e => e.Style == WalkEdgeStyle.Level), 0f, false,
                                               BrickChunkBootstrap.GridLineWidth, out bool levelOk);
            string stepDetail = CheckSegments(_boot.GridStepRenderer, drawn.Where(e => e.Style == WalkEdgeStyle.Step), BrickChunkBootstrap.StepLift, true,
                                              BrickChunkBootstrap.GridLineWidth, out bool stepOk);
            string ledgeDetail = CheckSegments(_boot.GridLedgeRenderer, drawn.Where(e => e.Style == WalkEdgeStyle.Ledge), BrickChunkBootstrap.LedgeLift, false,
                                               BrickChunkBootstrap.LedgeLineWidth, out bool ledgeOk);
            Check("every outline quad lies along its hexagon edge at its own cell's floor plus the lift",
                levelOk && stepOk && ledgeOk, $"level: {levelDetail}; step: {stepDetail}; ledge: {ledgeDetail}");

            var overlay = new Renderer[]
            {
                _boot.GridLevelRenderer, _boot.GridStepRenderer, _boot.GridLedgeRenderer, _boot.NeighbourHexRenderer,
                _boot.HoverHexRenderer, _boot.RefusedHexRenderer, _boot.BelowLinesRenderer, _boot.CellLinesRenderer, _boot.CubeHighlightRenderer,
                _boot.PathLineRenderer, _boot.PathLaterLineRenderer, _boot.OrderLineRenderer, _boot.PathUnderRenderer,
            };
            Check("the overlay meshes use the shipped URP material (PaperMaterials) and cast and receive no shadows",
                overlay.All(r => r.sharedMaterial == PaperMaterials.Base &&
                                 r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off && !r.receiveShadows),
                string.Join(", ", overlay.Select(r => r.name)));
            Check("before anything is hovered or refused, the highlight meshes are hidden (the lit cube and the planned path too)",
                !_boot.HoverHexRenderer.enabled && !_boot.NeighbourHexRenderer.enabled && !_boot.RefusedHexRenderer.enabled && !_boot.CubeHighlightRenderer.enabled &&
                !_boot.PathLineRenderer.enabled && !_boot.PathLaterLineRenderer.enabled && _boot.RouteLabelsShown.Count == 0 &&
                !_boot.OrderLineRenderer.enabled && _boot.OrderLabelsShown.Count == 0 && !_boot.PathUnderRenderer.enabled, "");
            string status0 = _boot.StatusText.text ?? "";
            Check("round 13: the view starts at visual step 0 (x1), showing gameplay scale 0 (x1), and the HUD says so with the exact ratio",
                _boot.VisualStep == 0 && _boot.GameplayScale == 0 && !_boot.IsOverview && status0.Contains(_boot.LadderText()) &&
                status0.Contains("visual step 0 of 0-7 = x1 (binary LOD)") && status0.Contains("gameplay scale 0 = x1 (decimal)") &&
                status0.Contains("hex / space = 1 / 1 = 1 (exact)"), Excerpt(status0, "SCALES"));
            Check("round 12: the unit starts selected, on its exact start, turn 1 with a whole turn's movement, and this scene reads the wheel itself " +
                  "(the shared zoom controller's own wheel reading is switched off; its code is untouched)",
                _boot.UnitSelected && _boot.MarkerCell == BrickChunkBootstrap.MarkerStart && _boot.Turn == 1 &&
                _boot.RemainingTenths == BrickWalker.AllowanceTenths && _boot.Moves == 0 && _boot.WheelReadHere,
                $"selected {_boot.UnitSelected}; {_boot.MarkerCell}; turn {_boot.Turn}, {_boot.RemainingTenths} tenths; wheel read here {_boot.WheelReadHere}");
            Check("at the fine scale no coarse line is drawn (round 10: those are the parent and grandparent scales)",
                !_boot.BelowLinesRenderer.enabled && !_boot.CellLinesRenderer.enabled && _boot.CellSegmentsDrawn.Count == 0 &&
                _boot.BelowSegmentsDrawn.Count == 0, "");

            var marker = _boot.MarkerRenderer;
            var mp = marker.transform.position;
            var centre = BrickChunkBootstrap.CellCentreWorld(BrickChunkBootstrap.MarkerStart);
            Check("the marker stands on its cell's centre at floor 2",
                Mathf.Abs(mp.x - centre.x) < 1e-4f && Mathf.Abs(mp.z - centre.z) < 1e-4f && marker.bounds.min.y > 2f &&
                SameColour(PaperMaterials.GetColor(marker), BrickChunkBootstrap.MarkerColor),
                $"marker at ({F(mp.x)}, {F(mp.y)}, {F(mp.z)}), base y {marker.bounds.min.y:0.000}");
            return true;
        }

        /// A line mesh against the edges it should draw: one quad per edge (with square caps), or DashesPerEdge
        /// quads per edge without caps, every vertex at the edge's cell floor + OverlayLift + lift.
        private static string CheckSegments(MeshRenderer renderer, IEnumerable<WalkEdge> edges, float lift, bool dashed, float width, out bool ok)
        {
            var list = edges.ToList();
            var v = renderer.GetComponent<MeshFilter>().sharedMesh.vertices;
            int per = dashed ? BrickChunkBootstrap.DashesPerEdge : 1;
            if (v.Length != 4 * per * list.Count)
            {
                ok = false;
                return $"{v.Length} vertices for {list.Count} edges";
            }
            int bad = 0;
            float worst = 0f;
            var t = renderer.transform;
            int q = 0;
            foreach (var e in list)
            {
                var a = BrickChunkBootstrap.HexPointAt(e.Edge.A, e.Cell.Floor, lift);
                var b = BrickChunkBootstrap.HexPointAt(e.Edge.B, e.Cell.Floor, lift);
                for (int k = 0; k < per; k++, q++)
                {
                    Vector3 s0 = a, s1 = b;
                    if (dashed)
                    {
                        float half = 0.5f * BrickChunkBootstrap.DashFill / per, mid = (k + 0.5f) / per;
                        s0 = Vector3.Lerp(a, b, mid - half);
                        s1 = Vector3.Lerp(a, b, mid + half);
                    }
                    var cap = dashed ? Vector3.zero : (s1 - s0).normalized * (width * 0.5f);
                    Vector3 p0 = t.TransformPoint(v[4 * q]), p1 = t.TransformPoint(v[4 * q + 1]);
                    Vector3 p2 = t.TransformPoint(v[4 * q + 2]), p3 = t.TransformPoint(v[4 * q + 3]);
                    float err = Mathf.Max(((p0 + p3) * 0.5f - (s0 - cap)).magnitude, ((p1 + p2) * 0.5f - (s1 + cap)).magnitude);
                    err = Mathf.Max(err, Mathf.Abs((p0 - p3).magnitude - width));
                    foreach (var p in new[] { p0, p1, p2, p3 }) err = Mathf.Max(err, Mathf.Abs(p.y - s0.y));
                    worst = Mathf.Max(worst, err);
                    if (err > 1e-4f) bad++;
                }
            }
            ok = bad == 0;
            return $"{list.Count} edges, {q} quads, {bad} off, worst error {worst:0.0000000}";
        }

        private bool PrepareScreen()
        {
            _step = "screen";
            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera pixelRect {_cam.pixelRect}";
            if (_cam.pixelWidth < 16 || _cam.pixelHeight < 16)
            {
                _pickingTarget = new RenderTexture(CaptureWidth, CaptureHeight, 24);
                _cam.targetTexture = _pickingTarget;
                _report.screen += $" -> camera retargeted to a {CaptureWidth}x{CaptureHeight} RenderTexture for picking";
            }
            Log("screen: " + _report.screen);
            return true;
        }

        // ------------------------------------------------------------------ pointing

        /// A point on the target cell's floor that the camera can actually see and that the demo's picking resolves
        /// to that cell, tried over the four cube tops of its footprint and points near its centre. Null if none.
        private (Vector2 screen, Vector3 world)? AimAt(WalkCell target)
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
                if (cell.HasValue && cell.Value == target) return (screen, world * _boot.CellSize);
            }
            return null;
        }

        /// The picking rule the demo uses at the active scale, from the pure functions: at Scale0 the ray against the fine
        /// cubes (BrickWalkPicking); at a coarse scale against the triangles that scale draws (BrickScaleMesh.Pick, round 11).
        /// hit: where the ray met something, in cube units.
        private WalkCell? RulePick(Ray ray, out Vector3 hit, out bool any)
        {
            float p = _boot.CellSize;
            var grid = _boot.Grid;
            int cut = _boot.CutawayLayer;
            double ox = ray.origin.x / p, oy = ray.origin.y / p, oz = ray.origin.z / p;
            WalkCell? cell;
            double px, py, pz;
            if (_boot.ActiveScale == BrickScale.Fine)
            {
                cell = BrickWalkPicking.Pick(grid, ox, oy, oz, ray.direction.x, ray.direction.y, ray.direction.z, cut, out var h, out any);
                px = h.PointX; py = h.PointY; pz = h.PointZ;
            }
            else
                cell = _boot.MeshOf(_boot.ActiveScale, cut).Pick(ox, oy, oz, ray.direction.x, ray.direction.y, ray.direction.z, out px, out py, out pz, out any);
            hit = new Vector3((float)px, (float)py, (float)pz);
            return cell;
        }

        private static bool IsClosed(IEnumerable<HexEdge3> edges)
        {
            var degree = new Dictionary<HexPoint3, int>();
            foreach (var e in edges)
            {
                degree.TryGetValue(e.A, out int a);
                degree[e.A] = a + 1;
                degree.TryGetValue(e.B, out int b);
                degree[e.B] = b + 1;
            }
            foreach (var d in degree.Values)
                if (d % 2 != 0) return false;
            return true;
        }

        /// Round 11 (as round 10's review asked): points on the target's floor as the active coarse scale DRAWS it, chosen
        /// without asking any picker: a 4 x 4 grid over its column, each at the height of its drawn top there (the terrain
        /// mesh's own triangles). A point is kept when it projects inside the screen and Unity's own physics sees it first
        /// along the camera's ray: PhysX, against MeshColliders made from the very meshes drawn (added for this check and
        /// removed straight after), an independent judge of what stands in front.
        private (List<(Vector2 screen, Vector3 world)> kept, int candidates, int inView, bool merged) DisplayedAimPoints(WalkCell target)
        {
            float p = _boot.CellSize;
            var mesh = _boot.ActiveMesh;
            var origin = BrickChunkLayout.OriginOf(target.Column);
            var points = new List<Vector3>();
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                {
                    double x = origin.X + 0.25 + 0.5 * i, z = origin.Z + 0.25 + 0.5 * j;
                    var h = mesh.TopHeightAt(target, x, z);
                    if (h.HasValue) points.Add(new Vector3((float)x, (float)h.Value, (float)z));
                }
            bool merged = mesh.TopTrianglesOf(target).Any(i => mesh.Triangles[i].Merge >= 0);
            var colliders = new List<MeshCollider>();
            foreach (var r in _boot.TerrainMeshRenderers.Values)
                if (r.enabled)
                {
                    var c = r.gameObject.AddComponent<MeshCollider>();
                    c.sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
                    colliders.Add(c);
                }
            Physics.SyncTransforms();
            var kept = new List<(Vector2, Vector3)>();
            int inView = 0;
            try
            {
                foreach (var w in points)
                {
                    var world = w * p;
                    var sp = _cam.WorldToScreenPoint(world);
                    if (sp.z <= 0f || sp.x < 2f || sp.y < 2f || sp.x > _cam.pixelWidth - 2f || sp.y > _cam.pixelHeight - 2f) continue;
                    inView++;
                    var ray = _cam.ScreenPointToRay(new Vector3(sp.x, sp.y, 0f));
                    float toPoint = Vector3.Distance(ray.origin, world);
                    if (Physics.Raycast(ray, out var hit, toPoint + 1f) && (hit.point - world).magnitude < 2e-3f * p) kept.Add((new Vector2(sp.x, sp.y), world));
                }
            }
            finally
            {
                foreach (var c in colliders) DestroyImmediate(c);
            }
            return (kept, points.Count, inView, merged);
        }

        /// Round 10 review (Codex's blocker): points the virtual mouse at every point DisplayedAimPoints keeps, one after
        /// another, and checks each: the demo hovers the target, the coarse cell whose hexagon (at this scale's pitch)
        /// holds that point, the target's surface if that cell owns it (else none), and its pointer hit is that point.
        /// It then leaves the pointer on the first such point whose hexagon's cell owns the target, for the checks and
        /// captures that follow. The pre-review rule's answer at each point is recorded, not judged.
        private IEnumerator PointAtDisplayed(WalkCell target, string label)
        {
            var scale = _boot.ActiveScale;
            float p = _boot.CellSize;
            int cut = _boot.CutawayLayer;
            var (kept, candidates, inView, merged) = DisplayedAimPoints(target);
            _boot.ActiveLevel.TryGetSurface(target, out var owned);
            var record = new DisplayedPickRecord
            {
                scale = BrickScales.NameOf(scale), view = label, target = target.ToString(), cutaway = CutName(cut),
                displayHeight = _boot.DisplayHeightOf(target), drawnAs = merged ? "a merged top" : "its own top",
                candidates = candidates, inView = inView, unobstructed = kept.Count,
            };
            var failures = new List<string>();
            (Vector2 screen, Vector3 world)? rest = null;
            foreach (var (screen, world) in kept)
            {
                QueueMouse(screen);
                yield return null;
                yield return null;
                if (_finished) yield break;
                // The hexagon holding the point; within 2e-3 cubes of a hexagon edge either side's cell is accepted (float noise).
                var near = new HashSet<CoarseCell>();
                foreach (var (ex, ez) in new[] { (0f, 0f), (2e-3f, 0f), (-2e-3f, 0f), (0f, 2e-3f), (0f, -2e-3f) })
                    near.Add(BrickScales.PickCell(scale, world.x / p + ex, world.z / p + ez));
                var got = _boot.HoveredCoarseCell;
                var expectSurface = owned != null && got.HasValue && owned.Cell == got.Value ? owned : null;
                bool ok = Nullable.Equals(_boot.HoveredCell, target) && got.HasValue && near.Contains(got.Value) &&
                          _boot.HoveredSurface == expectSurface &&
                          _boot.PointerHit.HasValue && (_boot.PointerHit.Value - world).magnitude < 2e-3f * p;
                // Round 11 review: at a coarse scale the lit cube is the hexagon's cell's, in the tier holding the hit point
                // (none for a cell with no chunk column on the board).
                bool cubeOk = scale == BrickScale.Fine;
                if (!cubeOk && got.HasValue && _boot.PointerHit.HasValue)
                {
                    if (!_boot.ActiveLevel.IsOnBoard(got.Value)) cubeOk = !_boot.HoveredCube.HasValue;
                    else if (_boot.HoveredCube.HasValue && _boot.HoveredCube.Value.cell == got.Value)
                    {
                        var box = BrickScaleMesh.CubeBox(scale, got.Value, _boot.HoveredCube.Value.tier);
                        double hy = _boot.PointerHit.Value.y / p;
                        cubeOk = hy >= box.y0 - 1e-3 && hy <= box.y1 + 1e-3;
                    }
                }
                if (ok && cubeOk) record.cubeHolds++;
                ok = ok && cubeOk;
                if (ok)
                {
                    record.picked++;
                    if (!rest.HasValue && expectSurface != null && near.Count == 1) rest = (screen, world);
                }
                else if (failures.Count < 6)
                    failures.Add($"({world.x / p:0.00}, {world.y / p:0.00}, {world.z / p:0.00}): {Name(_boot.HoveredCell)} in " +
                                 $"{(_boot.HoveredCoarseCell.HasValue ? _boot.HoveredCoarseCell.Value.ToString() : "none")}, hit " +
                                 (_boot.PointerHit.HasValue ? $"({_boot.PointerHit.Value.x / p:0.000}, {_boot.PointerHit.Value.y / p:0.000}, {_boot.PointerHit.Value.z / p:0.000})" : "none") +
                                 $", lit {(_boot.HoveredCube.HasValue ? $"{_boot.HoveredCube.Value.cell} tier {_boot.HoveredCube.Value.tier}" : "no cube")}");
                var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
                var old = BrickWalkPicking.Pick(_boot.Grid, ray.origin.x / p, ray.origin.y / p, ray.origin.z / p,
                                                ray.direction.x, ray.direction.y, ray.direction.z, cut, out _, out _);
                if (!Nullable.Equals(old, target)) record.preReviewWrong++;
            }
            record.failures = string.Join("; ", failures);
            _report.displayedPicking.Add(record);
            Check($"{label}: every point of {target}'s floor as this scale draws it ({record.drawnAs}, {record.displayHeight} at its centre) that the camera sees " +
                  "(by Unity's physics) picks it, with the hexagon's cell, the owned surface and the hit at that point, and lights the cube holding that point " +
                  "(points chosen from the drawn geometry, not by a picker)",
                kept.Count >= 4 && record.picked == kept.Count,
                $"{record.picked} of {kept.Count} seen points ({inView} of {candidates} in view); the ray against the fine cubes would resolve " +
                $"{record.preReviewWrong} of them elsewhere" + (failures.Count > 0 ? "; not picked: " + record.failures : ""));
            Check($"{label}: a seen point of {target}'s floor lies in the hexagon of the cell that owns it, to rest the pointer on",
                rest.HasValue, rest.HasValue ? $"({rest.Value.world.x / p:0.00}, {rest.Value.world.y / p:0.00}, {rest.Value.world.z / p:0.00})" : "none");
            if (!rest.HasValue) yield break;
            _hoverWorld = rest.Value.world;
            QueueMouse(rest.Value.screen);
            yield return null;
            yield return null;
        }

        private bool CheckAimable(WalkCell target, (Vector2 screen, Vector3 world)? aim)
        {
            Check($"{target} can be pointed at from the camera (a visible point on its floor that the picking resolves to it)",
                aim.HasValue, Point(aim) + $"; cutaway at {CutName(_boot.CutawayLayer)}");
            return true;
        }

        private static string CutName(int cut) => cut == BrickWalkPicking.NoCut ? "off" : "floor " + cut;

        private (Vector3 pos, Quaternion rot, int cut, int w, int h, BrickScale scale)? _parkKey;
        private Vector2 _parkPoint;

        /// Round 10: a screen point where the picking resolves no hex, to park the pointer on: sky if any is in view (the
        /// ray meets no cube), else a wall or an underside (only a top face is a place). The bigger board fills the near
        /// view, so round 9's sky corner no longer serves. Searched from the top left; the same view gives the same point.
        private Vector2 OffBoardPoint()
        {
            var key = (_cam.transform.position, _cam.transform.rotation, _boot.CutawayLayer, _cam.pixelWidth, _cam.pixelHeight, _boot.ActiveScale);
            if (_parkKey.HasValue && _parkKey.Value.Equals(key)) return _parkPoint;
            Vector2? wall = null, sky = null;

            for (int y = _cam.pixelHeight - 6; y >= 6 && !sky.HasValue; y -= 12)
                for (int x = 6; x < _cam.pixelWidth - 6 && !sky.HasValue; x += 12)
                {
                    var ray = _cam.ScreenPointToRay(new Vector3(x, y, 0f));
                    var cell = RulePick(ray, out _, out bool any);
                    if (cell.HasValue || FarGroundHit(ray)) continue;
                    if (!any) sky = new Vector2(x, y);
                    else if (!wall.HasValue) wall = new Vector2(x, y);
                }
            _parkKey = key;
            _parkPoint = sky ?? wall ?? new Vector2(-40f, -40f); // round 14: off the window, where the demo points at nothing
            return _parkPoint;
        }

        /// Round 14: whether a ray meets the drawn far ground (x1..x4) or, from x8 out, the sampled world: a place to point at.
        private bool FarGroundHit(Ray ray)
        {
            float p = _boot.CellSize;
            var grid = _boot.IsOverview ? _boot.ActiveOverview.Grid : _boot.FarGrid;
            if (grid == null) return false;
            bool hit = grid.Raycast(ray.origin.x / p, ray.origin.y / p, ray.origin.z / p, ray.direction.x, ray.direction.y, ray.direction.z,
                                    4.0 * _cam.farClipPlane / p, out double gx, out _, out double gz);
            return hit && (_boot.IsOverview || !_boot.InDetail(gx, gz));
        }

        private void QueueMouse(Vector2 position, bool leftDown = false) => QueueMouseState(position, left: leftDown);

        private void QueueMouseState(Vector2 position, bool left = false, bool middle = false, float scrollY = 0f, bool right = false)
        {
            _mouse.MakeCurrent();
            var state = new MouseState { position = position, scroll = new Vector2(0f, scrollY) };
            if (left) state = state.WithButton(MouseButton.Left);
            if (middle) state = state.WithButton(MouseButton.Middle);
            if (right) state = state.WithButton(MouseButton.Right); // round 15: a right-click (cancel) in live mode
            InputSystem.QueueStateEvent(_mouse, state);
            if (_manualPump) _pumpPending = true;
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

        // ------------------------------------------------------------------ hover, view, cutaway

        /// PICKING consistency: the demo hovers what the rule gives at the pointer; the outline, the lit neighbours
        /// (only cells you can walk to), the cube colours and the HUD all show that one cell.
        private bool CheckHover(WalkCell target, WalkCell[] walkNeighbours)
        {
            var grid = _boot.Grid;
            Check("Mouse.current is the self-test mouse", Mouse.current == _mouse, Mouse.current != null ? Mouse.current.name : "null");
            var screen = _mouse.position.ReadValue();
            var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            var rule = BrickWalkPicking.Pick(grid, ray.origin.x / _boot.CellSize, ray.origin.y / _boot.CellSize, ray.origin.z / _boot.CellSize,
                                             ray.direction.x, ray.direction.y, ray.direction.z, _boot.CutawayLayer, out var hit, out _);
            Check($"the demo hovers {target}, which is what the picking rule gives for a ray against the cubes",
                Nullable.Equals(_boot.HoveredCell, target) && Nullable.Equals(rule, target),
                $"demo: {Name(_boot.HoveredCell)}; rule: {Name(rule)}; ray hit {hit}; cutaway {CutName(_boot.CutawayLayer)}");

            // Round 13 (owner: "remove that and use the line as the single indicator of length"): at Scale0 nothing is painted
            // any more: no lit neighbours, no blue outlines, and every cube keeps its terrain tint. The orange outline stays.
            Check($"round 13: no neighbour of {target} is lit and no blue outline is drawn (the cells it can walk to are {string.Join(", ", walkNeighbours)})",
                _boot.LitNeighbours.Count == 0 && !_boot.NeighbourHexRenderer.enabled && _boot.NeighbourEdgesDrawn.Count == 0 &&
                new HashSet<WalkCell>(walkNeighbours).SetEquals(grid.WalkLinksFrom(target).Select(l => l.To)),
                $"{_boot.LitNeighbours.Count} lit, {_boot.NeighbourEdgesDrawn.Count} blue edges");
            var own = new HashSet<(HexEdge3, int)>(BrickHexGrid.Edges3(target.Column).Select(e => (e, target.Floor)));
            Check($"the orange outline is {target}'s six edges at floor {target.Floor} (kept: it shows the hex under the pointer)",
                _boot.HoverHexRenderer.enabled && own.SetEquals(_boot.HoverEdgesDrawn), $"{_boot.HoverEdgesDrawn.Count} edges");
            int tinted = 0, yellow = 0, blue = 0;
            foreach (var cube in _boot.Terrain.SortedCubes())
            {
                _boot.TryGetCubeRenderer(cube, out var r);
                _boot.Terrain.TryGetKind(cube, out var kind);
                var c = PaperMaterials.GetColor(r);
                if (!SameColour(c, BrickChunkBootstrap.TerrainTint(kind))) tinted++;
                if (SameColour(c, BrickChunkBootstrap.HoverChunkColor)) yellow++;
                if (SameColour(c, BrickChunkBootstrap.NeighbourColor)) blue++;
            }
            Check("round 13: every cube keeps its terrain tint while a hex is hovered: none yellow, none light blue",
                tinted == 0 && yellow == 0 && blue == 0, $"{tinted} not their tint, {yellow} yellow, {blue} light blue");

            string help = _boot.HelpText.text ?? "";
            var here = grid.CellsIn(target.Column);
            Check("HUD names the hovered cell, its floor and terrain",
                help.Contains($"Pointer: {BrickChunkBootstrap.CellName(target, grid)}."), Excerpt(help, "Pointer:"));
            if (here.Count > 1)
                Check("HUD shows what the flat view hides: this column has two floors, and names both",
                    help.Contains($"This column has {here.Count} floors: " + string.Join(", ", here.Select(c => BrickChunkBootstrap.CellName(c, grid)))),
                    Excerpt(help, "This column"));
            var plan = _boot.HoverPlan;
            if (target == _boot.MarkerCell)
                Check("round 12 review: on the unit's own cell no move is planned (a click there selects or deselects it); the HUD says so",
                    plan == null && help.Contains(BrickChunkBootstrap.OwnCellText(_boot.UnitSelected)), Excerpt(help, "Click here"));
            else
                Check("HUD previews the move from where the unit stands to the hovered cell: its cheapest path and cost, the plan a click makes",
                    plan != null && plan.From == _boot.MarkerCell && plan.To == target &&
                    help.Contains(_boot.PlanText(plan, HiddenByCut(plan))), Excerpt(help, "Move here"));
            CheckRoute($"hovering {target}", plan);
            return true;
        }

        private bool CheckCleared(string what)
        {
            Check($"{what}: nothing is hovered", !_boot.HoveredCell.HasValue, Name(_boot.HoveredCell));
            int wrong = 0;
            foreach (var cube in _boot.Terrain.SortedCubes())
            {
                _boot.TryGetCubeRenderer(cube, out var r);
                _boot.Terrain.TryGetKind(cube, out var kind);
                if (!SameColour(PaperMaterials.GetColor(r), BrickChunkBootstrap.TerrainTint(kind))) wrong++;
            }
            Check($"{what}: every cube shows its terrain tint", wrong == 0, wrong + " lit");
            int wrongMeshes = TintedTerrainMeshes();
            Check($"{what}: every terrain mesh shows its kinds' tints", wrongMeshes == 0, wrongMeshes + " lit");
            Check($"{what}: no outline and no cube is lit, and no route is drawn (no line, no turn number)", !_boot.HoverHexRenderer.enabled && !_boot.NeighbourHexRenderer.enabled &&
                !_boot.CubeHighlightRenderer.enabled && !_boot.PathLineRenderer.enabled && !_boot.PathLaterLineRenderer.enabled && _boot.RouteLabelsShown.Count == 0, "");
            return true;
        }

        /// Round 11: terrain mesh submeshes not in the colour of their kind (each cube's submeshes hold its triangles by
        /// kind, in kind order, as the bootstrap builds them).
        private int TintedTerrainMeshes()
        {
            int wrong = 0;
            var mesh = _boot.ActiveMesh;
            foreach (var pair in _boot.TerrainMeshRenderers)
            {
                if (mesh == null || !mesh.ByCube.TryGetValue(pair.Key, out var tris)) { wrong++; continue; }
                var kinds = tris.Select(i => mesh.Triangles[i].Kind).Distinct().OrderBy(k => (int)k).ToList();
                for (int k = 0; k < kinds.Count; k++)
                    if (!SameColour(BrickChunkBootstrap.SubmeshColor(pair.Value, k), BrickChunkBootstrap.TerrainTint(kinds[k]))) wrong++;
            }
            return wrong;
        }

        /// A2, binding: a view change spends nothing and changes no game state.
        private bool CheckView(string key, WalkerState before, int cutBefore, int expectedCut)
        {
            var after = Triple();
            bool unchanged = before == after;
            _report.viewChanges.Add(new ViewRecord
            {
                key = key, cutBefore = cutBefore, cutAfter = _boot.CutawayLayer, before = Show(before), after = Show(after), unchanged = unchanged,
            });
            Check($"key {key}: cutaway {CutName(cutBefore)} -> {CutName(expectedCut)}", _boot.CutawayLayer == expectedCut,
                "now " + CutName(_boot.CutawayLayer));
            Check($"key {key}: the view change moved and spent nothing: position, spent and steps unchanged (A2)", unchanged,
                $"before {Show(before)}, after {Show(after)}");
            CheckMarkerShown($"key {key}");
            return true;
        }

        /// VIEW: the marker is drawn exactly when the cutaway shows its floor, and the HUD says when it is hidden.
        private void CheckMarkerShown(string when)
        {
            // Round 14: from x8 out there are no cubes to cut, so the marker is always drawn; a cell anywhere in the world is named by it.
            bool shown = _boot.IsOverview || BrickWalkPicking.IsShown(_boot.MarkerCell, _boot.CutawayLayer);
            string help = _boot.HelpText.text ?? "";
            string line = $"Unit: {_boot.CellName(_boot.MarkerCell)}{(shown ? "" : BrickChunkBootstrap.MarkerHiddenNote)}.";
            Check($"{when}: the marker is drawn exactly when the cutaway shows its floor, and the HUD says when it is hidden",
                _boot.MarkerRenderer.enabled == shown && help.Contains(line),
                $"marker on {_boot.MarkerCell}, cutaway {CutName(_boot.CutawayLayer)}: {(shown ? "shown" : "hidden")}, renderer " +
                $"{(_boot.MarkerRenderer.enabled ? "on" : "off")}; {Excerpt(help, "Unit:")}");
        }

        /// The cutaway shows exactly the cubes below its layer and the cells at or under its floor.
        private bool CheckCutaway(int cut)
        {
            int wrong = 0, hidden = 0;
            foreach (var cube in _boot.Terrain.SortedCubes())
            {
                _boot.TryGetCubeRenderer(cube, out var r);
                bool shouldShow = cube.Y < cut;
                if (r.enabled != shouldShow) wrong++;
                if (!r.enabled) hidden++;
            }
            Check($"cutaway at floor {cut}: exactly the cubes at layer {cut} and above are hidden", wrong == 0,
                $"{hidden} hidden, {wrong} wrong");
            var shown = _boot.Grid.Cells.Where(c => BrickWalkPicking.IsShown(c, cut)).ToList();
            var drawnCells = new HashSet<WalkCell>(_boot.GridEdgesDrawn.Select(e => e.Cell));
            Check($"cutaway at floor {cut}: only cells at floor {cut} or lower are outlined; the bridge deck is not, the tunnel is",
                drawnCells.SetEquals(shown) && !drawnCells.Contains(Deck) && drawnCells.Contains(TunnelCell),
                $"{shown.Count} cells shown: {string.Join(" ", shown)}");
            Check($"cutaway at floor {cut}: at Scale0 no terrain mesh of a coarse scale exists", _boot.TerrainMeshRenderers.Count == 0, "");
            Check("the cutaway changes no cell and no link (rules are 3D; the cutaway is a view)",
                new HashSet<WalkCell>(_boot.BoardGrid.Cells).SetEquals(_startCells) &&
                _boot.BoardGrid.Cells.Sum(c => _boot.BoardGrid.WalkLinksFrom(c).Count) == _report.walkLinks, "");
            CheckScaleDrawn($"cutaway at floor {cut}"); // round 9 review: the HUD counts the cubes below the cut
            return true;
        }

        /// Round 8 review (contrast): each HUD text block sits on its dark panel, drawn before (behind) it, at its
        /// corner, and big enough for the text as laid out now plus the padding.
        private void CheckHudPanels(string when)
        {
            foreach (var (panel, text) in new[] { (_boot.StatusPanel, _boot.StatusText), (_boot.HelpPanel, _boot.HelpText) })
            {
                var image = panel != null ? panel.GetComponent<Image>() : null;
                float pad = BrickChunkBootstrap.HudPanelPadding;
                var need = BrickChunkBootstrap.LaidOutSize(text) + 2f * pad * Vector2.one;
                var trt = text.rectTransform;
                var offset = new Vector2(trt.pivot.x < 0.5f ? -pad : pad, trt.pivot.y > 0.5f ? pad : -pad);
                bool ok = image != null && image.enabled && image.color.a >= 0.4f && image.color.a <= 0.8f &&
                          Mathf.Max(image.color.r, Mathf.Max(image.color.g, image.color.b)) < 0.1f &&
                          panel.parent == trt.parent && panel.GetSiblingIndex() < trt.GetSiblingIndex() &&
                          panel.anchorMin == trt.anchorMin && panel.anchorMax == trt.anchorMax && panel.pivot == trt.pivot &&
                          (panel.anchoredPosition - (trt.anchoredPosition + offset)).sqrMagnitude < 0.01f &&
                          panel.sizeDelta.x >= need.x - 0.5f && panel.sizeDelta.y >= need.y - 0.5f;
                Check($"{when}: the {text.name} text sits on its dark panel, drawn behind it and covering it with {pad} px to spare",
                    ok, image == null ? "no panel" :
                        $"panel {F(panel.sizeDelta.x)} x {F(panel.sizeDelta.y)} at {panel.anchoredPosition}, needs {F(need.x)} x {F(need.y)}; " +
                        $"rgba({F(image.color.r)}, {F(image.color.g)}, {F(image.color.b)}, {F(image.color.a)}); sibling {panel.GetSiblingIndex()} < {trt.GetSiblingIndex()}");
            }
        }

        // ------------------------------------------------------------------ the flash-then-cut probe

        private IEnumerator ReleaseKeys()
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            if (_manualPump) _pumpPending = true;
            yield return null;
            yield return null;
        }

        // ------------------------------------------------------------------ movement

        private sealed class AttemptState
        {
            public int Index;
            public WalkCell Target;
            public bool ExpectArrive;
            public string Frame;
            public string View = "";
            public bool Aimed;
            public Vector2 Screen;
            public Vector3 World;
            public WalkerState Before;
            public WalkCell? HoveredBefore;
            public WalkPlan Plan;
            public string HudBefore = "";
            public OrderStep Shadow;
            public OrderRecord Record;
            public Func<IEnumerator> MidWalk;
            public string MidWalkLabel;
            // What the click left, read at once (a mid-walk input may replace the last-click fields before the checks run).
            public WalkPlan DonePlan;
            public OrderStep DoneStep;
            public string HudAfterClick = "";
        }

        // ------------------------------------------------------------------ round 14: the shadow walker and the animation

        /// An independent walker on its own world, given exactly the clicks (Issue), end-turn presses (AdvanceTurn at the tier of the step
        /// on screen) and cancels the session gives the demo: after each, the demo's unit must be exactly where it says.
        private BrickWalker _shadow;

        /// Where the marker stood at each picture of the last watched walk (round 14 correction pass: the pictures must differ).
        private readonly List<Vector3> _lastCaptures = new List<Vector3>();

        private bool ShadowMatches(string label)
        {
            var w = _shadow;
            bool same = _boot.MarkerCell == w.Position && _boot.SpentTenths == w.SpentTenths && _boot.Steps == w.Steps && _boot.Moves == w.Moves &&
                        _boot.Turn == w.Turn && _boot.RemainingTenths == w.RemainingTenths && _boot.TurnTier == w.TurnTier &&
                        _boot.TurnAllowanceTenths == w.TurnAllowanceTenths && _boot.OrderPath.SequenceEqual(w.OrderPath) &&
                        _boot.OrdersArrived == w.OrdersArrived && _boot.OrdersIssued == w.OrdersIssued;
            Check($"{label}: the unit is exactly where an independent walker given the same clicks and {EK} presses says (position, spent, steps, moves, " +
                  "turn, tier, movement left, the order's rest, orders issued and arrived)", same,
                  $"demo {Show(Triple())} tier {_boot.TurnTier}/{BrickTerrainCosts.Format(_boot.TurnAllowanceTenths)}, order {_boot.OrderPath.Count} cells, " +
                  $"arrived {_boot.OrdersArrived}; shadow ({w.Position}, spent {BrickTerrainCosts.Format(w.SpentTenths)}, {w.Steps} steps, {w.Moves} moves, turn {w.Turn}, " +
                  $"{BrickTerrainCosts.Format(w.RemainingTenths)} left) tier {w.TurnTier}/{BrickTerrainCosts.Format(w.TurnAllowanceTenths)}, order {w.OrderPath.Count} cells, arrived {w.OrdersArrived}");
            return same;
        }

        /// Watches the marker walk the part of a route just walked, frame by frame, until it stands still (at most 4 s). In a
        /// render run with a frame name, three pictures are taken on the way, at a quarter, a half and three quarters.
        private IEnumerator WatchAnimation(OrderRecord rec, string frame, bool walked, Func<IEnumerator> midWalk = null, string midWalkLabel = null)
        {
            _lastCaptures.Clear();
            if (!walked)
            {
                Check($"{rec.label}: nothing was walked, so the marker did not walk either", !_boot.MarkerAnimating, $"animating {_boot.MarkerAnimating}");
                yield break;
            }
            var samples = new List<(int frame, float progress, Vector3 p)>();
            float start = Time.realtimeSinceStartup;
            var marks = new[] { 0.25f, 0.5f, 0.75f };
            int taken = 0;
            var frames = new List<string>();
            bool midDone = midWalk == null;
            while (_boot.MarkerAnimating && Time.realtimeSinceStartup - start < 4f && !_finished)
            {
                float progress = _boot.AnimationProgress;
                samples.Add((_frames, progress, _boot.MarkerPosition));
                // Round 14 review (Codex 1): a view or selection input in the middle of the walk must not end it early.
                if (!midDone && samples.Count >= 3 && progress < 0.5f)
                {
                    midDone = true;
                    var before = _boot.MarkerPosition;
                    var stop = _boot.AnimationPoints[_boot.AnimationPoints.Count - 1];
                    yield return midWalk();
                    if (_finished) yield break;
                    Check($"{rec.label}: {midWalkLabel} in the middle of the walk did not end it: the marker still walking, short of the stop, and not jumped",
                        _boot.MarkerAnimating && _boot.AnimationProgress < 1f && (_boot.MarkerPosition - stop).magnitude > 0.05f,
                        $"animating {_boot.MarkerAnimating}, progress {_boot.AnimationProgress:0.00}; marker {Vec(_boot.MarkerPosition)} (was {Vec(before)}), stop {Vec(stop)}");
                }
                // Round 14 review (Codex 5, AGY 1): from x8 out the unit's place label rides on the walking marker.
                if (_boot.IsOverview && samples.Count == 5)
                {
                    var unit = _boot.PlaceLabelsShown.Count > 1 ? _boot.PlaceLabelsShown[1] : default;
                    var want = _boot.MarkerPosition + Vector3.up * (BrickChunkBootstrap.MarkerHeight * 0.5f * _boot.MarkerScale);
                    Check($"{rec.label}: mid-walk, the 'unit' label is on the walking marker", unit.Text == "unit" && (unit.World - want).magnitude < 1e-3f,
                        $"label at {Vec(unit.World)}, marker top {Vec(want)}");
                }
                if (_render && frame != null && taken < marks.Length && progress >= marks[taken])
                {
                    string label = $"{frame}-turn{_boot.Turn}-walk-{taken + 1}"; // review (Codex 7, AGY 2): one name per walk
                    var p = _boot.MarkerPosition;
                    if (!Guard(() => Capture(label, true, null), ExitCheckFailed)) yield break;
                    _lastCaptures.Add(p);
                    frames.Add($"{label} at frame {_frames}, {100 * progress:0}% of the way, marker ({F(p.x)}, {F(p.y)}, {F(p.z)})");
                    taken++;
                }
                yield return null;
            }
            rec.animSamples = samples.Count;
            rec.animFrames = string.Join("; ", frames);
            var pts = _boot.AnimationPoints;
            if (pts.Count < 2) { rec.animInBetween = 0; yield break; }
            Vector3 first = pts[0], last = pts[pts.Count - 1];
            var between = samples.Where(s => (s.p - first).magnitude > 0.05f && (s.p - last).magnitude > 0.05f).ToList();
            rec.animInBetween = between.Count;
            rec.animDistinctInBetween = between.Select(s => (Mathf.RoundToInt(s.p.x * 1000f), Mathf.RoundToInt(s.p.y * 1000f), Mathf.RoundToInt(s.p.z * 1000f))).Distinct().Count();
            rec.animSeconds = Time.realtimeSinceStartup - start;
            // Progress along the walked polyline never goes back.
            float Along(Vector3 q)
            {
                float best = float.MaxValue, at = 0f, run = 0f;
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    var a = new Vector3(pts[i].x, 0f, pts[i].z); var b = new Vector3(pts[i + 1].x, 0f, pts[i + 1].z); var ab = b - a;
                    q = new Vector3(q.x, 0f, q.z);
                    float len = ab.magnitude, t = len > 0f ? Mathf.Clamp01(Vector3.Dot(q - a, ab) / (len * len)) : 0f;
                    float d = (a + ab * t - q).magnitude;
                    if (d < best) { best = d; at = run + t * len; }
                    run += len;
                }
                return at;
            }
            bool monotone = true;
            float prev = -1f;
            foreach (var s in samples)
            {
                float a = Along(s.p);
                if (a < prev - 1e-3f) monotone = false;
                prev = a;
            }
            Check($"{rec.label}: the marker WALKED there: {samples.Count} frames of animation, {between.Count} of them strictly between the start and the stop, " +
                  "never going back along the route (no jump to the stop)",
                samples.Count >= 3 && between.Count >= 2 && monotone && !_boot.MarkerAnimating,
                $"{samples.Count} samples, {between.Count} in between, monotone {monotone}; first {Vec(samples.FirstOrDefault().p)}, start {Vec(first)}, stop {Vec(last)}");
            var expect = _boot.MarkerPoint(_boot.MarkerCell);
            Check($"{rec.label}: at the end the marker stands on the unit's cell ({_boot.MarkerCell}) at its drawn height", (_boot.MarkerPosition - expect).magnitude < 1e-3f,
                $"marker {Vec(_boot.MarkerPosition)}, cell point {Vec(expect)}");
        }

        private static string Vec(Vector3 v) => $"({F(v.x)}, {F(v.y)}, {F(v.z)})";

        /// Round 14 review (Codex 1): mid-walk at x1: the wheel up (x1 is the finest step, so nothing zooms) and a left click off the
        /// window (on no hex). Neither may end the walk or change the walker (the shadow is not told of either: they do nothing).
        private IEnumerator MidWalkClampedWheelAndEmptyClick()
        {
            var state = Triple();
            QueueMouseState(new Vector2(-40f, -40f), scrollY: 1f);
            yield return null;
            QueueMouseState(new Vector2(-40f, -40f));
            yield return null;
            QueueMouseState(new Vector2(-40f, -40f), left: true);
            yield return null;
            QueueMouseState(new Vector2(-40f, -40f));
            yield return null;
            Check("mid-walk: the clamped wheel notch and the click on no hex changed nothing in the walker, and the view stayed at x1",
                Triple() == state && _boot.VisualStep == 0, $"before {Show(state)}, after {Show(Triple())}; step {_boot.VisualStep}");
        }

        /// Round 14 review (Codex 1): mid-walk at x2: a real zoom out to x4 and back in. The walk goes on, re-drawn at each step's heights.
        private IEnumerator MidWalkZoomOutAndIn()
        {
            var state = Triple();
            QueueMouseState(new Vector2(-40f, -40f), scrollY: -1f);
            yield return null;
            QueueMouseState(new Vector2(-40f, -40f));
            yield return null;
            QueueMouseState(new Vector2(-40f, -40f), scrollY: 1f);
            yield return null;
            QueueMouseState(new Vector2(-40f, -40f));
            yield return null;
            Check("mid-walk: zooming out to x4 and back in to x2 changed nothing in the walker", Triple() == state && _boot.VisualStep == 1,
                $"before {Show(state)}, after {Show(Triple())}; step {_boot.VisualStep}");
        }

        /// Nothing moves on its own: for `seconds` of frames with no input, the walker, the turn and the order stay exactly as they
        /// are and the marker does not walk.
        private IEnumerator NoAutoAdvance(string label, float seconds)
        {
            var before = Triple();
            var order = _boot.OrderPath.ToList();
            int frames0 = _frames;
            float until = Time.realtimeSinceStartup + seconds;
            bool walked = false;
            while (Time.realtimeSinceStartup < until && !_finished)
            {
                if (_boot.MarkerAnimating) walked = true;
                yield return null;
            }
            Check($"{label}: for {seconds:0.0} s ({_frames - frames0} frames) with no input nothing happened: no automatic turn, no walking, the order unchanged",
                Triple() == before && _boot.OrderPath.SequenceEqual(order) && !walked, $"before {Show(before)}, after {Show(Triple())}");
        }

        /// Round 14: the committed route as drawn, apart from the preview: the dashed teal line over exactly what is left of it,
        /// and one teal number per stop, the stops being this test's own walk of the order's link costs (turn 1: what is left now;
        /// later turns: the tier the next turn would latch at this zoom).
        private bool CheckOrderDrawn(string label)
        {
            var path = _boot.OrderPath.ToList();
            var labels = _boot.OrderLabelsShown;
            if (path.Count < 2)
            {
                Check($"{label}: no order, so no dashed line and no teal number", !_boot.OrderLineRenderer.enabled && labels.Count == 0 && _boot.OrderCellsDrawn.Count == 0,
                      $"{labels.Count} labels");
                return true;
            }
            var world = _boot.World;
            var prefix = new int[path.Count];
            for (int i = 1; i < path.Count; i++) prefix[i] = prefix[i - 1] + world.Classify(path[i - 1], path[i]).CostTenths;
            var oracle = new List<(int turn, int index)>();
            int from = 0, turn = 1, cap = _boot.RemainingTenths, end = path.Count - 1, whole = _boot.ForecastAllowanceTenths;
            while (true)
            {
                int reach = from;
                while (reach < end && prefix[reach + 1] - prefix[from] <= cap) reach++;
                oracle.Add((turn, reach));
                if (reach == end) break;
                from = reach;
                turn++;
                cap = whole;
            }
            // Each teal number whose stop is in view is drawn on screen (round 14 pass 9: they were made but never placed).
            bool InView(Vector3 w)
            {
                var sp = _cam.WorldToScreenPoint(w);
                return sp.z > 0 && sp.x >= 0 && sp.y >= 0 && sp.x <= _cam.pixelWidth && sp.y <= _cam.pixelHeight;
            }
            bool labelsOk = labels.Count == oracle.Count && oracle.Select((o, i) => labels[i].Text == o.turn.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
                                                                                   Nullable.Equals(labels[i].Cell, path[o.index]) &&
                                                                                   (labels[i].OnScreen || !InView(labels[i].World))).All(x => x);
            Check($"{label}: the committed route is drawn apart from the preview: dashed teal over the {path.Count - 1} steps left, " +
                  $"teal numbers on its stops ({string.Join(", ", oracle.Select(o => $"{o.turn} on {path[o.index]}"))})",
                _boot.OrderLineRenderer.enabled && _boot.OrderCellsDrawn.SequenceEqual(path) && labelsOk &&
                SameColour(PaperMaterials.GetColor(_boot.OrderLineRenderer), BrickChunkBootstrap.OrderColor) &&
                labels.All(l => SameColour(l.Back, BrickChunkBootstrap.OrderLabelColor)),
                string.Join("; ", labels.Select(l => $"'{l.Text}' on {Name(l.Cell)}")));
            string help = _boot.HelpText.text ?? "";
            Check($"{label}: the HUD names the order and how to go on or cancel it", help.Contains($"ORDER (dashed teal): to {path[end]}") &&
                  help.Contains(_boot.Mode == MoveMode.Live ? "Live: it walks on by itself; Esc or right-click cancels it." : "" + EK + " walks the next part; Esc or right-click cancels it."),
                  Excerpt(help, "ORDER"));
            return true;
        }

        private IEnumerator Attempt(AttemptState a)
        {
            var aim = AimAt(a.Target);
            if (!aim.HasValue) yield break; // CheckAttempt reports it
            a.Aimed = true;
            a.Screen = aim.Value.screen;
            a.World = aim.Value.world;
            QueueMouse(a.Screen);
            yield return null;
            yield return null;
            yield return ClickAndWatch(a);
        }

        /// The click itself (the pointer already on the target), mirrored on the shadow, then the walk watched.
        private IEnumerator ClickAndWatch(AttemptState a)
        {
            a.Before = Triple();
            a.HoveredBefore = _boot.HoveredCell;
            a.Plan = _boot.HoverPlan;
            a.HudBefore = _boot.HelpText.text ?? "";
            if (a.Plan != null && !Guard(() => CheckRoute($"order {a.Index} to {a.Target}, before the click", a.Plan), ExitCheckFailed)) yield break;
            var screen = a.Aimed ? a.Screen : _mouse.position.ReadValue();
            QueueMouse(screen, leftDown: true);
            yield return null;
            QueueMouse(screen);
            yield return null;
            if (_finished) yield break;
            a.DonePlan = _boot.LastPlan;
            a.DoneStep = _boot.LastOrderStep;
            a.HudAfterClick = _boot.HelpText.text ?? "";
            var dest = a.Plan != null ? a.Plan.To : (WalkCell?)null;
            a.Shadow = dest.HasValue ? _shadow.Issue(dest.Value) : null;
            a.Record = new OrderRecord
            {
                label = $"order {a.Index}: {a.Before.pos} -> {(dest.HasValue ? dest.Value.ToString() : "none")}",
                view = a.View.Length == 0 ? $"{BrickScaleLadder.VisualName(_boot.VisualStep)}, the zoom pose" : a.View,
                kind = "click", from = a.Before.pos.ToString(), destination = dest.HasValue ? dest.Value.ToString() : "",
                pathSteps = a.Plan?.StepCount ?? 0, pathTenths = a.Plan?.CostTenths ?? -1, tier = _boot.TurnTier, allowance = _boot.TurnAllowanceTenths,
                before = Show(a.Before),
            };
            yield return WatchAnimation(a.Record, a.Frame, a.Shadow != null && a.Shadow.StepsWalked > 0, a.MidWalk, a.MidWalkLabel);
        }

        /// Round 14: a click through the real click path COMMITS the route the preview showed: the whole of it as an order,
        /// this turn's part walked now (to the forecast's first stop, never further, paid exactly that), the rest kept for the
        /// next end-turn presses; an order that the turn pays whole arrives at once. The demo's unit is exactly where the shadow says.
        private bool CheckAttempt(AttemptState a)
        {
            string label = $"order {a.Index}: {a.Before.pos} -> {a.Target}";
            Check($"order {a.Index}: {a.Target} can be pointed at", a.Aimed || a.Plan != null, $"cutaway {CutName(_boot.CutawayLayer)}");
            if (a.Plan == null) return true;
            var after = Triple();
            var plan = a.Plan;
            var done = a.DonePlan;
            var step = a.DoneStep;
            string help = a.HudAfterClick;
            var forecast = TurnForecast.For(_boot.World, plan, _boot.ForecastAllowanceTenths);
            Check($"{label}: the click committed exactly the previewed route: same path, same cost ({BrickTerrainCosts.Format(plan.CostTenths)} in {plan.StepCount} steps)",
                done != null && done.From == plan.From && done.To == plan.To && done.CostTenths == plan.CostTenths && done.Path.SequenceEqual(plan.Path) &&
                a.Shadow != null && a.Shadow.Accepted && a.Shadow.Plan.Path.SequenceEqual(plan.Path),
                $"preview {plan}; clicked {(done != null ? done.ToString() : "none")}");
            int walkedTenths = after.spent - a.Before.spent;
            var stop1 = forecast.HasForecast ? forecast.Stops[0] : default;
            Check($"{label}: this turn walked exactly to the forecast's first stop ({stop1.Cell}, path index {stop1.PathIndex}) and paid exactly its share " +
                  $"({BrickTerrainCosts.Format(stop1.SpentTenths)}), never the whole route ahead",
                forecast.HasForecast && after.pos == stop1.Cell && walkedTenths == stop1.SpentTenths && after.remaining == a.Before.remaining - walkedTenths &&
                after.turn == a.Before.turn && (forecast.Turns == 1 || walkedTenths < plan.CostTenths),
                $"before {Show(a.Before)}, after {Show(after)}; forecast {forecast}");
            Check($"{label}: {(a.ExpectArrive ? "arrived this turn, the order done" : "the rest of the route is kept as the order, waiting for " + EK)}",
                a.ExpectArrive ? after.pos == a.Target && !_boot.HasOrder : _boot.HasOrder && Nullable.Equals(_boot.World.IsCell(a.Target) ? _boot.OrderPath.Last() : (WalkCell?)null, plan.To),
                $"order {_boot.OrderPath.Count} cells; {(step != null ? step.ToString() : "no step")}");
            ShadowMatches(label);
            CheckOrderDrawn($"{label}, after the click");
            string said = step != null ? $"Order to {plan.To}: {plan.StepCount} step{(plan.StepCount == 1 ? "" : "s")}, {BrickTerrainCosts.Format(plan.CostTenths)} in all" : "?";
            Check($"{label}: the HUD said what was committed and what this turn walked", help.Contains(said) && (_boot.HelpText.text ?? "").Contains(_boot.ThisTurnText()), Excerpt(help, "Order to"));
            CheckMarkerShown(label);
            a.Record.walkedSteps = step != null ? step.StepsWalked : 0;
            a.Record.walkedTenths = walkedTenths;
            a.Record.arrived = step != null && step.Arrived;
            a.Record.stopCell = after.pos.ToString();
            a.Record.turnsForecast = forecast.Turns;
            a.Record.after = Show(after);
            _report.orders.Add(a.Record);
            (a.View.Length == 0 ? _report.steps : _report.extraSteps).Add(new StepRecord
            {
                index = a.Index, kind = "order", from = a.Before.pos.ToString(), to = a.Target.ToString(),
                terrain = BrickTerrainCosts.NameOf(_boot.World.TerrainOf(plan.To)), previewKind = plan.Kind.ToString(), previewTenths = plan.CostTenths,
                pathSteps = plan.StepCount, path = string.Join(" ", plan.Path), actualTenths = walkedTenths, accumulatedTenths = after.spent,
                remainingBeforeTenths = a.Before.remaining, remainingAfterTenths = after.remaining, turn = after.turn, accepted = step != null && step.Accepted,
                reason = step != null ? step.Note : "", before = Show(a.Before), after = Show(after), cutawayLayer = _boot.CutawayLayer,
                hudShowedPreview = true, hudShowedResult = true, view = a.View.Length == 0 ? "Scale0, the round-8 view" : a.View,
                scale = BrickScaleLadder.VisualName(_boot.VisualStep),
            });
            return true;
        }

        /// Round 14: the end-turn key, the player's explicit end of turn: a new turn LATCHED at the time tier of the step on screen (its
        /// movement that tier's), then the order's next part walked, animated, exactly once; the shadow does the same.
        private IEnumerator EndTurnStep(int index, string view, string frame = null)
        {
            _step = $"end-turn-{index}";
            var before = Triple();
            int tier = BrickScaleLadder.TimeTierAt(_boot.VisualStep);
            bool hadOrder = _boot.HasOrder;
            // Round 19: the reserved key first (Space: kept free, read by nothing): pressed and held two frames, it changes nothing.
            foreach (var reserved in BrickChunkBootstrap.ReservedKeys)
            {
                string moveBefore = _boot.LastMove;
                var stepBefore = _boot.LastOrderStep;
                int issued = _boot.OrdersIssued, cancelled = _boot.OrdersCancelled, switches = _boot.ModeSwitches;
                var orderBefore = _boot.OrderPath.ToArray();
                yield return PressKey(reserved);
                if (_finished) yield break;
                var mid = Triple();
                Guard(() =>
                {
                    Check($"end turn ({index}): {reserved} (reserved, inert) changed nothing: no turn, no step, no movement, the order and the HUD's last line kept",
                          mid.Equals(before) && _boot.LastMove == moveBefore && ReferenceEquals(_boot.LastOrderStep, stepBefore) &&
                          _boot.OrdersIssued == issued && _boot.OrdersCancelled == cancelled && _boot.ModeSwitches == switches &&
                          _boot.OrderPath.SequenceEqual(orderBefore),
                          $"before {Show(before)}, after {Show(mid)}");
                    return true;
                }, ExitCheckFailed);
                if (_finished) yield break;
            }
            yield return PressKey(BrickChunkBootstrap.EndTurnKeys[0]); // round 19: Enter (was Space)
            if (_finished) yield break;
            string orderDestination = _shadow.OrderDestination?.ToString() ?? "";
            var expect = _shadow.AdvanceTurn(tier);
            var rec = new OrderRecord
            {
                label = $"end turn {index} at {BrickScaleLadder.VisualName(_boot.VisualStep)}", view = view.Length == 0 ? "Scale0, the round-8 view" : view,
                kind = "end-turn", from = before.pos.ToString(), destination = hadOrder ? orderDestination : "",
                tier = tier, allowance = BrickScaleLadder.TurnAllowanceTenths(tier), before = Show(before),
            };
            yield return WatchAnimation(rec, frame, expect.StepsWalked > 0);
            if (_finished) yield break;
            Guard(() =>
            {
                var after = Triple();
                string help = _boot.HelpText.text ?? "";
                int allowance = BrickScaleLadder.TurnAllowanceTenths(tier);
                Check($"end turn ({index}): {EK} ends the turn: turn {before.turn} -> {before.turn + 1}, latched at time tier {tier} (the zoom on screen): " +
                      $"{BrickTerrainCosts.Format(allowance)} movement, then the order's next part walked ({expect.StepsWalked} steps, {BrickTerrainCosts.Format(expect.SpentTenths)})",
                    after.turn == before.turn + 1 && _boot.TurnTier == tier && _boot.TurnAllowanceTenths == allowance &&
                    after.remaining == allowance - expect.SpentTenths && after.spent == before.spent + expect.SpentTenths,
                    $"before {Show(before)}, after {Show(after)}; tier {_boot.TurnTier}");
                ShadowMatches($"end turn ({index})");
                CheckOrderDrawn($"end turn ({index})");
                Check($"end turn ({index}): the HUD says the turn and its tier", help.Contains($"Turn {after.turn} ({BrickScaleLadder.TimeTierText(tier)}).") &&
                      help.Contains(_boot.TimeText()), Excerpt(help, "Turn "));
                rec.walkedSteps = expect.StepsWalked;
                rec.walkedTenths = expect.SpentTenths;
                rec.arrived = expect.Arrived;
                rec.stopCell = after.pos.ToString();
                rec.after = Show(after);
                _report.orders.Add(rec);
                (view.Length == 0 ? _report.steps : _report.extraSteps).Add(new StepRecord
                {
                    index = index, kind = "end turn", from = before.pos.ToString(), to = after.pos.ToString(), terrain = "",
                    previewKind = "", previewTenths = 0, actualTenths = expect.SpentTenths, accumulatedTenths = after.spent,
                    remainingBeforeTenths = before.remaining, remainingAfterTenths = after.remaining, turn = after.turn,
                    accepted = true, reason = expect.Note, before = Show(before), after = Show(after), cutawayLayer = _boot.CutawayLayer,
                    hudShowedPreview = false, hudShowedResult = true, view = view.Length == 0 ? "Scale0, the round-8 view" : view,
                    scale = BrickScaleLadder.VisualName(_boot.VisualStep),
                });
                return true;
            }, ExitCheckFailed);
        }

        /// Round 14: Esc cancels what is left of the order: nothing refunded or spent, the unit stays; the shadow does the same.
        private IEnumerator EscCancel(string label)
        {
            var before = Triple();
            bool had = _boot.HasOrder;
            yield return PressKey(Key.Escape);
            if (_finished) yield break;
            bool cancelled = _shadow.CancelOrder();
            Guard(() =>
            {
                Check($"{label}: Esc cancelled the order ({(had ? "there was one" : "none")}): no order left, the unit where it stood, nothing spent or refunded",
                    cancelled == had && !_boot.HasOrder && Triple() == before && _boot.OrdersCancelled == _shadow.OrdersCancelled,
                    $"before {Show(before)}, after {Show(Triple())}");
                ShadowMatches(label);
                CheckOrderDrawn(label);
                return true;
            }, ExitCheckFailed);
        }

        private bool CheckSessionTotals()
        {
            _step = "session-totals";
            var orders = _report.steps.Where(st => st.kind == "order").ToList();
            _report.sessionSpentTenths = _boot.SpentTenths;
            _report.sessionSteps = _boot.Steps;
            _report.sessionDistinctCosts = string.Join(", ", new SortedSet<int>(orders.Select(st => st.actualTenths)).Select(BrickTerrainCosts.Format));
            Check("the session: 3 clicks (2 orders arrived at once, 1 over budget walked to its first stop and waited), 1 " + EK + " press that walked it on to the deck; " +
                  "the unit on the deck, every order arrived exactly once, nothing waiting",
                _report.steps.Count == 4 && orders.Count == 3 && _boot.MarkerCell == Deck && _boot.OrdersIssued == 3 && _boot.OrdersArrived == 3 && !_boot.HasOrder && _boot.Turn == 2,
                $"{_report.steps.Count} actions; {Show(Triple())}; issued {_boot.OrdersIssued}, arrived {_boot.OrdersArrived}");
            ShadowMatches("after the session");
            CheckHudPanels("after the session");
            return true;
        }

        // ------------------------------------------------------------------ scales (round 10, as amended: 2 x 2 x 2)

        /// The scale probe runs after this session step: the marker then stands on the bridge deck, the landmark.
        private const int ScaleProbeAfterStep = 4;

        /// One wheel notch through the zoom controller's own handler: positive steps out (coarser), negative in. The
        /// pointer is then parked again for the new camera (the parking spot depends on the view).
        private IEnumerator Wheel(float notch)
        {
            QueueMouseState(OffBoardPoint(), scrollY: notch);
            yield return null;
            yield return null;
            QueueMouseState(OffBoardPoint());
            yield return null;
            yield return null;
        }

        private IEnumerator Park()
        {
            QueueMouse(OffBoardPoint());
            yield return null;
            yield return null;
        }

        private Vector3 _hoverWorld;

        /// Points the virtual mouse at a cell: a visible point on its floor that the picking resolves to it.
        private IEnumerator HoverAt(WalkCell target)
        {
            var aim = AimAt(target);
            if (!Guard(() => CheckAimable(target, aim), ExitCheckFailed) || !aim.HasValue) yield break;
            _hoverWorld = aim.Value.world;
            QueueMouse(aim.Value.screen);
            yield return null;
            yield return null;
        }

        /// Presses C until the cutaway is at `floor` (V for NoCut), each press checked as a view change (A2).
        private IEnumerator CutTo(int floor, string label)
        {
            while (_boot.CutawayLayer != floor && !_finished)
            {
                bool all = floor == BrickWalkPicking.NoCut;
                var before = Triple();
                int cutBefore = _boot.CutawayLayer;
                int expected = all ? BrickWalkPicking.NoCut : _boot.NextCutDown(cutBefore);
                yield return PressKey(all ? Key.V : Key.C);
                if (_finished) yield break;
                if (!Guard(() => CheckView($"{(all ? "V" : "C")} ({label})", before, cutBefore, expected), ExitCheckFailed)) yield break;
                if (!all && expected < floor) yield break;
            }
        }

        private IEnumerator ScaleProbe()
        {
            // Round 12: this probe looks and points only. The unit is deselected first (a click on it), so a click at a coarse
            // scale only points; the moves at every scale are exercised in MovesProbe. Selected again at the end.
            yield return ClickUnit("before the scale probe: deselect", expectSelected: false);
            if (_finished) yield break;
            _step = "scale-fine";
            yield return Park();
            if (_finished) yield break;
            string fineBefore = TerrainSnapshot();
            string rulesBefore = RulesSnapshot();
            string gridBefore = GridSnapshot();
            var nearPos = _cam.transform.position;
            var nearRot = _cam.transform.rotation;
            var markerBefore = Triple();
            if (!Guard(() => CheckScaleDrawn("fine scale, before the wheel"), ExitCheckFailed)) yield break;
            yield return HoverAt(Deck);
            if (_finished) yield break;
            if (!Guard(() => CheckScaleHover(Deck, "fine scale"), ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("scale-fine", true, null, _hoverWorld), ExitCheckFailed)) yield break;
            yield return Park();
            if (_finished) yield break;

            foreach (var (zoom, scale) in new[] { (ScaleLevel.Scale1, BrickScale.Parent), (ScaleLevel.Scale2, BrickScale.Grandparent) })
            {
                string name = BrickScales.NameOf(scale);
                _step = "scale-" + name;
                var before = Triple();
                yield return Wheel(-1f); // round 12: the wheel down (towards you) zooms out
                if (_finished) yield break;
                if (!Guard(() => CheckZoom($"wheel down (towards you): out to the {name} scale", before, zoom), ExitCheckFailed)) yield break;
                if (!Guard(() => CheckRules($"{name} scale", rulesBefore), ExitCheckFailed)) yield break;
                _step = "scale-" + name + "-metric";
                if (!Guard(() => MeasureAtEqualViewpoint(scale), ExitCheckFailed)) yield break;
                if (_render && !Guard(() => Capture("scale-" + name, false, null, null, ScanScene), ExitCheckFailed)) yield break;
                if (scale == BrickScale.Parent)
                {
                    yield return CompareAtOnePose();
                    if (_finished) yield break;
                }
                _step = "scale-" + name + "-deck";
                yield return PointAtDisplayed(Deck, $"{name} scale, cutaway off");
                if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
                if (!Guard(() => CheckScaleHover(Deck, $"{name} scale, cutaway off"), ExitCheckFailed)) yield break;
                if (_render && !Guard(() => Capture("scale-" + name, true, null, _hoverWorld), ExitCheckFailed)) yield break;
                // Round 11: the same hover without the HUD, so the lit cube and the terrain inside it are seen whole.
                if (_render && !Guard(() => Capture($"scale-{name}-cube", false, null, _hoverWorld), ExitCheckFailed)) yield break;
                // Round 12: the deck is the unit's own cell: a click there selects the unit at this scale, a second deselects it.
                yield return ClickUnit($"{name} scale, the unit on the deck clicked", expectSelected: true);
                if (_finished) yield break;
                yield return ClickUnit($"{name} scale, the unit clicked again", expectSelected: false);
                if (_finished) yield break;
                if (scale == BrickScale.Parent)
                {
                    yield return SlopeCubeProbe();
                    if (_finished) yield break;
                }
                if (scale == BrickScale.Grandparent)
                {
                    // Round 11: the lit cube from an oblique angle (turned 15 degrees, tilted 20 towards the horizon), the deck
                    // aimed at again from the drawn geometry and picked in that view; then R, back to the zoom pose.
                    _step = "scale-grandparent-oblique";
                    yield return PressKey(Key.PageDown);
                    yield return PressKey(Key.PageDown);
                    yield return PressKey(Key.Q);
                    if (_finished) yield break;
                    yield return Park();
                    yield return PointAtDisplayed(Deck, "grandparent scale, turned and tilted");
                    if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
                    if (!Guard(() => CheckScaleHover(Deck, "grandparent scale, turned and tilted"), ExitCheckFailed)) yield break;
                    if (_render && !Guard(() => Capture("scale-grandparent-oblique", true, null, _hoverWorld), ExitCheckFailed)) yield break;
                    if (_render && !Guard(() => Capture("scale-grandparent-oblique-cube", false, null, _hoverWorld), ExitCheckFailed)) yield break;
                    yield return PressKey(Key.R);
                    if (_finished) yield break;
                    if (!Guard(() =>
                    {
                        Check("grandparent scale: R puts the camera back at the zoom controller's pose", _boot.OrbitIsReset &&
                            _boot.ZoomPosePosition.Equals(_cam.transform.position) && _boot.ZoomPoseRotation.Equals(_cam.transform.rotation), PoseText());
                        return true;
                    }, ExitCheckFailed)) yield break;
                }
                yield return Park();
                _step = "scale-" + name + "-cutaway";
                yield return CutTo(2, name + " scale");
                if (_finished) yield break;
                if (!Guard(() => CheckScaleDrawn($"{name} scale, cut at floor 2"), ExitCheckFailed)) yield break;
                if (_render && !Guard(() => Capture($"scale-{name}-cutaway", false, null, null, ScanScene), ExitCheckFailed)) yield break;
                yield return PointAtDisplayed(TunnelCell, $"{name} scale, cut at floor 2");
                if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
                if (!Guard(() => CheckScaleHover(TunnelCell, $"{name} scale, cut at floor 2"), ExitCheckFailed)) yield break;
                if (_render && !Guard(() => Capture($"scale-{name}-cutaway", true, null, _hoverWorld), ExitCheckFailed)) yield break;
                yield return CoarseClick(TunnelCell, $"{name} scale, cut at floor 2, clicked on the tunnel floor");
                if (_finished) yield break;
                yield return Park();
                yield return CutTo(BrickWalkPicking.NoCut, name + " scale");
                if (_finished) yield break;
            }

            _step = "scale-return";
            foreach (var zoom in new[] { ScaleLevel.Scale1, ScaleLevel.Scale0 })
            {
                var before = Triple();
                yield return Wheel(1f); // round 12: the wheel up (away from you) zooms in
                if (_finished) yield break;
                if (!Guard(() => CheckZoom($"wheel up (away from you): in to {zoom}", before, zoom), ExitCheckFailed)) yield break;
            }
            yield return Park();
            if (_finished) yield break;
            if (!Guard(() => CheckExactReturn(fineBefore, rulesBefore, gridBefore, nearPos, nearRot, markerBefore), ExitCheckFailed)) yield break;
            yield return ClickUnit("after the scale probe: select again", expectSelected: true);
            if (_finished) yield break;
            _report.scaleProbe =
                $"After step {ScaleProbeAfterStep}, marker on {_boot.MarkerCell}. At each scale (fine, parent, grandparent) the deck was " +
                "pointed at, and under a cut at floor 2 the tunnel floor: each named its scale's cell (picked by that scale's pitch), " +
                "its own surface of that cell and the fine hex; the two are different surfaces of one cell, drawn at different heights. " +
                "With the unit deselected, clicks at the coarse scales moved nothing; a click on the unit's own cell selected and " +
                "deselected it at each scale (round 12). The terrain was drawn as each scale's meshes (one per cube, made from the " +
                "fine cubes) and counted at one viewpoint against the cubes. Round 11 review: from the parent's pose the bridge was drawn " +
                "as each of the three scales in turn; pointing at a hexagon whose cell has no chunk column on the board lit no cube; " +
                "on the hillside, where a slope rises past its floor's cube, the cube above (holding the point) was lit; a refusal's " +
                "flash ended when the wheel zoomed out. Back in through every scale, the fine cubes, rules, outlines, marker and camera were exactly as before.";
        }

        /// A2: a zoom step is a view. It moves the camera to the zoom pose for the new scale (turned by the orbit, if
        /// any), changes what is drawn and which cells are shown, and nothing else.
        private bool CheckZoom(string label, WalkerState before, ScaleLevel expected)
        {
            var after = Triple();
            bool unchanged = before == after;
            _report.viewChanges.Add(new ViewRecord
            {
                key = label, cutBefore = _boot.CutawayLayer, cutAfter = _boot.CutawayLayer, before = Show(before), after = Show(after), unchanged = unchanged,
            });
            Check($"{label}: the zoom is now {expected}", _boot.ZoomLevel == expected, _boot.ZoomLevel.ToString());
            Check($"{label}: the view change moved and spent nothing: position, spent and steps unchanged (A2)", unchanged,
                $"before {Show(before)}, after {Show(after)}");
            Check($"{label}: the camera is at the zoom controller's pose for {expected}, turned by the orbit", PoseMatchesOrbit(out string pose), pose);
            CheckScaleDrawn(label);
            CheckMarkerShown(label);
            return true;
        }

        /// What a scale draws, against BrickScales and BrickScaleMesh derived afresh: the terrain (cubes at Scale0; at a
        /// coarse scale one mesh per cube, holding exactly the triangles derived for it, each kind in its colour), every
        /// cell's display height, the lines (Scale0 the styled fine outlines; Scale1 the parents' hexagons over the fine
        /// ones; Scale2 the grandparents' over the parents', all laid on the drawn floors), the marker's height and the HUD.
        // ------------------------------------------------------------------ round 12: moving at every scale

        /// Round 12: a click on the unit's own cell selects or deselects it, at any scale, and moves, spends and refuses
        /// nothing. At Scale0 the pointer is aimed at the unit's cell here; at a coarse scale the caller has put it there.
        private IEnumerator ClickUnit(string label, bool expectSelected)
        {
            _step = "select: " + label;
            var unit = _boot.MarkerCell;
            if (_boot.ActiveScale == BrickScale.Fine)
            {
                var aim = AimAt(unit);
                if (!Guard(() => CheckAimable(unit, aim), ExitCheckFailed) || !aim.HasValue) yield break;
                QueueMouse(aim.Value.screen);
                yield return null;
                yield return null;
            }
            var before = Triple();
            int refusals = _boot.Refusals;
            // Round 12 review (Codex B1): on the unit's own cell nothing is planned or drawn, at any scale, before and after.
            if (!Guard(() => CheckNoPlanOnUnit($"{label}, before the click", !expectSelected), ExitCheckFailed)) yield break;
            var screen = _mouse.position.ReadValue();
            QueueMouse(screen, leftDown: true);
            yield return null;
            yield return null;
            QueueMouse(screen);
            yield return null;
            yield return null;
            if (_finished) yield break;
            Guard(() =>
            {
                string help = _boot.HelpText.text ?? "";
                Check($"{label}: the pointer was on the unit's own cell", Nullable.Equals(_boot.HoveredCell, unit), Name(_boot.HoveredCell));
                CheckNoPlanOnUnit($"{label}, after the click (pointer still)", expectSelected);
                Check($"{label}: the click {(expectSelected ? "selected" : "deselected")} the unit and moved, spent and refused nothing",
                    _boot.UnitSelected == expectSelected && Triple() == before && _boot.Refusals == refusals && _boot.LastPlan == null,
                    $"selected {_boot.UnitSelected}; before {Show(before)}, after {Show(Triple())}");
                Check($"{label}: the HUD says so",
                    help.Contains(expectSelected ? $"Unit selected on {unit}" : "Unit deselected: clicks only point.") &&
                    help.Contains(expectSelected ? "Selected." : "Not selected."), Excerpt(help, "Unit"));
                return true;
            }, ExitCheckFailed);
        }

        // ------------------------------------------------------------------ round 13: the route and the ladder

        /// Round 13: the route drawn for a plan, checked against this test's own walk of the path: prefix sums of each step's
        /// cost read from the grid's links; each turn reaches the farthest cell whose cost from the turn's start fits its
        /// budget (turn 1: what the plan says is left; later turns: a whole allowance). The white part, the red part, the
        /// numbered labels and the HUD's route line must all say exactly that. `expected` (pinned in .NET,
        /// BrickRound13Tests) is checked too when given: (turn, cell, path index, spent, budget).
        private bool CheckRoute(string label, WalkPlan plan, (int turn, WalkCell cell, int index, int spent, int budget)[] expected = null)
        {
            string help = _boot.HelpText.text ?? "";
            var labels = _boot.RouteLabelsShown;
            bool routed = plan != null && plan.Path.Count >= 2 && (plan.Kind == WalkPlanKind.Move || plan.Kind == WalkPlanKind.TooFar);
            if (!routed)
            {
                Check($"{label}: no route ({(plan != null ? plan.Kind.ToString() : "no plan")}), so no line, no turn number and no forecast",
                    _boot.PathCellsDrawn.Count == 0 && !_boot.PathLineRenderer.enabled && !_boot.PathLaterLineRenderer.enabled && labels.Count == 0 &&
                    !help.Contains("Route"), $"{_boot.PathCellsDrawn.Count} cells, {labels.Count} labels");
                return true;
            }
            var world = _boot.World;
            int whole = _boot.ForecastAllowanceTenths;
            var prefix = new int[plan.Path.Count];
            for (int i = 1; i < plan.Path.Count; i++)
                prefix[i] = prefix[i - 1] + world.Classify(plan.Path[i - 1], plan.Path[i]).CostTenths;
            var oracle = new List<(int turn, int index, int spent, int budget)>();
            int from = 0, turn = 1, cap = plan.RemainingTenths, last = plan.Path.Count - 1;
            while (true)
            {
                int reach = from;
                while (reach < last && prefix[reach + 1] - prefix[from] <= cap) reach++;
                oracle.Add((turn, reach, prefix[reach] - prefix[from], cap));
                if (reach == last) break;
                if (reach == from && cap == whole) { oracle = null; break; }
                from = reach;
                turn++;
                cap = whole;
            }
            var f = _boot.RouteForecast;
            string Stops(IEnumerable<(int t, int i, int s, int b)> st) => string.Join("; ", st.Select(x => $"{x.t}@{x.i} {x.s}/{x.b}"));
            var got = f != null && f.HasForecast ? f.Stops.Select(x => (x.Turn, x.PathIndex, x.SpentTenths, x.BudgetTenths)).ToList() : new List<(int, int, int, int)>();
            Check($"{label}: the route's turn stops are this test's own walk of the path's link costs: {(oracle != null ? Stops(oracle) : "no forecast")}",
                f != null && (oracle == null ? !f.HasForecast : f.HasForecast && got.SequenceEqual(oracle)) && prefix[last] == plan.CostTenths,
                f == null ? "no forecast object" : f.HasForecast ? Stops(got) : f.NoForecastReason);
            if (expected != null)
                Check($"{label}: the stops are the ones pinned in .NET: " + string.Join("; ", expected.Select(e => $"{e.turn} on {e.cell} (index {e.index}, {e.spent} of {e.budget})")),
                    oracle != null && oracle.Count == expected.Length &&
                    expected.Select((e, i) => oracle[i].turn == e.turn && oracle[i].index == e.index && plan.Path[e.index] == e.cell && oracle[i].spent == e.spent && oracle[i].budget == e.budget).All(x => x),
                    oracle != null ? Stops(oracle) : "no forecast");
            if (oracle == null)
            {
                Check($"{label}: no forecast, so the path is red with no numbers", labels.Count == 0 && !_boot.PathLineRenderer.enabled, $"{labels.Count} labels");
                return true;
            }
            int split = oracle[0].index;
            var white = split > 0 ? plan.Path.Take(split + 1).ToList() : new List<WalkCell>();
            var red = split < last ? plan.Path.Skip(split).ToList() : new List<WalkCell>();
            Check($"{label}: white for this turn's part ({white.Count} cells), red for the later turns' ({red.Count} cells), the whole path drawn once",
                _boot.PathCellsDrawn.SequenceEqual(plan.Path) && _boot.PathTurnOneCells.SequenceEqual(white) && _boot.PathLaterCells.SequenceEqual(red) &&
                _boot.PathLineRenderer.enabled == (white.Count > 0) && _boot.PathLaterLineRenderer.enabled == (red.Count > 0) &&
                SameColour(PaperMaterials.GetColor(_boot.PathLineRenderer), BrickChunkBootstrap.PathColor) &&
                SameColour(PaperMaterials.GetColor(_boot.PathLaterLineRenderer), BrickChunkBootstrap.RefusedColor),
                $"white {string.Join(" ", _boot.PathTurnOneCells)}; red {string.Join(" ", _boot.PathLaterCells)}");
            bool labelsOk = labels.Count == oracle.Count;
            for (int i = 0; labelsOk && i < oracle.Count; i++)
            {
                var l = labels[i];
                labelsOk = l.Text == oracle[i].turn.ToString(System.Globalization.CultureInfo.InvariantCulture) && l.Turn == oracle[i].turn &&
                           Nullable.Equals(l.Cell, plan.Path[oracle[i].index]) && l.FontSize >= 20 && l.Size.x >= 28f && l.Size.y >= 28f;
            }
            Check($"{label}: a number on every turn stop, in order: " + string.Join(", ", oracle.Select(o => $"{o.turn} on {plan.Path[o.index]}")) +
                  " (bold, at least 20 px in a 28 px box: the number, not the colour, carries the turn)",
                labelsOk && labels[labels.Count - 1].OnScreen, string.Join("; ", labels.Select(l => $"'{l.Text}' on {Name(l.Cell)} at ({l.Screen.x:0},{l.Screen.y:0}){(l.OnScreen ? "" : " off screen")}")));
            // Round 13 review (Codex B1, AGY): every number shown is wholly on screen and clear of the others.
            var shown = labels.Where(l => l.OnScreen).ToList();
            float sw = _cam.pixelWidth, sh = _cam.pixelHeight;
            bool inside = shown.All(l => l.Box.xMin >= 0f && l.Box.yMin >= 0f && l.Box.xMax <= sw && l.Box.yMax <= sh);
            bool apart = true;
            for (int i = 0; i < shown.Count; i++)
                for (int j = i + 1; j < shown.Count; j++)
                    if (shown[i].Box.Overlaps(shown[j].Box)) apart = false;
            Check($"{label}: every turn number shown lies wholly on the {sw:0} x {sh:0} screen and clear of the others", inside && apart,
                string.Join("; ", shown.Select(l => $"'{l.Text}' box ({l.Box.xMin:0},{l.Box.yMin:0})-({l.Box.xMax:0},{l.Box.yMax:0})")));
            string routeText = BrickChunkBootstrap.ForecastText(plan, f);
            Check($"{label}: the HUD's route line says it: \"{routeText}\" (a click commits it)",
                routeText.Length > 0 && help.Contains(routeText) && (oracle.Count == 1 ? routeText.Contains("1 turn") : routeText.Contains($"{oracle.Count} turns")) &&
                help.Contains("(a click commits it)"), Excerpt(help, "Route"));
            _report.routes.Add(new RouteRecord
            {
                label = label, plan = plan.ToString(), stops = Stops(oracle),
                labels = string.Join("; ", labels.Select(l => $"{l.Text} on {Name(l.Cell)} at ({l.Screen.x:0},{l.Screen.y:0})")),
            });
            return true;
        }

        private IEnumerator ClickWhereThePointerIs()
        {
            var screen = _mouse.position.ReadValue();
            QueueMouse(screen, leftDown: true);
            yield return null;
            yield return null;
            QueueMouse(screen);
            yield return null;
            yield return null;
        }

        /// Round 13's numbered route, as round 14 has it (owner: "if you click on a path that's three away ... it should move to the
        /// one by the end of this turn, and then the next turn it should move to the two ... as long as you keep moving the turn
        /// forward"): previewed (white, red, numbered), COMMITTED by one click, waited on, left alone by every view-only input,
        /// cancelled with Esc (budget exact), reissued, and walked a turn per end-turn press until it arrives, exactly once.
        private IEnumerator RouteProbe()
        {
            _step = "route";
            yield return Park();
            if (_finished) yield break;
            const string fine = "route probe, Scale0";
            yield return EndTurnStep(301, fine);
            if (_finished) yield break;
            // 1. The fine preview: white as far as this turn pays, red beyond, a number on each stop.
            yield return HoverAt(TunnelCell);
            if (_finished) yield break;
            if (!Guard(() => CheckRoute("route probe, Scale0: to the tunnel floor", _boot.HoverPlan), ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("route-turns-fine", true, null, _hoverWorld), ExitCheckFailed)) yield break;
            // 2. The parent scale: [1,7] f1, P[0,3]'s centre, more than a turn away.
            yield return ZoomStep(-1f, ScaleLevel.Scale1, "route probe: wheel down, out to the parent scale");
            if (_finished) yield break;
            var road = C(1, 7, 1);
            _step = "route-parent";
            yield return PointAtDisplayed(road, "route probe, parent scale: pointing at [1,7] f1");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            if (!Guard(() =>
            {
                var plan = _boot.HoverPlan;
                Check("route probe, parent scale: the destination is P[0,3]'s centre [1,7] f1, more than this turn pays",
                    Nullable.Equals(_boot.HoverDestination, road) && plan != null && plan.Kind == WalkPlanKind.TooFar, plan?.ToString() ?? "no plan");
                CheckRoute("route probe, parent scale: to [1,7] f1", plan);
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("route-turns-parent", true, null, _hoverWorld), ExitCheckFailed)) yield break;
            // 3. One click commits it: the unit walks this turn's part (watched) and waits; the order is drawn apart from the preview.
            var first = new AttemptState { Index = 302, Target = road, View = "route probe, parent scale", Frame = "order-parent", ExpectArrive = false };
            yield return ClickAndWatch(first);
            if (_finished || !Guard(() => CheckAttempt(first), ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("order-committed-parent", true, null, _hoverWorld), ExitCheckFailed)) yield break;
            yield return NoAutoAdvance("route probe: the committed order waits", 1.2f);
            if (_finished) yield break;
            // 4. View-only inputs with the order waiting: none moves the unit, spends, or touches the order.
            yield return ViewOnlyInputs("route probe, an order waiting");
            if (_finished) yield break;
            // 5. Esc cancels it; an end-turn press then walks nothing; the turn's movement is what the walk left (nothing refunded).
            yield return EscCancel("route probe: Esc");
            if (_finished) yield break;
            if (_render && !Guard(() => Capture("order-cancelled-parent", true, null, null), ExitCheckFailed)) yield break;
            yield return EndTurnStep(303, "route probe, parent scale, after the cancel");
            if (_finished) yield break;
            // 6. Reissued, and walked a turn per end-turn press until it arrives, exactly once.
            yield return PointAtDisplayed(road, "route probe, parent scale: pointing at [1,7] f1 again");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            var again = new AttemptState { Index = 304, Target = road, View = "route probe, parent scale", ExpectArrive = false,
                                           MidWalk = MidWalkZoomOutAndIn, MidWalkLabel = "a zoom out to x4 and back in to x2" };
            int arrivedBefore = _boot.OrdersArrived;
            yield return ClickAndWatch(again);
            if (_finished) yield break;
            if (again.Plan != null) again.ExpectArrive = again.Plan.CanMove;
            if (!Guard(() => CheckAttempt(again), ExitCheckFailed)) yield break;
            int spaces = 0;
            while (_boot.HasOrder && spaces < 8 && !_finished)
            {
                yield return EndTurnStep(305 + spaces, "route probe, parent scale", spaces == 0 ? "order-parent-turn2" : null);
                spaces++;
            }
            if (_finished) yield break;
            yield return EndTurnStep(320, "route probe, parent scale, after the arrival");
            if (_finished) yield break;
            Guard(() =>
            {
                Check("route probe: the reissued order arrived exactly once, on [1,7] f1, after its " + EK + " presses; a further " + EK + " press walked nothing",
                    _boot.MarkerCell == road && !_boot.HasOrder && _boot.OrdersArrived == arrivedBefore + 1, Show(Triple()));
                return true;
            }, ExitCheckFailed);
            // Deselected (a click on the unit's own cell, at this scale): no route at all; selected again.
            yield return PointAtDisplayed(road, "route probe, parent scale: pointing at the unit's own cell");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            yield return ClickUnit("route probe: deselect", false);
            if (_finished) yield break;
            yield return PointAtDisplayed(C(2, 4, 3), "route probe, parent scale, the unit deselected: pointing at [2,4] f3");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            if (!Guard(() => CheckRoute("route probe: the unit deselected, pointing at [2,4] f3", _boot.HoverPlan), ExitCheckFailed)) yield break;
            yield return PointAtDisplayed(road, "route probe, parent scale: pointing at the unit's own cell again");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            yield return ClickUnit("route probe: select again", true);
            if (_finished) yield break;
            yield return Park();
            yield return ZoomStep(1f, ScaleLevel.Scale0, "route probe: wheel up, back in to Scale0");
            if (_finished) yield break;
            _report.routeProbe =
                "Scale0: the tunnel floor previewed (white this turn, red later, numbered). Parent scale: [1,7] f1 (P[0,3]'s centre), more than a turn " +
                "away: one click committed it; the unit walked to stop 1 (watched frame by frame) and waited 1.2 s untouched; the wheel, Q/E, " +
                "PgUp/PgDn, R, C and V changed nothing; Esc cancelled it (nothing refunded); " + EK + " walked nothing; reissued, it was walked a turn per " +
                "" + EK + " and arrived exactly once; one more " + EK + " press walked nothing. Deselected: no route. Every step matched the shadow walker.";
        }

        /// Round 14 correction pass, the owner's acceptance wording: "click a 3-turn destination once -> visibly animate segment to stop 1,
        /// wait, next explicit advance -> stop 2; next -> stop 3, exactly once". At x4, on a whole turn, ONE click on a destination
        /// whose forecast is exactly three turns (chosen from what this view shows: ThreeTurnDestination); the walk to stop 1
        /// watched frame by frame and pictured at a quarter, a half and three quarters; a wait; ONE end-turn press: the walk to stop 2,
        /// watched and pictured; a wait; ONE end-turn press: the walk to stop 3, the destination, where the order arrives. Checked: three
        /// distinct stops, the forecast's own; every leg walked; the turn up by exactly one per end-turn press and not at the click; the order
        /// arriving exactly once, on the third leg only; each leg's in-between frames at distinct places. Then the unit walks back to
        /// where it stood ([1,7] f1) and one end-turn press starts a whole turn, so the probes after this one start exactly as before it
        /// (only the turn numbers move on).
        private IEnumerator ThreeTurnProbe()
        {
            _step = "three-turn";
            yield return Park();
            if (_finished) yield break;
            var home = _boot.MarkerCell;
            int cutBefore = _boot.CutawayLayer;
            if (cutBefore != BrickWalkPicking.NoCut)
            {
                yield return CutTo(BrickWalkPicking.NoCut, "three-turn probe: every floor shown");
                if (_finished) yield break;
            }
            if (_boot.HasOrder || _boot.RemainingTenths != _boot.TurnAllowanceTenths)
            {
                yield return EndTurnStep(329, "three-turn probe, x1: a whole turn first");
                if (_finished) yield break;
            }
            yield return ZoomStep(-1f, ScaleLevel.Scale1, "three-turn probe: wheel down, out to x2");
            yield return ZoomStep(-1f, ScaleLevel.Scale2, "three-turn probe: wheel down, out to x4");
            if (_finished) yield break;
            if (!_boot.OrbitIsReset)
            {
                yield return PressKey(Key.R); // the zoom pose, as a player who has not turned sees it
                yield return Park();
                if (_finished) yield break;
            }
            _step = "three-turn-x4";
            var rec = _report.threeTurn;
            rec.view = "x4 (visual step 2, grandparent hexes), the zoom pose, HUD panels shown";
            rec.from = _boot.MarkerCell.ToString();
            rec.turnAtClick = _boot.Turn;
            rec.movementAtClickTenths = _boot.RemainingTenths;
            rec.allowanceTenths = _boot.TurnAllowanceTenths;
            var choice = ThreeTurnDestination(out string why);
            rec.selection = why;
            if (!Guard(() =>
            {
                Check("three-turn probe, x4: on a whole turn there is a destination a click here sends the unit to, exactly three turns away by its forecast, " +
                      "its three stops on screen", choice.HasValue && _boot.RemainingTenths == _boot.TurnAllowanceTenths, why);
                return true;
            }, ExitCheckFailed) || !choice.HasValue) yield break;
            var target = choice.Value.cell;
            var forecast = choice.Value.forecast;
            rec.destination = target.ToString();
            rec.forecast = forecast.ToString();
            rec.forecastTurns = forecast.Turns;
            rec.stops = string.Join("; ", forecast.Stops.Select(st => st.Cell.ToString()));
            yield return PointAtDisplayed(target, $"three-turn probe, x4: pointing at {target}");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            var plan = _boot.HoverPlan;
            if (!Guard(() =>
            {
                var f = plan != null ? TurnForecast.For(_boot.World, plan, _boot.ForecastAllowanceTenths) : null;
                Check($"three-turn probe, x4: the preview goes to {target}, more than this turn pays, and its forecast is exactly three turns with the chosen stops ({rec.stops})",
                    Nullable.Equals(_boot.HoverDestination, target) && plan != null && plan.To == target && plan.Kind == WalkPlanKind.TooFar &&
                    f != null && f.HasForecast && f.Turns == 3 && f.Stops.Select(st => st.Cell).SequenceEqual(forecast.Stops.Select(st => st.Cell)),
                    $"destination {Name(_boot.HoverDestination)}; {(plan != null ? plan.ToString() : "no plan")}; {(f != null ? f.ToString() : "no forecast")}");
                CheckRoute($"three-turn probe, x4: to {target}", plan);
                var labels = _boot.RouteLabelsShown;
                rec.previewLabels = string.Join("; ", labels.Select(l => $"'{l.Text}' on {Name(l.Cell)}"));
                Check("three-turn probe, x4: the preview numbers its three stops 1, 2 and 3",
                    labels.Count == 3 && labels.Select(l => l.Text).SequenceEqual(new[] { "1", "2", "3" }) &&
                    labels.Select(l => l.Cell).SequenceEqual(forecast.Stops.Select(st => (WalkCell?)st.Cell)), rec.previewLabels);
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("three-turn-x4-route", true, null, _hoverWorld), ExitCheckFailed)) yield break;
            int arrivedBefore = _boot.OrdersArrived;
            // 1. ONE click: the whole route committed; this turn's part walked to stop 1, watched and pictured; then it waits.
            var start = Triple();
            var click = new AttemptState { Index = 330, Target = target, View = "three-turn probe, x4", Frame = "three-turn-x4", ExpectArrive = false };
            yield return ClickAndWatch(click);
            if (_finished || !Guard(() => CheckAttempt(click), ExitCheckFailed)) yield break;
            rec.legs.Add(Leg("the click", start, _report.orders[_report.orders.Count - 1]));
            yield return Park();
            if (_render && !Guard(() => Capture("three-turn-x4-stop1", true, null, null), ExitCheckFailed)) yield break;
            yield return NoAutoAdvance("three-turn probe: the order waits at stop 1", 1.2f);
            if (_finished) yield break;
            // 2. ONE end-turn press: the next turn; the walk to stop 2, watched and pictured; then it waits.
            var before2 = Triple();
            yield return EndTurnStep(331, "three-turn probe, x4", "three-turn-x4");
            if (_finished) yield break;
            rec.legs.Add(Leg("" + EK + " 1", before2, _report.orders[_report.orders.Count - 1]));
            if (_render && !Guard(() => Capture("three-turn-x4-stop2", true, null, null), ExitCheckFailed)) yield break;
            yield return NoAutoAdvance("three-turn probe: the order waits at stop 2", 1.2f);
            if (_finished) yield break;
            // 3. ONE end-turn press: the walk to stop 3, the destination; the order arrives.
            var before3 = Triple();
            yield return EndTurnStep(332, "three-turn probe, x4", "three-turn-x4");
            if (_finished) yield break;
            rec.legs.Add(Leg("" + EK + " 2", before3, _report.orders[_report.orders.Count - 1]));
            if (_render && !Guard(() => Capture("three-turn-x4-arrived", true, null, null), ExitCheckFailed)) yield break;
            if (_render)
                rec.stills = "brick-three-turn-x4-route-hud.png (the preview, numbered); brick-three-turn-x4-stop1-hud.png; brick-three-turn-x4-stop2-hud.png; " +
                             "brick-three-turn-x4-arrived-hud.png";
            if (!Guard(() =>
            {
                var legs = rec.legs;
                var stops = forecast.Stops.Select(st => st.Cell.ToString()).ToList();
                bool three = legs.Count == 3;
                string shown = string.Join(" | ", legs.Select(l => $"{l.kind}: turn {l.turnBefore} -> {l.turnAfter}, {l.from} -> {l.stop}, {l.walkedSteps} steps " +
                                                                    $"({BrickTerrainCosts.Format(l.walkedTenths)}), arrived {l.arrived}, order left {l.hasOrderAfter}, " +
                                                                    $"orders arrived {l.ordersArrivedAfter}, {l.animInBetween} in-between frames at {l.animDistinctInBetween} places, " +
                                                                    $"{l.picturesTaken} pictures"));
                bool distinct = three && new HashSet<string> { rec.from, legs[0].stop, legs[1].stop, legs[2].stop }.Count == 4;
                bool asForecast = three && legs.Select(l => l.stop).SequenceEqual(stops) && legs[2].stop == target.ToString() && _boot.MarkerCell == target;
                bool walked = three && legs.All(l => l.walkedSteps > 0);
                Check($"three-turn probe: one click and two {EK} presses walked the unit to three distinct numbered stops, the forecast's own ({rec.stops}), every leg moving",
                    three && distinct && asForecast && walked, shown);
                bool once = three && !legs[0].arrived && !legs[1].arrived && legs[2].arrived && legs[0].hasOrderAfter && legs[1].hasOrderAfter && !legs[2].hasOrderAfter &&
                            legs[0].ordersArrivedAfter == arrivedBefore && legs[1].ordersArrivedAfter == arrivedBefore && legs[2].ordersArrivedAfter == arrivedBefore + 1;
                Check("three-turn probe: the order arrived exactly once, on the third leg, and not before", once, shown);
                bool turns = three && legs[0].turnAfter == legs[0].turnBefore && legs[1].turnAfter == legs[1].turnBefore + 1 &&
                             legs[2].turnAfter == legs[2].turnBefore + 1 && legs[2].turnAfter == rec.turnAtClick + 2;
                Check("three-turn probe: the turn went up by exactly one at each " + EK + " press and not at the click", turns, shown);
                bool frames = three && legs.All(l => l.animDistinctInBetween >= 3 && (!_render || (l.picturesTaken == 3 && l.picturesBetweenAndApart)));
                Check("three-turn probe: every leg was seen walking: at least three in-between frames at distinct places" +
                      (_render ? ", and three pictures each, strictly between the leg's start and stop and apart from each other" : ""), frames, shown);
                rec.pass = three && distinct && asForecast && walked && once && turns && frames;
                return true;
            }, ExitCheckFailed)) yield break;
            // Back where it stood, then a whole turn, so the probes after this one start exactly as they did before it.
            _step = "three-turn-back";
            yield return Park();
            yield return ZoomStep(1f, ScaleLevel.Scale1, "three-turn probe: wheel up, in to x2");
            if (_finished) yield break;
            yield return PointAtDisplayed(home, $"three-turn probe, x2: pointing at {home} to walk back");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            if (!Guard(() =>
            {
                Check($"three-turn probe, x2: the way back goes to {home}", Nullable.Equals(_boot.HoverDestination, home), $"destination {Name(_boot.HoverDestination)}");
                return true;
            }, ExitCheckFailed)) yield break;
            var back = new AttemptState { Index = 333, Target = home, View = "three-turn probe, x2, the walk back", ExpectArrive = false };
            yield return ClickAndWatch(back);
            if (_finished) yield break;
            if (back.Plan != null) back.ExpectArrive = back.Plan.CanMove;
            if (!Guard(() => CheckAttempt(back), ExitCheckFailed)) yield break;
            int spaces = 0;
            while (_boot.HasOrder && spaces < 8 && !_finished)
            {
                yield return EndTurnStep(334 + spaces, "three-turn probe, x2, the walk back");
                spaces++;
            }
            if (_finished) yield break;
            yield return EndTurnStep(343, "three-turn probe, x2: a whole turn for the next probe");
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check($"three-turn probe: back on {home} after {spaces} {EK} press(es), no order, and a whole turn ({BrickTerrainCosts.Format(_boot.TurnAllowanceTenths)}) at time tier 0",
                    _boot.MarkerCell == home && !_boot.HasOrder && _boot.RemainingTenths == _boot.TurnAllowanceTenths && _boot.TurnTier == 0, Show(Triple()));
                return true;
            }, ExitCheckFailed)) yield break;
            yield return Park();
            yield return ZoomStep(1f, ScaleLevel.Scale0, "three-turn probe: wheel up, back in to x1");
            if (_finished) yield break;
            if (cutBefore != BrickWalkPicking.NoCut)
            {
                yield return CutTo(cutBefore, "three-turn probe: the cut as it was");
                if (_finished) yield break;
            }
            var lg = rec.legs;
            _report.threeTurnProbe =
                $"x4, on a whole turn ({BrickTerrainCosts.Format(rec.movementAtClickTenths)}): ONE click on {rec.destination}, more than a turn away, the forecast exactly " +
                $"three turns ({rec.forecast}); the preview numbered {rec.previewLabels}. The click walked {lg[0].walkedSteps} steps to stop 1 {lg[0].stop} " +
                $"(turn {lg[0].turnAfter}) and the order waited 1.2 s; {EK} 1 (turn {lg[1].turnAfter}) walked {lg[1].walkedSteps} steps to stop 2 {lg[1].stop} and it " +
                $"waited 1.2 s; {EK} 2 (turn {lg[2].turnAfter}) walked {lg[2].walkedSteps} steps to stop 3 {lg[2].stop}, where the order arrived, exactly once. Each leg " +
                $"was watched frame by frame ({lg[0].animDistinctInBetween}, {lg[1].animDistinctInBetween} and {lg[2].animDistinctInBetween} distinct in-between places)" +
                (_render ? " and pictured at a quarter, a half and three quarters (brick-three-turn-x4-turnN-walk-1/2/3-hud.png)" : "") +
                $". Every step matched the shadow walker. Then it walked back to {home} ({spaces} {EK} press(es)) and one more {EK} press started a whole turn.";
        }

        /// One leg of the three-turn probe as the walker and the marker did it; the pictures' marker places are those WatchAnimation took.
        private ThreeTurnLeg Leg(string kind, WalkerState before, OrderRecord order)
        {
            var after = Triple();
            var pts = _boot.AnimationPoints;
            Vector3 a = pts.Count > 0 ? pts[0] : Vector3.zero, b = pts.Count > 0 ? pts[pts.Count - 1] : Vector3.zero;
            var caps = _lastCaptures.ToList();
            bool between = pts.Count >= 2 && caps.All(c => (c - a).magnitude > 0.05f && (c - b).magnitude > 0.05f);
            bool apart = true;
            for (int i = 0; i < caps.Count; i++)
                for (int j = i + 1; j < caps.Count; j++)
                    if ((caps[i] - caps[j]).magnitude <= 0.05f) apart = false;
            return new ThreeTurnLeg
            {
                kind = kind, turnBefore = before.turn, turnAfter = after.turn, from = before.pos.ToString(), stop = after.pos.ToString(),
                walkedSteps = order.walkedSteps, walkedTenths = order.walkedTenths, arrived = order.arrived,
                ordersArrivedAfter = _boot.OrdersArrived, hasOrderAfter = _boot.HasOrder,
                animSamples = order.animSamples, animInBetween = order.animInBetween, animDistinctInBetween = order.animDistinctInBetween,
                frames = order.animFrames, picturesTaken = caps.Count, picturesBetweenAndApart = caps.Count > 0 && between && apart,
            };
        }

        /// The HUD panels' places in a 1280 x 720 frame of the camera (pixels from the bottom left), as the render run draws them
        /// (the right panel taken down to y = 60 for the order's lines): what the three-turn probe's stops keep clear of.
        private static readonly Rect[] ThreeTurnHudRef = { Rect.MinMaxRect(0f, 250f, 385f, 720f), Rect.MinMaxRect(905f, 60f, 1280f, 720f) };

        /// A world point in a fixed 1280 x 720 frame of this camera (same vertical field; the horizontal scaled to 16:9), so the
        /// headless run (1904 x 984) and the render run (1280 x 720) judge the same pose alike.
        private Vector2? RefPixel(Vector3 world)
        {
            var v = _cam.WorldToViewportPoint(world);
            if (v.z <= 0f) return null;
            float xn = (2f * v.x - 1f) * _cam.aspect / (16f / 9f);
            return new Vector2((xn + 1f) * 0.5f * 1280f, v.y * 720f);
        }

        private static bool InFrame(Vector2 p, float margin) => p.x >= margin && p.x <= 1280f - margin && p.y >= margin && p.y <= 720f - margin;

        private static bool ClearOfHud(Vector2 p) => InFrame(p, 48f) && !ThreeTurnHudRef.Any(r => r.Contains(p));

        /// The three-turn probe's destination, chosen from what this view shows, the same way in every run: a fine cell a click at
        /// this step sends the unit to (its coarse surface's centre landing, BrickCoarseMove, its floor's top inside its cube's
        /// tier), whose forecast from where the unit stands, on this turn, is exactly three turns, with all three stops on screen.
        /// Preferred: the most stops clear of the HUD panels, then the whole route clear, then the most even legs, then the most of
        /// the route clear, then south, then west, then the lower floor.
        private (WalkCell cell, TurnForecast forecast)? ThreeTurnDestination(out string why)
        {
            var scale = _boot.ActiveScale;
            var level = _boot.ActiveLevel;
            int size = BrickScaleMesh.CubeSizeOf(scale);
            var start = _boot.MarkerCell;
            bool OnScreen(WalkCell c) { var q = RefPixel(_boot.MarkerPoint(c)); return q.HasValue && InFrame(q.Value, 24f); }
            bool Clear(WalkCell c) { var q = RefPixel(_boot.MarkerPoint(c)); return q.HasValue && ClearOfHud(q.Value); }
            int landings = 0, onScreen = 0, threeTurns = 0, stopsOnScreen = 0, allStopsClear = 0;
            WalkCell bestCell = default;
            TurnForecast bestForecast = null;
            (int stopsClear, int allClear, int minLeg, int clearPath, int row, int column, int floor) bestKey = default;
            string bestNote = "";
            foreach (var x in _boot.Grid.Cells)
            {
                if (x == start || x.Floor % size == 0 || !level.TryGetSurface(x, out var surface)) continue;
                if (BrickCoarseMove.Destination(surface, BrickScaleMesh.TierOf(scale, x.Floor)) != x) continue;
                landings++;
                if (!OnScreen(x)) continue;
                onScreen++;
                var plan = _shadow.Plan(x);
                if (plan == null || plan.Path.Count < 2) continue;
                var f = TurnForecast.For(_boot.World, plan, _boot.ForecastAllowanceTenths);
                if (!f.HasForecast || f.Turns != 3) continue;
                threeTurns++;
                if (!f.Stops.All(st => OnScreen(st.Cell))) continue;
                stopsOnScreen++;
                int stopsClear = f.Stops.Count(st => Clear(st.Cell));
                if (stopsClear == 3) allStopsClear++;
                int clearPath = plan.Path.Count(Clear);
                int minLeg = Math.Min(f.Stops[0].PathIndex, Math.Min(f.Stops[1].PathIndex - f.Stops[0].PathIndex, f.Stops[2].PathIndex - f.Stops[1].PathIndex));
                // Higher is better on the first four; then south (lower row), then west (lower column), then the lower floor.
                var key = (stopsClear, clearPath == plan.Path.Count ? 1 : 0, minLeg, clearPath, -x.Column.Row, -x.Column.Column, -x.Floor);
                if (bestForecast == null || key.CompareTo(bestKey) > 0)
                {
                    bestKey = key;
                    bestCell = x;
                    bestForecast = f;
                    bestNote = $"{plan.StepCount} steps, {BrickTerrainCosts.Format(plan.CostTenths)}; legs of {f.Stops[0].PathIndex}, " +
                               $"{f.Stops[1].PathIndex - f.Stops[0].PathIndex} and {f.Stops[2].PathIndex - f.Stops[1].PathIndex} steps; {stopsClear} of its 3 stops and " +
                               $"{clearPath} of the route's {plan.Path.Count} cells clear of the HUD panels; its surface {(surface.Members.All(m => m.Floor == x.Floor) ? "flat" : "not flat")}";
                }
            }
            why = $"at {BrickScales.NameOf(scale)} from {start} with {BrickTerrainCosts.Format(_boot.RemainingTenths)} of {BrickTerrainCosts.Format(_boot.TurnAllowanceTenths)}: " +
                  $"{landings} cells a click sends the unit to; {onScreen} of them on screen; {threeTurns} exactly three turns away; {stopsOnScreen} with all three " +
                  $"stops on screen, {allStopsClear} with all three clear of the HUD panels" +
                  (bestForecast != null ? $"; chosen {bestCell}: {bestNote}; forecast {bestForecast}" : "; none chosen");
            return bestForecast != null ? (bestCell, bestForecast) : ((WalkCell, TurnForecast)?)null;
        }

        /// Round 14 (packet D.4): every view-only input with an order waiting: the wheel out and in, Q, E, Page Down, Page Up, R,
        /// C, V. None moves the unit, spends, refunds, ends a turn or touches the order.
        private IEnumerator ViewOnlyInputs(string label)
        {
            var steps = new (string name, IEnumerator run)[]
            {
                ("wheel down (out)", Wheel(-1f)), ("wheel up (in)", Wheel(1f)), ("Q", PressKey(Key.Q)), ("E", PressKey(Key.E)),
                ("Page Down", PressKey(Key.PageDown)), ("Page Up", PressKey(Key.PageUp)),
                ("W held", HoldKey(Key.W, 8)), ("A held", HoldKey(Key.A, 8)), ("S held", HoldKey(Key.S, 8)), ("D held", HoldKey(Key.D, 8)),
                ("middle-drag (turn)", ViewDrag()), ("F", PressKey(Key.F)), ("R", PressKey(Key.R)),
                ("C", PressKey(Key.C)), ("V", PressKey(Key.V)), ("H (panels off)", PressKey(Key.H)), ("H (panels on)", PressKey(Key.H)),
            };
            // Round 16: the H hint is on screen in the bottom-left corner with the panels shown, names H, and is clear of both panels.
            {
                var hint = _boot.HudHint;
                var r = _boot.HudHintScreenRect();
                var panels = _boot.HudPanelScreenRects();
                Check($"{label}: the H hint is on screen, bottom left, clear of both panels, and says \"{BrickChunkBootstrap.HudHintText(true)}\"",
                    _boot.HudShown && hint != null && hint.gameObject.activeInHierarchy && hint.text == BrickChunkBootstrap.HudHintText(true) &&
                    r.width > 8f && r.height > 8f && r.xMin >= 0f && r.yMin >= 0f && r.xMin <= 16f && r.yMin <= 16f && panels.All(p => !p.Overlaps(r)),
                    $"hint '{hint?.text}' at {r}; panels {string.Join(", ", panels)}; screen {Screen.width}x{Screen.height}");
            }
            foreach (var (name, run) in steps)
            {
                var before = Triple();
                var order = _boot.OrderPath.ToList();
                int tier = _boot.TurnTier, allowance = _boot.TurnAllowanceTenths;
                if (name.StartsWith("H ("))
                    for (int wait = 0; wait < 120 && _boot.FocusSettling; wait++) yield return null; // round 16: H measured from a settled view
                var camPos = _cam.transform.position;
                var camRot = _cam.transform.rotation;
                yield return run;
                if (_finished) yield break;
                bool same = Triple() == before && _boot.OrderPath.SequenceEqual(order) && _boot.TurnTier == tier && _boot.TurnAllowanceTenths == allowance && !_boot.MarkerAnimating;
                if (name == "H (panels off)")
                    Check($"{label}: H hid both HUD panels", !_boot.HudShown && !_boot.StatusPanel.gameObject.activeSelf && !_boot.HelpPanel.gameObject.activeSelf, "");
                if (name == "H (panels on)")
                    Check($"{label}: H showed both HUD panels again", _boot.HudShown && _boot.StatusPanel.gameObject.activeSelf && _boot.HelpPanel.gameObject.activeSelf, "");
                // Round 16: the hint stays through both presses and names the other way each time; H leaves the camera where it was.
                if (name.StartsWith("H ("))
                {
                    var hint = _boot.HudHint;
                    Check($"{label}: {name}: the H hint stays on screen and now says \"{BrickChunkBootstrap.HudHintText(_boot.HudShown)}\"",
                        hint != null && hint.gameObject.activeInHierarchy && hint.text == BrickChunkBootstrap.HudHintText(_boot.HudShown) &&
                        _boot.HudHintScreenRect().width > 8f, $"hint '{hint?.text}' at {_boot.HudHintScreenRect()}");
                    Check($"{label}: {name}: the camera has not moved or turned", _cam.transform.position == camPos && _cam.transform.rotation == camRot,
                        $"camera {camPos} -> {_cam.transform.position}");
                }
                Check($"{label}: {name} is a view: the unit, its movement, its turn and tier and its order are untouched", same,
                    $"before {Show(before)}, after {Show(Triple())}; order {order.Count} -> {_boot.OrderPath.Count}");
                _report.viewChanges.Add(new ViewRecord { key = $"{label}: {name}", cutBefore = 0, cutAfter = _boot.CutawayLayer, before = Show(before), after = Show(Triple()), unchanged = same });
            }
            ShadowMatches(label + ", after the view-only inputs");
        }

        /// Round 15: a middle-drag that turns the view, as a view-only input (ViewOnlyInputs): 80 px right and 20 px up, let go.
        private IEnumerator ViewDrag()
        {
            var a = new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f);
            QueueMouseState(a, middle: true);
            yield return null;
            yield return null;
            QueueMouseState(a + new Vector2(80f, 20f), middle: true);
            yield return null;
            yield return null;
            QueueMouseState(a + new Vector2(80f, 20f));
            yield return null;
            yield return null;
            yield return WaitSeconds(BrickChunkBootstrap.DragClickGuardSeconds + 0.05f);
        }

        /// Round 14 B (owner: "the one would just connect to the other"): at x4, a committed route from the board out across its old
        /// edge into the ground round it, walked a turn per end-turn press until it arrives; its step costs recorded; the seam pictured with no
        /// highlight at x2, x4 and x8, oblique.
        private IEnumerator BoundaryProbe()
        {
            _step = "boundary";
            yield return Park();
            yield return ZoomStep(-1f, ScaleLevel.Scale1, "boundary probe: out to x2");
            yield return ZoomStep(-1f, ScaleLevel.Scale2, "boundary probe: out to x4");
            if (_finished) yield break;
            yield return PointAtDisplayed(BoundaryTarget, "boundary probe, x4: pointing at the ground south of the old board");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            WalkPlan preview = _boot.HoverPlan;
            if (!Guard(() =>
            {
                bool offBoard = _boot.HoverDestination.HasValue && !_boot.World.IsBoard(_boot.HoverDestination.Value.Column);
                Check("boundary probe: the destination, a hex centre south of the old board, lies off the board, and the route there leaves the board",
                    offBoard && preview != null && preview.Path.Any(c => _boot.World.IsBoard(c.Column)) && preview.Path.Any(c => !_boot.World.IsBoard(c.Column)),
                    $"destination {Name(_boot.HoverDestination)}; {preview}");
                CheckRoute("boundary probe, x4", preview);
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("boundary-route-x4", true, null, _hoverWorld), ExitCheckFailed)) yield break;
            var go = new AttemptState { Index = 401, Target = preview.To, View = "boundary probe, x4", Frame = "boundary-order-x4", ExpectArrive = preview.CanMove };
            yield return ClickAndWatch(go);
            if (_finished || !Guard(() => CheckAttempt(go), ExitCheckFailed)) yield break;
            int spaces = 0;
            while (_boot.HasOrder && spaces < 8 && !_finished)
            {
                yield return EndTurnStep(402 + spaces, "boundary probe, x4", spaces == 0 ? "boundary-turn2-x4" : null);
                spaces++;
            }
            if (_finished) yield break;
            var costs = TurnForecast.StepCostsOf(_boot.World, preview.Path);
            int crossing = -1;
            var crossings = new List<string>();
            for (int i = 0; i + 1 < preview.Path.Count; i++)
                if (_boot.World.IsBoard(preview.Path[i].Column) != _boot.World.IsBoard(preview.Path[i + 1].Column))
                {
                    if (crossing < 0 && _boot.World.IsBoard(preview.Path[i].Column)) crossing = i;
                    crossings.Add($"step {i + 1} {(_boot.World.IsBoard(preview.Path[i].Column) ? "out" : "in")}: {preview.Path[i]} -> {preview.Path[i + 1]} ({BrickTerrainCosts.Format(costs[i])})");
                }
            Guard(() =>
            {
                Check($"boundary probe: the route crossed the old edge (step {crossing + 1}: {(crossing >= 0 ? preview.Path[crossing] + " -> " + preview.Path[crossing + 1] : "none")}, " +
                      $"a walk link like any other, {(crossing >= 0 ? BrickTerrainCosts.Format(costs[crossing]) : "-")}) and arrived on {preview.To} after {spaces} {EK} press(es)",
                    crossing >= 0 && _boot.MarkerCell == preview.To && !_boot.HasOrder, Show(Triple()));
                _report.boundaryProbe = $"x4: {preview.From} -> {preview.To}: {preview.StepCount} steps, {BrickTerrainCosts.Format(preview.CostTenths)}; step costs " +
                                        string.Join(" ", costs.Select(BrickTerrainCosts.Format)) + $"; crossed the old edge at step {crossing + 1} " +
                                        $"({preview.Path[crossing]} -> {preview.Path[crossing + 1]}); every crossing: {string.Join("; ", crossings)}; arrived after {spaces} {EK} press(es). " +
                                        $"Path: {string.Join(" ", preview.Path)}";
                return true;
            }, ExitCheckFailed);
            yield return Park();
            if (_render && !Guard(() => Capture("boundary-arrived-x4", true, null, null), ExitCheckFailed)) yield break;
            // The seam, no highlight (pointer parked, no route), oblique: x4 now, then x2 and x8.
            yield return SeamFrame("x4");
            if (_finished) yield break;
            yield return ZoomStep(1f, ScaleLevel.Scale1, "boundary probe: in to x2");
            yield return SeamFrame("x2");
            if (_finished) yield break;
            yield return ZoomStep(1f, ScaleLevel.Scale0, "boundary probe: in to x1");
            yield return SeamFrame("x1");
            if (_finished) yield break;
            yield return Park();
        }

        /// A fine cell in the ground south of the old board, seen at x4 (the boundary route's target hex).
        private static readonly WalkCell BoundaryTarget = new WalkCell(new BrickChunk(2, -6), 2);

        /// A picture of the seam, no highlight: the pointer parked, turned 180 degrees and tilted 20 towards the horizon, so the
        /// camera looks back south over the old edge; then R.
        private IEnumerator SeamFrame(string step)
        {
            yield return Park();
            if (!_render) yield break;
            for (int i = 0; i < 12; i++) yield return PressKey(Key.E); // 12 x 15 = 180 degrees
            yield return PressKey(Key.PageDown);
            yield return PressKey(Key.PageDown);
            yield return Park();
            if (_finished) yield break;
            Guard(() => Capture($"seam-{step}-oblique", false, null, null), ExitCheckFailed);
            yield return PressKey(Key.R);
            yield return Park();
        }

        /// Round 14, THE LADDER (owner: "you have a problem with matching the hexes to the chunks ... at the x16, x32, x64, and x128
        /// scales"; "I want this movement to work on the higher levels as well"): wheel down one notch at a time from x1 to x128.
        /// Every step: the readout, the camera, what is drawn (one actionable grid, the world's LOD), the walker and its tier
        /// untouched by the notch. At x8..x128 (x8 since the correction pass): the hover at a hex's centre, just inside and outside its edges, on a slope, at a
        /// lattice offset and across the old board's edge resolves to the hex the drawn hit lies in, lights that one chunk's cube
        /// and outline, and sends the unit to its centre; also from an oblique pose. At x8..x128: two orders with the same unit,
        /// each walked a turn per end-turn press (the second, one hex east from a hex centre, is the measured rate). Back up to x1.
        private IEnumerator LadderProbe()
        {
            _step = "ladder";
            if (!_boot.OrbitIsReset)
            {
                yield return PressKey(Key.R);
                if (_finished) yield break;
            }
            yield return Park();
            if (_finished) yield break;
            _report.ladderTable = BrickScaleLadder.LadderTable();
            _report.designTable = BrickScaleLadder.DesignTable();
            _report.timeTierTable = BrickScaleLadder.TimeTierTable();
            Log("SCALE LADDER (visual steps, binary) against GAMEPLAY SCALES (decimal = time tiers):\n" + _report.ladderTable + _report.designTable + _report.timeTierTable);
            var down = new Vector3[BrickScaleLadder.VisualSteps];
            var downRot = new Quaternion[BrickScaleLadder.VisualSteps];
            float distanceX4 = 0f;
            for (int k = 0; k < BrickScaleLadder.VisualSteps; k++)
            {
                var before = Triple();
                int tierBefore = _boot.TurnTier, allowanceBefore = _boot.TurnAllowanceTenths;
                if (k > 0)
                {
                    yield return Wheel(-1f); // down: out
                    if (_finished) yield break;
                }
                int step = k;
                _step = $"ladder-{BrickScaleLadder.VisualName(step)}";
                if (step == 2) distanceX4 = (_cam.transform.position - _boot.OrbitPivot).magnitude;
                var record = new LadderRecord();
                if (!Guard(() => CheckLadderStep(step, before, tierBefore, allowanceBefore, distanceX4, record), ExitCheckFailed)) yield break;
                down[step] = _cam.transform.position;
                downRot[step] = _cam.transform.rotation;
                if (_render)
                {
                    if (step >= BrickScaleLadder.InteractiveVisualSteps)
                    {
                        var pivot = _cam.WorldToScreenPoint(_boot.OrbitPivot);
                        QueueMouse(new Vector2(pivot.x, pivot.y));
                        yield return null;
                        yield return null;
                        if (_finished) yield break;
                    }
                    record.frame = $"brick-ladder-{BrickScaleLadder.VisualName(step)}-hud.png";
                    if (!Guard(() => Capture($"ladder-{BrickScaleLadder.VisualName(step)}", true, null), ExitCheckFailed)) yield break;
                    yield return Park();
                    if (_finished) yield break;
                }
                _report.ladder.Add(record);
                if (step >= 3) // round 14 correction pass: x8 too (it draws the sampled world and the actionable grid, as x16 .. x128 do)
                {
                    yield return IdentityProbe(step);
                    if (_finished) yield break;
                }
                if (step == 4)
                {
                    yield return ClickUnitOnGround("x16, a click on the unit as drawn", false);
                    yield return ClickUnitOnGround("x16, a click on the unit again", true);
                    if (_finished) yield break;
                }
                if (step == 3)
                {
                    yield return UnderBridgeProbe();
                    if (_finished) yield break;
                }
                if (step >= 3)
                {
                    yield return FixedPoints(step);
                    if (_finished) yield break;
                }
                if (step >= 3)
                {
                    yield return MoveAtStep(step);
                    if (_finished) yield break;
                }
            }
            for (int k = BrickScaleLadder.TopVisualStep - 1; k >= 0; k--)
            {
                var before = Triple();
                int tierBefore = _boot.TurnTier, allowanceBefore = _boot.TurnAllowanceTenths;
                yield return Wheel(1f); // up: in
                if (_finished) yield break;
                int step = k;
                if (!Guard(() =>
                {
                    bool overview = step >= BrickScaleLadder.InteractiveVisualSteps;
                    Check($"ladder, back up to {BrickScaleLadder.VisualName(step)}: the same visual step and camera pose as on the way down; " +
                          $"the {(overview ? "sampled world drawn" : "detail and the far ground drawn, clip planes back to their defaults")}; the notch moved nothing, " +
                          "spent and refunded nothing, and the tier stayed latched",
                        _boot.VisualStep == step && _cam.transform.position.Equals(down[step]) && _cam.transform.rotation.Equals(downRot[step]) &&
                        (overview ? _boot.OverviewGroundRenderer.enabled
                                  : !_boot.OverviewGroundRenderer.enabled && _boot.FarGroundRenderer.enabled &&
                                    _cam.nearClipPlane == _boot.DefaultNearClip && _cam.farClipPlane == _boot.DefaultFarClip) &&
                        Triple() == before && _boot.TurnTier == tierBefore && _boot.TurnAllowanceTenths == allowanceBefore,
                        $"step {_boot.VisualStep}; camera {_cam.transform.position} vs {down[step]}; {Show(Triple())}; tier {_boot.TurnTier}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            Guard(() =>
            {
                Check("ladder: back at x1 the view is the round-8 fixed view again (Scale0's zoom pose, no turn), the detail grid drawn, the sampled world hidden",
                    _boot.VisualStep == 0 && _boot.ZoomLevel == ScaleLevel.Scale0 && _boot.OrbitIsReset && _cam.transform.position.Equals(_boot.ZoomPosePosition) &&
                    _boot.GridLevelRenderer.enabled && !_boot.OverviewGroundRenderer.enabled && _boot.PlaceLabelsShown.Count == 0, $"step {_boot.VisualStep}");
                ShadowMatches("ladder, back at x1");
                _report.ladderProbe =
                    "Wheel down from x1 to x128, one notch a step, then back up: every notch moved, spent and refunded nothing and left the tier latched. " +
                    "x1, x2, x4: the detail grid (board and ring) and the far ground. x8 .. x128: the world sampled at the step's spacing, board and " +
                    "world alike, one grid of actionable hexes (each one chunk column). At x8 .. x128 the hover was probed at centres, edges, a slope, a " +
                    "lattice offset and across the old edge, and from an oblique pose. At x8 .. x128 the same unit took two orders a step, each walked a " +
                    "turn per " + EK + " press; the tier latched at each " + EK + " press was the zoom's.";
                return true;
            }, ExitCheckFailed);
        }

        /// One visual step: the readout (visual step; decimal scale = time tier; exact ratio; the tier of the turn and of the next),
        /// the camera, what is drawn, the drawn lines lying on the actionable lattice and nothing finer, the LOD counts, the marker's
        /// and route's legibility, and the notch a view: walker, movement and latched tier untouched.
        private bool CheckLadderStep(int k, WalkerState before, int tierBefore, int allowanceBefore, float distanceX4, LadderRecord record)
        {
            long two = 1L << k;
            int g = k >= 7 ? 2 : k >= 4 ? 1 : 0;           // this test's own reading of "the largest g with 10^g <= 2^k", for k = 0..7
            long ten = g == 2 ? 100 : g == 1 ? 10 : 1;
            string ratio = $"{two} / {ten} = {((decimal)two / ten).ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture)}";
            string status = _boot.StatusText.text ?? "";
            string help = _boot.HelpText.text ?? "";
            bool overview = k >= BrickScaleLadder.InteractiveVisualSteps;
            Check($"ladder {k}: visual step {k} = x{two} (binary); decimal scale {g} = x{ten} is the time tier; the HUD gives both, the exact ratio and the turn's tiers apart from the zoom",
                _boot.VisualStep == k && _boot.GameplayScale == g && _boot.IsOverview == overview && _boot.NextTurnTier == g &&
                status.Contains($"visual step {k} of 0-7 = x{two} (binary LOD)") && status.Contains($"gameplay scale {g} = x{ten} (decimal) = the time tier:\n    {BrickScaleLadder.TimeTierText(g)}") &&
                status.Contains($"hex / space = {ratio} (exact)") && help.Contains(_boot.TimeText()) && help.Contains(_boot.ThisTurnText()) && help.Contains(_boot.ZoomLine()),
                Excerpt(status, "SCALES") + " | " + Excerpt(help, "TIME"));
            Check($"ladder {k}: the notch is a view: the unit, its movement, its turn and its latched tier ({tierBefore}, {BrickTerrainCosts.Format(allowanceBefore)}) untouched",
                Triple() == before && _boot.TurnTier == tierBefore && _boot.TurnAllowanceTenths == allowanceBefore, $"before {Show(before)}, after {Show(Triple())}; tier {_boot.TurnTier}");
            var pos = _cam.transform.position;
            float distance = (pos - _boot.OrbitPivot).magnitude;
            // Round 15: the far plane is sized by the pose's distance from the landmark (the overview poses are its offsets); the
            // view now turns round the pose's aim (OrbitPivot), whose distance scales the same way.
            BrickChunkBootstrap.LandmarkFrame(out var landmark, out _);
            float fromLandmark = (pos - landmark).magnitude;
            if (overview)
            {
                Check($"ladder {k}: the camera is the x4 pose's offset times {1 << (k - 2)}, same aim; the far plane widened for the distance, the near one unchanged",
                    pos.Equals(_boot.OverviewPosePosition(k)) && _cam.transform.rotation.Equals(_boot.OverviewPoseRotation) &&
                    Mathf.Abs(distance / distanceX4 - (1 << (k - 2))) < 1e-3f * (1 << (k - 2)) && _cam.nearClipPlane == _boot.DefaultNearClip &&
                    Mathf.Approximately(_cam.farClipPlane, Mathf.Max(_boot.DefaultFarClip, 8f * fromLandmark)),
                    $"distance {distance:0.00}; near {_cam.nearClipPlane}, far {_cam.farClipPlane}");
                var o = _boot.ActiveOverview;
                var ground = _boot.OverviewGroundRenderer.GetComponent<MeshFilter>().sharedMesh;
                int triangles = 0;
                for (int m = 0; m < ground.subMeshCount; m++) triangles += (int)ground.GetIndexCount(m) / 3;
                var lines = _boot.OverviewLinesRenderer.GetComponent<MeshFilter>().sharedMesh;
                Check($"ladder {k}: one surface: the world sampled every {o.Grid.Spacing} cubes, board and world alike ({o.Grid.PointCount} points, {triangles} " +
                      $"triangles, {o.Grid.BoardTriangles} over the board); no cube, no round-11 mesh, no ring, no far ground drawn",
                    _boot.OverviewGroundRenderer.enabled && ground.vertexCount == o.Grid.PointCount && triangles == o.Grid.DrawnTriangles &&
                    _boot.FineCubesDrawn == 0 && _boot.TerrainMeshesDrawn == 0 && !_boot.RingCubesRenderer.enabled && !_boot.FarGroundRenderer.enabled &&
                    !_boot.GridLevelRenderer.enabled && !_boot.CellLinesRenderer.enabled,
                    $"{ground.vertexCount} vertices, {triangles} triangles; cubes {_boot.FineCubesDrawn}, meshes {_boot.TerrainMeshesDrawn}");
                // The drawn lines: every piece on an edge of THE actionable lattice (BrickScaleLadder.ActionableCellAt), none finer.
                double s = BrickScaleLadder.VisualFactor(k), off = BrickScales.OffsetX6(k + 1) / 6.0, worst = 0;
                int pieces = 0;
                foreach (var (a, b) in o.VisualSegments)
                {
                    double mx = 0.5 * (a.x + b.x) / _boot.CellSize, mz = 0.5 * (a.z + b.z) / _boot.CellSize;
                    var c = BrickHexGrid.Pick((mx - off) / s, mz / s);
                    worst = Math.Max(worst, Math.Abs(BrickHexGrid.Margin(c, (mx - off) / s, mz / s)) * s);
                    pieces++;
                }
                var lineRenderers = _boot.OverviewLinesRenderer.transform.parent.GetComponentsInChildren<MeshRenderer>(false)
                                         .Where(r => r.enabled && r != _boot.OverviewGroundRenderer).Select(r => r.name).ToList();
                Check($"ladder {k}: ONE grid: the {o.VisualHexes} black hexes drawn ({pieces} pieces) lie on the edges of the step's actionable lattice " +
                      $"(each hex one chunk column, {BrickScaleLadder.VisualCubeSize(k)} cubes across), within 0.001 cube; no other grid is drawn",
                    pieces > 0 && worst < 1e-3 && lines.vertexCount == 4 * o.VisualSegments.Count && lineRenderers.All(n => n == "Overview actionable hexes"),
                    $"worst {worst:0.000000}; enabled line meshes: {string.Join(", ", lineRenderers)}");
                var places = _boot.PlaceLabelsShown;
                Check($"ladder {k}: the home board and the unit are named on the map, their boxes apart (legible)",
                    places.Count == 2 && places[0].Text == "home board" && places[1].Text == "unit" && !(places[0].OnScreen && places[1].OnScreen && places[0].Box.Overlaps(places[1].Box)),
                    string.Join("; ", places.Select(p => $"{p.Text} at ({p.Screen.x:0},{p.Screen.y:0}){(p.OnScreen ? "" : " off screen")}")));
                record.groundPoints = o.Grid.PointCount;
                record.groundTriangles = triangles;
                record.boardTriangles = o.Grid.BoardTriangles;
                record.worldTriangles = o.Grid.WorldTriangles;
                record.visualHexes = o.VisualHexes;
                record.visualSegments = o.VisualSegments.Count;
                record.lineVertices = lines.vertexCount;
                record.buildMs = o.BuildMs;
                record.stepChangeMs = _boot.LastStepChangeMs;
                record.spacing = o.Grid.Spacing;
            }
            else
            {
                Check($"ladder {k}: the zoom controller's own pose for Scale{k}; the detail (board and ring) and the far ground drawn; default clip planes",
                    _boot.ZoomLevel == (k == 0 ? ScaleLevel.Scale0 : k == 1 ? ScaleLevel.Scale1 : ScaleLevel.Scale2) && pos.Equals(_boot.ZoomPosePosition) &&
                    (_boot.OverviewGroundRenderer == null || !_boot.OverviewGroundRenderer.enabled) && _boot.FarGroundRenderer.enabled &&
                    (k == 0 ? _boot.RingCubesRenderer.enabled && _boot.FineCubesDrawn > 0 : _boot.TerrainMeshesDrawn > 0) &&
                    _boot.PlaceLabelsShown.Count == 0 && _cam.nearClipPlane == _boot.DefaultNearClip && _cam.farClipPlane == _boot.DefaultFarClip,
                    $"{_boot.ZoomLevel}; {pos}; ring {_boot.RingCubesRenderer.enabled}; meshes {_boot.TerrainMeshesDrawn}");
                record.groundTriangles = k == 0 ? 0 : _boot.TerrainTrianglesDrawn;
                record.boardTriangles = -1;
                record.worldTriangles = _boot.FarGrid != null ? _boot.FarGrid.DrawnTriangles : 0;
            }
            // Legibility: the marker at least 6 px across on screen wherever it is in view; the route at least 2 px wide.
            var mp = _boot.MarkerPosition;
            float radius = 0.5f * BrickChunkBootstrap.MarkerDiameter * _boot.MarkerScale;
            var sp0 = _cam.WorldToScreenPoint(mp);
            var sp1 = _cam.WorldToScreenPoint(mp + _cam.transform.right * radius);
            float px = Mathf.Abs(sp1.x - sp0.x) * 2f;
            bool inView = sp0.z > 0 && sp0.x >= 0 && sp0.y >= 0 && sp0.x <= _cam.pixelWidth && sp0.y <= _cam.pixelHeight;
            Check($"ladder {k}: the unit stays legible: its marker is drawn {_boot.MarkerScale:0} x larger here, {px:0.0} px across on screen" + (inView ? "" : " (out of view here)"),
                !inView || px >= 6f, $"marker at screen ({sp0.x:0},{sp0.y:0}), {px:0.0} px");
            record.markerPixels = inView ? px : -1f;
            record.step = k;
            record.visualFactor = two;
            record.gameplayScale = g;
            record.gameplayFactor = ten;
            record.ratio = ratio;
            record.cameraDistance = distance;
            record.distanceOverX4 = distanceX4 > 0 ? distance / distanceX4 : 0f;
            record.nearClip = _cam.nearClipPlane;
            record.farClip = _cam.farClipPlane;
            record.renderersEnabled = _boot.GetComponentsInChildren<Renderer>(false).Count(r => r.enabled);
            return true;
        }

        /// The test's own lattice arithmetic, apart from the demo's: the level-(k+1) column whose hexagon holds (x, z).
        private static (int column, int row) OwnCellAt(int k, double x, double z)
        {
            double s = BrickScaleLadder.VisualFactor(k), off = BrickScales.OffsetX6(k + 1) / 6.0;
            var c = BrickHexGrid.Pick((x - off) / s, z / s);
            return (c.Column, c.Row);
        }

        /// Round 14 A.6: at step k the hover is pointed at a hex's centre, just inside and outside its east and north-east edges, at a
        /// lattice offset (the next row, and the shared edge's x at that row), on the steepest drawn slope nearby, and just across the
        /// old board's south and west edges. Each time: the hex lit is the one THE DRAWN HIT lies in (by this test's own arithmetic),
        /// its cube is centred on that hex and as wide, its orange outline lies on that hex's own edges, the HUD names it, and the
        /// destination is the walkable top at its centre, inside it. Then the same from an oblique pose.
        private IEnumerator IdentityProbe(int k)
        {
            _step = $"identity-{BrickScaleLadder.VisualName(k)}";
            int judgedBefore = _report.identity.Count;
            var grid = _boot.ActiveOverview.Grid;
            double s = BrickScaleLadder.VisualFactor(k);
            var pivot = _boot.OrbitPivot / _boot.CellSize;
            var cell = BrickScaleLadder.VisualCellAt(k, pivot.x, pivot.z);
            var (cx, cz) = BrickScaleLadder.VisualCentre(k, cell.column, cell.row);
            var (ncx, ncz) = BrickScaleLadder.VisualCentre(k, cell.column, cell.row + 1);
            double mx = cx + 0.5 * s, mz = cz + s, nx = -2.0 / Math.Sqrt(13), nz = -3.0 / Math.Sqrt(13);
            double best = -1, bx = cx, bz = cz;
            for (double x = cx - 3 * s; x <= cx + 3 * s; x += grid.Spacing)
                for (double z = cz - 3 * s; z <= cz + 3 * s; z += grid.Spacing)
                {
                    double h0 = grid.HeightAt(x, z), h1 = grid.HeightAt(x + grid.Spacing, z), h2 = grid.HeightAt(x, z + grid.Spacing);
                    if (double.IsNaN(h0) || double.IsNaN(h1) || double.IsNaN(h2)) continue;
                    double grad = Math.Sqrt((h1 - h0) * (h1 - h0) + (h2 - h0) * (h2 - h0)) / grid.Spacing;
                    if (grad > best) { best = grad; bx = x + 0.4 * grid.Spacing; bz = z + 0.3 * grid.Spacing; }
                }
            var points = new List<(string label, double x, double z)>
            {
                ("the centre of the hex holding the pivot", cx, cz),
                ("2% inside its east edge", cx + 0.98 * s, cz + 0.1 * s),
                ("2% outside its east edge", cx + 1.02 * s, cz + 0.1 * s),
                ("3% inside its north-east edge", mx + nx * 0.03 * s, mz + nz * 0.03 * s),
                ("3% outside its north-east edge", mx - nx * 0.03 * s, mz - nz * 0.03 * s),
                ("parity: the next (shifted) row's hex centre", ncx, ncz),
                ("parity: the shared vertical edge's x at the next row's centre", cx + s, ncz),
                ($"the steepest drawn slope within three half-widths ({best:0.###} cubes per cube)", bx, bz),
                ("just south of the old board's south edge", 3.5, -8.0 - 0.3 * grid.Spacing),
                ("just inside the old board's west edge", -8.0 + 0.3 * grid.Spacing, 0.5),
            };
            foreach (var (label, x, z) in points)
            {
                yield return AimIdentity(k, label, x, z, "zoom pose");
                if (_finished) yield break;
            }
            if (_render)
            {
                // Oblique: turned 15 degrees, tilted 20 towards the horizon; the centre, an edge point and the slope again, and a picture.
                yield return PressKey(Key.PageDown);
                yield return PressKey(Key.PageDown);
                yield return PressKey(Key.Q);
                if (_finished) yield break;
                foreach (var (label, x, z) in new[] { points[2], points[7], points[0] })
                {
                    yield return AimIdentity(k, label, x, z, "oblique");
                    if (_finished) yield break;
                }
                if (!Guard(() => Capture($"ladder-{BrickScaleLadder.VisualName(k)}-oblique", true, null), ExitCheckFailed)) yield break;
                yield return Park();
                if (!Guard(() => Capture($"seam-{BrickScaleLadder.VisualName(k)}-oblique", false, null, null), ExitCheckFailed)) yield break;
                yield return PressKey(Key.R);
                if (_finished) yield break;
            }
            // Round 14 correction pass: AimIdentity skips a point off screen or off the drawn world without a record; none may be skipped.
            int expected = points.Count + (_render ? 3 : 0), judged = _report.identity.Count - judgedBefore;
            if (!Guard(() =>
            {
                Check($"identity {BrickScaleLadder.VisualName(k)}: every one of the {expected} probe points was aimed and judged (none skipped off screen or off the drawn world)",
                    judged == expected, $"{judged} of {expected}");
                return true;
            }, ExitCheckFailed)) yield break;
            yield return Park();
        }

        private IEnumerator AimIdentity(int k, string label, double x, double z, string pose)
        {
            var grid = _boot.ActiveOverview.Grid;
            double y = grid.HeightAt(x, z);
            if (double.IsNaN(y)) yield break;
            var sp = _cam.WorldToScreenPoint(new Vector3((float)x, (float)y, (float)z) * _boot.CellSize);
            if (sp.z <= 0 || sp.x < 1 || sp.y < 1 || sp.x > _cam.pixelWidth - 1 || sp.y > _cam.pixelHeight - 1) yield break;
            QueueMouse(new Vector2(sp.x, sp.y));
            yield return null;
            yield return null;
            yield return null;
            if (_finished) yield break;
            Guard(() =>
            {
                var rec = new IdentityRecord { step = k, probe = $"{label} ({pose})", px = x, pz = z };
                var pt = _boot.OverviewHovered;
                if (!pt.HasValue)
                {
                    Check($"identity {BrickScaleLadder.VisualName(k)}, {label} ({pose}): the pointer hits the drawn world", false, "nothing hovered");
                    return true;
                }
                var p = pt.Value;
                var own = OwnCellAt(k, p.Hit.x, p.Hit.z);
                var aimed = OwnCellAt(k, x, z);
                rec.hx = p.Hit.x; rec.hy = p.Hit.y; rec.hz = p.Hit.z;
                rec.cell = BrickScaleLadder.VisualCellName(k, p.Visual.column, p.Visual.row);
                rec.expected = BrickScaleLadder.VisualCellName(k, own.column, own.row);
                rec.aimedCell = BrickScaleLadder.VisualCellName(k, aimed.column, aimed.row);
                rec.aimToHit = Math.Sqrt((p.Hit.x - x) * (p.Hit.x - x) + (p.Hit.z - z) * (p.Hit.z - z));
                rec.match = p.Visual == own;
                var edges = _boot.CubeEdgesDrawn;
                double x0 = edges.Min(e => Math.Min(e.a.x, e.b.x)), x1 = edges.Max(e => Math.Max(e.a.x, e.b.x));
                double z0 = edges.Min(e => Math.Min(e.a.z, e.b.z)), z1 = edges.Max(e => Math.Max(e.a.z, e.b.z));
                var (vx, vz) = BrickScaleLadder.VisualCentre(k, p.Visual.column, p.Visual.row);
                rec.cubeCentreDx = (x0 + x1) / 2 - vx; rec.cubeCentreDz = (z0 + z1) / 2 - vz; rec.cubeSide = x1 - x0;
                var corners = BrickScaleLadder.VisualCorners(k, p.Visual.column, p.Visual.row);
                var outline = _boot.OverviewHoverHexRenderer.GetComponent<MeshFilter>().sharedMesh.vertices;
                double worst = 0;
                foreach (var v in outline)
                {
                    double d = double.MaxValue;
                    for (int i = 0; i < 6; i++)
                    {
                        var a = corners[i]; var b = corners[(i + 1) % 6];
                        double ex = b.x - a.x, ez = b.z - a.z, t = Math.Max(0, Math.Min(1, ((v.x - a.x) * ex + (v.z - a.z) * ez) / (ex * ex + ez * ez)));
                        d = Math.Min(d, Math.Sqrt(Math.Pow(a.x + t * ex - v.x, 2) + Math.Pow(a.z + t * ez - v.z, 2)));
                    }
                    worst = Math.Max(worst, d);
                }
                rec.outlineCorners = outline.Length;
                rec.outlineMaxOff = worst;
                double ribbon = BrickChunkBootstrap.OverviewHoverHexWidth(k);
                var dest = _boot.HoverDestination;
                rec.destination = dest.HasValue ? dest.Value.ToString() : "none (on the unit, or not selected)";
                bool destInside = true;
                if (dest.HasValue && !_boot.OnUnit())
                {
                    var (dc, dr) = (dest.Value.Column.Column, dest.Value.Column.Row);
                    for (int l = 1; l < k + 1; l++) (dc, dr) = BrickScales.ParentColumn(dc, dr);
                    destInside = (dc, dr) == p.Visual && dest.Value.Column == BrickScaleLadder.CentreColumn(k, p.Visual.column, p.Visual.row);
                }
                string help = _boot.HelpText.text ?? "";
                Check($"identity {BrickScaleLadder.VisualName(k)}, {label} ({pose}): the hex lit is the one the drawn hit lies in ({rec.expected}, this test's own arithmetic); " +
                      $"one chunk: its cube centred on it, {BrickScaleLadder.VisualCubeSize(k)} cubes wide; its orange outline on its own edges; named in the HUD; " +
                      "a click there sends the unit to its centre, inside it",
                    rec.match && Math.Abs(rec.cubeCentreDx) < 1e-3 && Math.Abs(rec.cubeCentreDz) < 1e-3 && Math.Abs(rec.cubeSide - BrickScaleLadder.VisualCubeSize(k)) < 1e-3 &&
                    outline.Length > 0 && outline.Length % 4 == 0 && worst <= ribbon + 1e-3 && help.Contains(rec.cell) && destInside,
                    $"hit ({F((float)p.Hit.x)}, {F((float)p.Hit.y)}, {F((float)p.Hit.z)}) in {rec.cell}; aimed point in {rec.aimedCell}, {rec.aimToHit:0.000} cubes away; " +
                    $"cube centre off by ({rec.cubeCentreDx:0.0000}, {rec.cubeCentreDz:0.0000}), side {rec.cubeSide}; outline {outline.Length} vertices, worst {worst:0.000} " +
                    $"(ribbon {ribbon}); destination {rec.destination}");
                _report.identity.Add(rec);
                return true;
            }, ExitCheckFailed);
        }

        /// Round 14 review (Codex 6): from x8 out (and on the far ground at x1..x4) the unit is recognised where it is drawn: a click on
        /// the marker selects or deselects it and moves nothing.
        private IEnumerator ClickUnitOnGround(string label, bool expectSelected)
        {
            var c = BrickHexGrid.Centre3(_boot.MarkerCell.Column);
            var grid = _boot.ActiveOverview.Grid;
            double x = c.X3 / 3.0, z = c.Z3 / 3.0, y = grid.HeightAt(x, z);
            var sp = _cam.WorldToScreenPoint(new Vector3((float)x, (float)y, (float)z) * _boot.CellSize);
            var before = Triple();
            QueueMouse(new Vector2(sp.x, sp.y));
            yield return null;
            yield return null;
            bool on = _boot.OnUnit();
            QueueMouse(new Vector2(sp.x, sp.y), leftDown: true);
            yield return null;
            QueueMouse(new Vector2(sp.x, sp.y));
            yield return null;
            Check($"{label}: the pointer is on the unit, and the click {(expectSelected ? "selected" : "deselected")} it and moved nothing",
                on && _boot.UnitSelected == expectSelected && Triple() == before && !_boot.MarkerAnimating, $"on unit {on}; selected {_boot.UnitSelected}; {Show(Triple())}");
            yield return Park();
        }

        /// Round 14 review (Codex 4): from x8 out one surface is drawn, so a route through the tunnel under the deck must be drawn as
        /// passing underneath, never over the roof: the preview to the road north of the bridge, from where the unit stands.
        private IEnumerator UnderBridgeProbe()
        {
            _step = "under-bridge-x8";
            yield return Park();
            // Checked and pictured in the same frame: the next frame's hover (the pointer parked) replans and clears this preview.
            _boot.PreviewRouteTo(C(1, 3, 1));
            var plan = _boot.HoverPlan;
            Guard(() =>
            {
                var beneath = plan != null ? plan.Path.Where(_boot.IsBeneath).ToList() : new List<WalkCell>();
                Check("x8: the route north through the tunnel passes under the deck: the tunnel floor is drawn as an underpass (dark slate, dashed), not on the surface over it",
                    plan != null && beneath.Contains(TunnelCell) && _boot.PathUnderCells.SequenceEqual(beneath) && _boot.PathUnderRenderer.enabled &&
                    SameColour(PaperMaterials.GetColor(_boot.PathUnderRenderer), BrickChunkBootstrap.UnderColor),
                    $"{(plan != null ? plan.ToString() + ": " + string.Join(" ", plan.Path) : "no plan")}; underpass cells {string.Join(" ", _boot.PathUnderCells)}");
                return true;
            }, ExitCheckFailed);
            if (_render && !Guard(() => Capture("route-under-bridge-x8", true, null), ExitCheckFailed)) yield break;
            yield return Park();
        }

        /// Round 14 review (Codex 3): two fixed world points (the landmark, and fine column [3,3]'s centre) hovered at every step from x8
        /// out: the hex lit is always the one the drawn hit lies in; whether it is the volume parent of the previous step's hex is
        /// recorded, not assumed (hexagons of one step never tile the next: about one point in six is not nested; .NET pins the rate).
        private readonly Dictionary<string, (int column, int row)> _fixedPrevious = new Dictionary<string, (int, int)>();

        private IEnumerator FixedPoints(int k)
        {
            foreach (var (name, x, z) in new[] { ("the landmark (3.5, 4)", 3.5, 4.0), ("fine column [3,3]'s centre (8, 7)", 8.0, 7.0) })
            {
                var grid = _boot.ActiveOverview.Grid;
                double y = grid.HeightAt(x, z);
                var sp = _cam.WorldToScreenPoint(new Vector3((float)x, (float)y, (float)z) * _boot.CellSize);
                QueueMouse(new Vector2(sp.x, sp.y));
                yield return null;
                yield return null;
                yield return null;
                if (_finished) yield break;
                Guard(() =>
                {
                    var pt = _boot.OverviewHovered;
                    var own = pt.HasValue ? OwnCellAt(k, pt.Value.Hit.x, pt.Value.Hit.z) : (0, 0);
                    string nest = "first step";
                    if (_fixedPrevious.TryGetValue(name, out var prev) && pt.HasValue)
                    {
                        var parent = BrickScales.ParentColumn(prev.column, prev.row);
                        nest = parent == pt.Value.Visual ? $"nested: the volume parent of {BrickScaleLadder.VisualCellName(k - 1, prev.column, prev.row)}"
                                                         : $"NOT nested: {BrickScaleLadder.VisualCellName(k - 1, prev.column, prev.row)}'s volume parent is [{parent.column},{parent.row}]";
                    }
                    Check($"fixed point at {BrickScaleLadder.VisualName(k)}, {name}: the hex lit is the one the drawn hit lies in ({nest})",
                        pt.HasValue && pt.Value.Visual == own, pt.HasValue ? BrickScaleLadder.VisualCellName(k, pt.Value.Visual.column, pt.Value.Visual.row) : "nothing hovered");
                    if (pt.HasValue)
                    {
                        _report.nesting.Add($"{BrickScaleLadder.VisualName(k)}: {name} -> {BrickScaleLadder.VisualCellName(k, pt.Value.Visual.column, pt.Value.Visual.row)}; {nest}");
                        _fixedPrevious[name] = pt.Value.Visual;
                    }
                    return true;
                }, ExitCheckFailed);
            }
            yield return Park();
        }

        /// Round 14 C: movement at step k with the same unit. Two orders: to the centre of the hex east of the one holding the unit,
        /// then (the measured rate) one hex further east, from that centre: each committed by one click, walked a turn per end-turn press (the
        /// first end-turn press here latches this step's tier) until it arrives exactly once. Every click and the end-turn key matched by the shadow.
        private IEnumerator MoveAtStep(int k)
        {
            for (int leg = 0; leg < 2; leg++)
            {
                _step = $"move-{BrickScaleLadder.VisualName(k)}-{leg + 1}";
                // The measured rate (leg 2) starts on a whole turn of this step's tier, so its turns are the hex's own.
                if (leg == 1 && (_boot.RemainingTenths < _boot.TurnAllowanceTenths || _boot.TurnTier != BrickScaleLadder.TimeTierAt(k)))
                {
                    yield return EndTurnStep(690 + k, $"{BrickScaleLadder.VisualName(k)}, a whole turn before the measured move");
                    if (_finished) yield break;
                }
                var unitCentre = BrickHexGrid.Centre3(_boot.MarkerCell.Column);
                var here = BrickScaleLadder.VisualCellAt(k, unitCentre.X3 / 3.0, unitCentre.Z3 / 3.0);
                var target = (here.column + 1, here.row);
                var (tx, tz) = BrickScaleLadder.VisualCentre(k, target.Item1, target.Item2);
                var grid = _boot.ActiveOverview.Grid;
                // Aim near the target hex's centre (a quarter of the way to its south-west corner keeps the pointer off the marker).
                double ax = tx - 0.25 * BrickScaleLadder.VisualFactor(k), az = tz - 0.25 * BrickScaleLadder.VisualFactor(k);
                double ay = grid.HeightAt(ax, az);
                var sp = _cam.WorldToScreenPoint(new Vector3((float)ax, (float)ay, (float)az) * _boot.CellSize);
                QueueMouse(new Vector2(sp.x, sp.y));
                yield return null;
                yield return null;
                yield return null;
                if (_finished) yield break;
                var expectDest = _boot.CentreDestination(k, target);
                var plan = _boot.HoverPlan;
                if (!Guard(() =>
                {
                    Check($"move at {BrickScaleLadder.VisualName(k)} ({leg + 1}): pointing at {BrickScaleLadder.VisualCellName(k, target.Item1, target.Item2)}, the route goes to its centre " +
                          $"{Name(expectDest)} from where the unit stands",
                        _boot.OverviewHovered.HasValue && _boot.OverviewHovered.Value.Visual == target && Nullable.Equals(_boot.HoverDestination, expectDest) &&
                        plan != null && plan.From == _boot.MarkerCell && plan.To == expectDest.Value,
                        $"hovered {(_boot.OverviewHovered.HasValue ? BrickScaleLadder.VisualCellName(k, _boot.OverviewHovered.Value.Visual.column, _boot.OverviewHovered.Value.Visual.row) : "none")}; plan {plan}");
                    CheckRoute($"move at {BrickScaleLadder.VisualName(k)} ({leg + 1})", plan);
                    return true;
                }, ExitCheckFailed)) yield break;
                string frame = leg == 1 && (k == 4 || k == 7) ? $"move-{BrickScaleLadder.VisualName(k)}" : null;
                if (_render && frame != null && !Guard(() => Capture(frame + "-route", true, null), ExitCheckFailed)) yield break;
                var a = new AttemptState { Index = 500 + 10 * k + leg, Target = plan.To, View = $"{BrickScaleLadder.VisualName(k)}, the step's pose", Frame = frame, ExpectArrive = plan.CanMove };
                double ms = _boot.LastPlanMs;
                int expanded = _boot.LastPlanExpanded, componentProbe = _boot.LastPlanComponentProbe;
                yield return ClickAndWatch(a);
                if (_finished || !Guard(() => CheckAttempt(a), ExitCheckFailed)) yield break;
                int spaces = 0;
                while (_boot.HasOrder && spaces < 24 && !_finished)
                {
                    yield return EndTurnStep(600 + 10 * k + spaces, $"{BrickScaleLadder.VisualName(k)}, the step's pose", spaces == 0 ? frame : null);
                    spaces++;
                }
                if (_finished) yield break;
                var costs = TurnForecast.StepCostsOf(_boot.World, plan.Path);
                var mix = costs.GroupBy(c => c).OrderBy(gr => gr.Key).Select(gr => $"{gr.Count()} x {BrickTerrainCosts.Format(gr.Key)}");
                int tier = BrickScaleLadder.TimeTierAt(k);
                Guard(() =>
                {
                    Check($"move at {BrickScaleLadder.VisualName(k)} ({leg + 1}): arrived exactly once on {plan.To} after {spaces} {EK} press(es); this step's tier ({tier}) latched by the first",
                        _boot.MarkerCell == plan.To && !_boot.HasOrder && (spaces == 0 || _boot.TurnTier == tier), $"{Show(Triple())}; tier {_boot.TurnTier}");
                    var unitLabel = _boot.PlaceLabelsShown.Count > 1 ? _boot.PlaceLabelsShown[1] : default;
                    var top = _boot.MarkerPosition + Vector3.up * (BrickChunkBootstrap.MarkerHeight * 0.5f * _boot.MarkerScale);
                    Check($"move at {BrickScaleLadder.VisualName(k)} ({leg + 1}): after arriving, the 'unit' label is on the marker (not where the unit was)",
                        unitLabel.Text == "unit" && (unitLabel.World - top).magnitude < 1e-3f, $"label {Vec(unitLabel.World)}, marker top {Vec(top)}");
                    _report.rates.Add(new RateRecord
                    {
                        step = BrickScaleLadder.VisualName(k), leg = leg + 1, tier = tier, allowance = BrickScaleLadder.TurnAllowanceTenths(tier),
                        from = plan.From.ToString(), to = plan.To.ToString(), steps = plan.StepCount, tenths = plan.CostTenths, mix = string.Join(", ", mix),
                        kind = costs.All(c => c == 10) ? "uniform (every step 1.0)" : "terrain-modified",
                        turnsUsed = spaces + 1, turnsForecastAtClick = TurnForecast.For(_boot.World, plan, BrickScaleLadder.TurnAllowanceTenths(tier)).Turns,
                        firstTurnLeft = plan.RemainingTenths, planMs = ms, planExpanded = expanded, planComponentProbe = componentProbe,
                    });
                    return true;
                }, ExitCheckFailed);
                yield return Park();
            }
        }

        private bool HiddenByCut(WalkPlan plan) => plan != null && !BrickWalkPicking.IsShown(plan.To, _boot.CutawayLayer);

        /// Round 12 review (Codex, AGY): the cutaway hides floors from view only, so a hex's centre can be on a hidden floor
        /// and the unit vanishes on arrival. The preview says so before any click. At the grandparent scale with the cut at
        /// floor 2, pointing at the exposed road in the tunnel: G[0,0]'s ground surface reaches from it to its centre
        /// [2,1] f3, which the cut hides (pinned in .NET). Pointing only: nothing is clicked, nothing changes.
        private IEnumerator HiddenDestinationProbe()
        {
            var scale = _boot.ActiveScale;
            string name = BrickScales.NameOf(scale);
            _step = $"hidden-destination-{name}";
            var before = Triple();
            yield return CutTo(2, "hidden-destination probe: cut to floor 2");
            if (_finished) yield break;
            string label = $"hidden destination, {name} scale, cut at floor 2: pointing at the road {TunnelCell}";
            yield return PointAtDisplayed(TunnelCell, label);
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            if (!Guard(() =>
            {
                var plan = _boot.HoverPlan;
                var dest = _boot.HoverDestination;
                string help = _boot.HelpText.text ?? "";
                Check($"{label}: the destination is G[0,0]'s ground centre [2,1] f3, on a floor the cut hides, and the plan goes there",
                    _boot.CutawayLayer == 2 && Nullable.Equals(dest, C(2, 1, 3)) && !BrickWalkPicking.IsShown(dest.Value, 2) && plan != null && plan.To == dest.Value,
                    $"cut {CutName(_boot.CutawayLayer)}; destination {Name(dest)}; plan {(plan != null ? plan.ToString() : "none")}");
                Check($"{label}: before any click the preview says the destination is hidden by the cutaway (price and route as ever)",
                    plan != null && help.Contains(_boot.PlanText(plan, true)) &&
                    help.Contains($"Route to {plan.To} {BrickChunkBootstrap.HiddenDestinationNote}"), Excerpt(help, "Route to"));
                Check($"{label}: pointing changed nothing", Triple() == before, $"before {Show(before)}, after {Show(Triple())}");
                _report.hiddenDestinationProbe = $"{name} scale, cut at floor 2, pointing at the road {TunnelCell}: destination {Name(dest)} (hidden); " +
                                                 $"HUD: {(plan != null ? _boot.PlanText(plan, true) : "no plan")}";
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("move-hidden-destination", true, null, _hoverWorld), ExitCheckFailed)) yield break;
            yield return Park();
            yield return CutTo(BrickWalkPicking.NoCut, "hidden-destination probe: show all again");
        }

        /// Round 12 review (Codex B1, AGY): with the pointer on the unit's own cell, whether the unit is selected or not, no
        /// move is planned, no path is drawn (a deselect leaves none behind), and the HUD says what a click there does.
        private bool CheckNoPlanOnUnit(string label, bool selected)
        {
            string help = _boot.HelpText.text ?? "";
            Check($"{label}: the unit is {(selected ? "selected" : "not selected")}; on its own cell no move is planned and no path is drawn; " +
                  $"the HUD says \"{BrickChunkBootstrap.OwnCellText(selected)}\"",
                Nullable.Equals(_boot.HoveredCell, _boot.MarkerCell) && _boot.UnitSelected == selected && _boot.HoverPlan == null &&
                !_boot.HoverDestination.HasValue && !_boot.PathLineRenderer.enabled && !_boot.PathLaterLineRenderer.enabled && _boot.PathCellsDrawn.Count == 0 &&
                _boot.RouteLabelsShown.Count == 0 &&
                help.Contains(BrickChunkBootstrap.OwnCellText(selected)) && !help.Contains("Route to"),
                $"hovered {Name(_boot.HoveredCell)}, unit {_boot.MarkerCell}, selected {_boot.UnitSelected}; plan " +
                $"{(_boot.HoverPlan != null ? _boot.HoverPlan.ToString() : "none")}; {_boot.PathCellsDrawn.Count} path cells drawn; {Excerpt(help, "Click here")}");
            return true;
        }

        /// Round 12 review (Codex B1, AGY note 1): at a coarse scale, with the unit selected and standing off its hexagon's
        /// centre, the pointer on the unit's own cell plans no move, though the lit cube's centre is another cell (the
        /// move the click would have advertised before the fix); a click there deselects and leaves no path drawn, with
        /// the pointer still; a second click selects again.
        private IEnumerator OwnCellProbe()
        {
            var scale = _boot.ActiveScale;
            string name = BrickScales.NameOf(scale);
            var unit = _boot.MarkerCell;
            string label = $"own cell, {name} scale: the pointer on the unit's cell {unit}";
            _step = $"own-cell-{name}";
            yield return PointAtDisplayed(unit, label);
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            if (!Guard(() =>
            {
                WalkCell? centre = null;
                if (_boot.HoveredCube.HasValue && _boot.PointerHit.HasValue)
                {
                    var hit = _boot.PointerHit.Value / _boot.CellSize;
                    var surface = BrickCoarseMove.SurfaceFor(_boot.ActiveLevel, _boot.HoveredCube.Value.cell, unit, hit.x, hit.y, hit.z);
                    if (surface != null) centre = BrickCoarseMove.Destination(surface, _boot.HoveredCube.Value.tier);
                }
                Check($"{label}: the lit cube's centre is another cell ({Name(centre)}), so this is where a move could have been advertised",
                    centre.HasValue && centre.Value != unit, Name(centre));
                CheckNoPlanOnUnit(label, true);
                _report.ownCellProbe = $"{name} scale, unit on {unit} (selected), lit cube {(_boot.HoveredCube.HasValue ? _boot.HoveredCube.Value.ToString() : "none")} " +
                                       $"whose centre is {Name(centre)}: no plan, no path; click: deselected, no path left; click: selected, no path.";
                return true;
            }, ExitCheckFailed)) yield break;
            yield return ClickUnit($"{label}: click 1", false);
            if (_finished) yield break;
            if (_render && !Guard(() => Capture("own-cell-deselected", true, null, _hoverWorld), ExitCheckFailed)) yield break;
            yield return ClickUnit($"{label}: click 2", true);
            if (_finished) yield break;
            yield return Park();
        }

        /// Round 12 review (Codex B2): on a slope the drawn top of one fine hex rises from one cube into the one above it,
        /// inside one hexagon. The lit cube, and the destination inside it, must follow the point under the pointer, not
        /// the way the pointer came: the low point, the high point, the low point again, then the high point afresh.
        /// The candidates and their two centres are pinned in .NET (BrickMovementTests); the first with both points seen
        /// unobstructed by the camera is used.
        private IEnumerator TierProbe()
        {
            var scale = _boot.ActiveScale;
            string name = BrickScales.NameOf(scale);
            _step = $"tier-follows-pointer-{name}";
            var candidates = new[]
            {
                (C(5, -1, 4), new CoarseCell(BrickScale.Parent, 2, -1), C(6, -2, 4), C(6, -1, 5)),
                (C(6, -2, 4), new CoarseCell(BrickScale.Parent, 2, -1), C(6, -2, 4), C(6, -1, 5)),
                (C(-2, 2, 4), new CoarseCell(BrickScale.Parent, -2, 1), C(-2, 2, 4), C(-3, 3, 5)),
                (C(-2, -2, 4), new CoarseCell(BrickScale.Parent, -2, -1), C(-2, -2, 4), C(-3, -1, 5)),
            };
            (Vector2 screen, Vector3 world) low = default, high = default;
            WalkCell target = default, lowDest = default, highDest = default;
            CoarseCell inCell = default;
            bool found = false;
            var tried = new List<string>();
            foreach (var (t, k, ld, hd) in candidates)
            {
                if (scale != BrickScale.Parent) break;
                if (TierPair(t, k, out low, out high, out string why))
                {
                    (target, inCell, lowDest, highDest, found) = (t, k, ld, hd, true);
                    break;
                }
                tried.Add($"{t} in {k}: {why}");
            }
            if (!Guard(() =>
            {
                Check($"tier probe, {name} scale: a fine hex whose drawn top crosses from one cube into the one above inside one hexagon, both points seen " +
                      "unobstructed by the camera", found, found ? $"{target} in {inCell}: low ({low.world.x / _boot.CellSize:0.00}, {low.world.y / _boot.CellSize:0.000}, " +
                      $"{low.world.z / _boot.CellSize:0.00}), high ({high.world.x / _boot.CellSize:0.00}, {high.world.y / _boot.CellSize:0.000}, {high.world.z / _boot.CellSize:0.00})"
                      : string.Join("; ", tried));
                return true;
            }, ExitCheckFailed) || !found) yield break;
            int tierLow = BrickScaleMesh.TierOf(scale, target.Floor);
            var legs = new[] { ("low", low, tierLow, lowDest), ("high", high, tierLow + 1, highDest), ("low again", low, tierLow, lowDest) };
            var before = Triple();
            foreach (var (leg, aim, tier, dest) in legs)
            {
                QueueMouse(aim.screen);
                _hoverWorld = aim.world;
                yield return null;
                yield return null;
                if (_finished) yield break;
                if (!Guard(() => CheckTierLeg($"tier probe, {name} scale, {target} in {inCell}, {leg} point", target, inCell, tier, dest), ExitCheckFailed)) yield break;
            }
            yield return Park();
            QueueMouse(high.screen);
            _hoverWorld = high.world;
            yield return null;
            yield return null;
            if (_finished) yield break;
            if (!Guard(() => CheckTierLeg($"tier probe, {name} scale, {target} in {inCell}, the high point approached afresh", target, inCell, tierLow + 1, highDest), ExitCheckFailed))
                yield break;
            Guard(() =>
            {
                Check("tier probe: hovering moved, spent and refused nothing", Triple() == before, $"before {Show(before)}, after {Show(Triple())}");
                _report.tierProbe = $"{name} scale, {target} in {inCell}: low point tier {tierLow} -> {lowDest}; high point tier {tierLow + 1} -> {highDest}; " +
                                    $"low again -> {lowDest}; high afresh -> {highDest}.";
                return true;
            }, ExitCheckFailed);
            yield return Park();
        }

        /// Two points of `target`'s drawn top inside `inCell`'s hexagon, one in the cube of its own floor and one in the cube
        /// above, each at least 0.05 cubes from the boundary and from the hexagon's edge, each seen by the camera with
        /// nothing in front (the ray against what this scale draws meets that point first).
        private bool TierPair(WalkCell target, CoarseCell inCell, out (Vector2 screen, Vector3 world) low, out (Vector2 screen, Vector3 world) high, out string why)
        {
            var scale = _boot.ActiveScale;
            float p = _boot.CellSize;
            var mesh = _boot.ActiveMesh;
            var origin = BrickChunkLayout.OriginOf(target.Column);
            double size = BrickScaleMesh.CubeSizeOf(scale);
            int tierLow = BrickScaleMesh.TierOf(scale, target.Floor);
            double bestLow = 0.05, bestHigh = 0.05;
            bool gotLow = false, gotHigh = false;
            int samples = 0, inView = 0, seen = 0;
            low = high = default;
            for (int i = 0; i < 20; i++)
                for (int j = 0; j < 20; j++)
                {
                    double x = origin.X + 0.05 + 0.1 * i, z = origin.Z + 0.05 + 0.1 * j;
                    var h = mesh.TopHeightAt(target, x, z);
                    if (!h.HasValue) continue;
                    samples++;
                    var world = new Vector3((float)x, (float)h.Value, (float)z) * p;
                    var sp = _cam.WorldToScreenPoint(world);
                    if (sp.z <= 0f || sp.x < 2f || sp.y < 2f || sp.x > _cam.pixelWidth - 2f || sp.y > _cam.pixelHeight - 2f) continue;
                    inView++;
                    var ray = _cam.ScreenPointToRay(new Vector3(sp.x, sp.y, 0f));
                    var got = mesh.Pick(ray.origin.x / p, ray.origin.y / p, ray.origin.z / p, ray.direction.x, ray.direction.y, ray.direction.z,
                                        out var px, out var py, out var pz, out _);
                    if (!Nullable.Equals(got, target) || Math.Abs(px - x) > 2e-3 || Math.Abs(py - h.Value) > 2e-3 || Math.Abs(pz - z) > 2e-3) continue;
                    seen++;
                    bool inside = true;
                    foreach (var (ex, ez) in new[] { (0.0, 0.0), (0.05, 0.0), (-0.05, 0.0), (0.0, 0.05), (0.0, -0.05) })
                        if (BrickScales.PickCell(scale, px + ex, pz + ez) != inCell) inside = false;
                    if (!inside) continue;
                    int tier = BrickScaleMesh.TierAt(scale, py);
                    double margin = Math.Min(py - tier * size, (tier + 1) * size - py);
                    if (tier == tierLow && margin > bestLow) { bestLow = margin; low = (new Vector2(sp.x, sp.y), world); gotLow = true; }
                    if (tier == tierLow + 1 && margin > bestHigh) { bestHigh = margin; high = (new Vector2(sp.x, sp.y), world); gotHigh = true; }
                }
            why = $"{samples} top points, {inView} in view, {seen} seen unobstructed; low {(gotLow ? "found" : "none")}, high {(gotHigh ? "found" : "none")}";
            return gotLow && gotHigh;
        }

        private bool CheckTierLeg(string label, WalkCell target, CoarseCell inCell, int tier, WalkCell expectDestination)
        {
            var scale = _boot.ActiveScale;
            int cs = BrickScaleMesh.CubeSizeOf(scale);
            string help = _boot.HelpText.text ?? "";
            var want = BrickScaleMesh.CubeEdges(scale, inCell, tier);
            var plan = _boot.HoverPlan;
            Check($"{label}: the pointer is on {target} in {inCell}'s hexagon; the lit cube is the one holding the point now under the pointer (layers " +
                  $"{tier * cs}-{(tier + 1) * cs}), drawn as that cube, and the HUD names it",
                Nullable.Equals(_boot.HoveredCell, target) && Nullable.Equals(_boot.HoveredCoarseCell, inCell) && _boot.HoveredCube.HasValue &&
                _boot.HoveredCube.Value.cell == inCell && _boot.HoveredCube.Value.tier == tier && _boot.PointerHit.HasValue &&
                BrickScaleMesh.TierAt(scale, _boot.PointerHit.Value.y / _boot.CellSize) == tier &&
                _boot.CubeEdgesDrawn.Count == want.Count && _boot.CubeEdgesDrawn.All(e => want.Contains(e)) &&
                help.Contains($"Lit: the cube of {inCell}, layers {tier * cs}-{(tier + 1) * cs}"),
                $"pointer {Name(_boot.HoveredCell)} in {(_boot.HoveredCoarseCell.HasValue ? _boot.HoveredCoarseCell.Value.ToString() : "none")}; lit " +
                $"{(_boot.HoveredCube.HasValue ? _boot.HoveredCube.Value.ToString() : "none")}; hit y {(_boot.PointerHit.HasValue ? (_boot.PointerHit.Value.y / _boot.CellSize).ToString("0.000") : "none")}");
            Check($"{label}: the destination is that cube's centre, {expectDestination}, and the plan goes there from where the unit stands",
                Nullable.Equals(_boot.HoverDestination, expectDestination) && plan != null && plan.From == _boot.MarkerCell && plan.To == expectDestination &&
                help.Contains(_boot.PlanText(plan, HiddenByCut(plan))),
                $"destination {Name(_boot.HoverDestination)}; plan {(plan != null ? plan.ToString() : "none")}");
            return true;
        }

        /// Round 12: one wheel notch (down: out, up: in), checked as a view change: the zoom lands where expected and the
        /// unit, its movement, its turn and its steps are exactly as they were (A2).
        private IEnumerator ZoomStep(float notch, ScaleLevel expected, string label)
        {
            var before = Triple();
            yield return Wheel(notch);
            if (_finished) yield break;
            Guard(() => CheckZoom(label, before, expected), ExitCheckFailed);
            yield return Park();
        }

        /// Round 12: a move at a coarse scale through the real input path. The pointer is aimed from the drawn geometry at a
        /// point of `pointAt`'s top in the hexagon of the cell that owns it (PointAtDisplayed); the preview names the coarse
        /// destination (the walkable fine cell of the surface pointed at, in the lit cube, nearest the hexagon's centre) and
        /// prices the cheapest path to it from where the unit actually stands; the click carries out exactly that plan, paid
        /// in full from this turn's movement, or is refused and changes nothing.
        private IEnumerator CoarseMove(int index, WalkCell pointAt, WalkCell expectDestination, string frame)
        {
            var scale = _boot.ActiveScale;
            string name = BrickScales.NameOf(scale);
            string label = $"order {index}, {name} scale: pointing at {pointAt}";
            _step = $"order-{index}-{name}";
            yield return PointAtDisplayed(pointAt, label);
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            var plan = _boot.HoverPlan;
            string hudBefore = _boot.HelpText.text ?? "";
            if (!Guard(() =>
            {
                Check($"{label}: one cube is lit and the destination is that hex's centre: {expectDestination}, a walkable cell of the surface pointed at",
                    _boot.HoveredCube.HasValue && Nullable.Equals(_boot.HoverDestination, expectDestination) && _boot.Grid.IsCell(expectDestination) &&
                    _boot.HoveredSurface != null && _boot.HoveredSurface.Members.Contains(expectDestination),
                    $"lit {(_boot.HoveredCube.HasValue ? _boot.HoveredCube.Value.ToString() : "none")}; destination {Name(_boot.HoverDestination)}; " +
                    $"surface {(_boot.HoveredSurface != null ? _boot.HoveredSurface.ToString() : "none")}");
                var shadowPlan = _shadow.Plan(expectDestination);
                Check($"{label}: the preview is the cheapest path from where the unit stands ({_boot.MarkerCell}), as the shadow plans it",
                    plan != null && plan.From == _boot.MarkerCell && plan.To == expectDestination && plan.Path.SequenceEqual(shadowPlan.Path) &&
                    plan.CostTenths == shadowPlan.CostTenths && plan.RemainingTenths == _boot.RemainingTenths,
                    plan != null ? $"{plan}: {string.Join(" ", plan.Path)}" : "no plan");
                Check($"{label}: the HUD shows that route, its distance and the movement left",
                    plan != null && hudBefore.Contains(_boot.PlanText(plan, HiddenByCut(plan))) && hudBefore.Contains(_boot.ThisTurnText()), Excerpt(hudBefore, "Route to"));
                Check($"{label}: the lit cube is still the only lit cell (no hex outline, no tinted mesh)",
                    _boot.HoverEdgesDrawn.Count == 0 && _boot.NeighbourEdgesDrawn.Count == 0 && TintedTerrainMeshes() == 0,
                    $"{_boot.HoverEdgesDrawn.Count} orange edges");
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && frame != null && !Guard(() => Capture(frame, true, null, _hoverWorld), ExitCheckFailed)) yield break;
            var a = new AttemptState { Index = index, Target = expectDestination, View = $"{name} scale, zoom pose", Frame = frame, ExpectArrive = plan != null && plan.CanMove };
            yield return ClickAndWatch(a);
            if (_finished || !Guard(() => CheckAttempt(a), ExitCheckFailed)) yield break;
            yield return Park();
        }

        /// Round 12's moves at every scale, as orders (round 14): the same targets through the real input path. Where round 12
        /// refused a destination this turn could not pay for, the order now walks as far as the turn pays and the next end-turn press
        /// finishes it. The destinations (each hex's centre, BrickCoarseMove) are round 12's pins; every walk is the shadow's.
        private IEnumerator MovesProbe()
        {
            _step = "moves";
            yield return Park();
            if (_finished) yield break;
            const string fine = "moves probe, Scale0";
            yield return EndTurnStep(201, fine);                                       // a whole turn: 8.0
            if (_finished) yield break;
            var a = new AttemptState { Index = 202, Target = C(3, 1, 3), ExpectArrive = true, View = fine };
            yield return Attempt(a);                                                   // a fine order of 2 steps
            if (_finished || !Guard(() => CheckAttempt(a), ExitCheckFailed)) yield break;
            yield return Park();
            yield return ZoomStep(-1f, ScaleLevel.Scale1, "moves probe: wheel down, out to the parent scale");
            if (_finished) yield break;
            yield return OwnCellProbe();                                               // no route advertised on the unit's own cell
            if (_finished) yield break;
            yield return TierProbe();                                                  // the lit cube follows the pointer on a slope
            if (_finished) yield break;
            yield return CoarseMove(203, C(4, 2, 3), C(4, 2, 3), "move-parent-partial");
            if (_finished) yield break;
            yield return CoarseMove(204, Deck, Deck, null);
            if (_finished) yield break;
            yield return CoarseMove(205, C(4, 2, 3), C(4, 2, 3), "move-parent-order");   // round 12 refused this; now it walks part and waits
            if (_finished) yield break;
            yield return EndTurnStep(206, "moves probe, parent scale", "move-parent-order");
            if (_finished) yield break;
            yield return ZoomStep(-1f, ScaleLevel.Scale2, "moves probe: wheel down, out to the grandparent scale");
            if (_finished) yield break;
            yield return CoarseMove(207, C(2, 1, 3), C(2, 1, 3), "move-grandparent-partial");
            if (_finished) yield break;
            yield return CoarseMove(208, Deck, Deck, null);
            if (_finished) yield break;
            yield return CoarseMove(209, C(6, 1, 5), C(6, 1, 5), "move-grandparent-order");
            if (_finished) yield break;
            yield return HiddenDestinationProbe();                                     // the preview says when the cut hides the destination
            if (_finished) yield break;
            yield return ZoomStep(1f, ScaleLevel.Scale1, "moves probe: wheel up, in to the parent scale");
            if (_finished) yield break;
            yield return ZoomStep(1f, ScaleLevel.Scale0, "moves probe: wheel up, in to Scale0");
            if (_finished) yield break;
            // The turn's leftover, spent at the fine scale after the zooms: no zoom refilled or took any of it (A2).
            Guard(() =>
            {
                Check("moves probe: back at Scale0 the movement left is what the orders left (the zooms added and took nothing)", ShadowMatches("moves probe, after the zooms"), "");
                return true;
            }, ExitCheckFailed);
            if (_boot.HasOrder)
            {
                yield return EndTurnStep(210, fine, null);
                if (_finished) yield break;
            }
            var back = new AttemptState { Index = 211, Target = C(2, 0, 3), ExpectArrive = false, View = fine };
            yield return Attempt(back);
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            if (back.Plan != null) back.ExpectArrive = back.Plan.CanMove;
            if (!Guard(() => CheckAttempt(back), ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("move-fine-leftover", true, null, back.World), ExitCheckFailed)) yield break;
            while (_boot.HasOrder && !_finished)
            {
                yield return EndTurnStep(212, fine, null);
                if (_finished) yield break;
            }
            yield return Park();
            Guard(() =>
            {
                Check("moves probe: every order arrived exactly once, the unit back on [2,0] f3, and the demo is where the shadow is",
                    _boot.MarkerCell == C(2, 0, 3) && !_boot.HasOrder && _boot.OrdersArrived == _shadow.OrdersArrived && ShadowMatches("moves probe, end"), Show(Triple()));
                _report.movesProbe =
                    "" + EK + " (a whole turn); a fine order [2,0] f3 -> [3,1] f3. Wheel down to the parent scale: P[1,1]'s centre [4,2] f3; P[0,1]'s deck; " +
                    "back to [4,2] (round 12 refused it: too far this turn) now walks as far as the turn pays and waits; " + EK + " finishes it. Wheel down " +
                    "to the grandparent scale: G[0,0]'s ground centre [2,1] f3, its deck, G[1,0]'s centre [6,1] f5, each an order, walked a turn at a " +
                    "time. Wheel up twice to Scale0: the movement left is what the orders left; an order back to [2,0] f3, finished over the next " + EK + " presses. " +
                    "Every click and " + EK + " matched the shadow walker; no zoom moved the unit or changed its movement.";
                return true;
            }, ExitCheckFailed);
        }

        // ------------------------------------------------------------------ round 11 review probes

        /// Points the virtual mouse at a point of the drawn ground (cube units), as a player would: at its screen point.
        private IEnumerator PointAtGround(Vector3 point)
        {
            var world = point * _boot.CellSize;
            var sp = _cam.WorldToScreenPoint(world);
            _hoverWorld = world;
            QueueMouse(new Vector2(sp.x, sp.y));
            yield return null;
            yield return null;
        }

        /// Round 11 review (Codex, blocking): the bridge in all three representations from ONE camera pose, the parent
        /// scale's zoom pose, each drawn complete (its terrain, its lines, its heights and the marker), so what each scale's
        /// simplification changes is seen without the zoom's magnification. The zoom level and the camera stay put.
        private IEnumerator CompareAtOnePose()
        {
            _step = "scale-compare-one-pose";
            yield return Park();
            if (_finished) yield break;
            var pos = _cam.transform.position;
            var rot = _cam.transform.rotation;
            var zoom = _boot.ZoomLevel;
            foreach (var shown in new[] { BrickScale.Fine, BrickScale.Parent, BrickScale.Grandparent })
            {
                string name = BrickScales.NameOf(shown);
                _boot.ShowScaleAtThisPose(shown);
                yield return null;
                yield return null;
                if (_finished) yield break;
                if (!Guard(() =>
                {
                    Check($"one pose (the parent's), drawn as the {name} scale: the camera and the zoom level are unchanged; terrain, lines and heights are the {name} scale's",
                        _cam.transform.position.Equals(pos) && _cam.transform.rotation.Equals(rot) && _boot.ZoomLevel == zoom &&
                        _boot.ActiveScale == shown && _boot.TerrainScale == shown, PoseText());
                    return CheckScaleDrawn($"one pose (the parent's), drawn as the {name} scale");
                }, ExitCheckFailed)) yield break;
                if (_render && !Guard(() => Capture($"compare-{name}-at-parent-pose", false, null, null, ScanScene), ExitCheckFailed)) yield break;
            }
            _boot.ShowScaleAtThisPose(null);
            yield return null;
            yield return null;
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("one pose: back to the zoom's own scale (parent), the camera unchanged",
                    _boot.ActiveScale == BrickScale.Parent && _boot.TerrainScale == BrickScale.Parent && _cam.transform.position.Equals(pos) &&
                    _cam.transform.rotation.Equals(rot), PoseText());
                return CheckScaleDrawn("parent scale, after the three scales at one pose");
            }, ExitCheckFailed)) yield break;
        }

        /// Round 11 review (Codex, blocking): on the hillside [-2,1] f4's top rises towards its floor-5 neighbour past the
        /// roof of its floor's own parent cube (layers 0-4): at (-2.9, 3) the drawn ground is at about 4.28. Pointing there
        /// lights the cube above (layers 4-8), the one that holds the point and whose mesh holds that piece of ground.
        private IEnumerator SlopeCubeProbe()
        {
            _step = "scale-parent-slope-cube";
            var scale = _boot.ActiveScale;
            float p = _boot.CellSize;
            var mesh = _boot.MeshOf(scale, _boot.CutawayLayer);
            var target = C(-2, 1, 4);
            var h = mesh.TopHeightAt(target, -2.9, 3);
            if (!Guard(() =>
            {
                Check("parent scale, hillside: the drawn ground of [-2,1] f4 at (-2.9, 3) rises past its own cube's roof (4)", h.HasValue && h.Value > 4.2,
                    h.HasValue ? $"{h.Value:0.###}" : "none");
                return true;
            }, ExitCheckFailed) || !h.HasValue || h.Value <= 4.2) yield break;
            yield return PointAtGround(new Vector3(-2.9f, (float)h.Value, 3f));
            if (_finished) yield break;
            if (!Guard(() =>
            {
                var hit = _boot.PointerHit;
                var hex = _boot.HoveredCoarseCell;
                int cs = BrickScaleMesh.CubeSizeOf(scale);
                string help = _boot.HelpText.text ?? "";
                bool holds = false;
                string box = "none";
                if (_boot.HoveredCube.HasValue && hit.HasValue)
                {
                    var b = BrickScaleMesh.CubeBox(scale, _boot.HoveredCube.Value.cell, _boot.HoveredCube.Value.tier);
                    holds = hit.Value.y / p >= b.y0 - 1e-3 && hit.Value.y / p <= b.y1 + 1e-3;
                    box = $"{_boot.HoveredCube.Value.cell} tier {_boot.HoveredCube.Value.tier}, layers {b.y0:0}-{b.y1:0}";
                }
                Check("parent scale, hillside: the pointer is on [-2,1] f4's slope above its own cube's roof",
                    Nullable.Equals(_boot.HoveredCell, target) && hit.HasValue && hit.Value.y / p > 4.2f,
                    $"demo: {Name(_boot.HoveredCell)}; hit {(hit.HasValue ? (hit.Value / p).ToString("F3") : "none")}");
                Check("parent scale, hillside: the lit cube is the one above [-2,1] f4's own (tier 1, layers 4-8), which holds the point; the HUD names it",
                    hex.HasValue && Nullable.Equals(_boot.HoveredCube, (hex.Value, 1)) && BrickScaleMesh.TierOf(scale, target.Floor) == 0 && holds &&
                    _boot.CubeHighlightRenderer.enabled && help.Contains($"Lit: the cube of {hex.Value}, layers {cs}-{2 * cs}"),
                    $"lit {box}; {Excerpt(help, "Lit:")}");
                return true;
            }, ExitCheckFailed)) yield break;
            yield return Park();
        }

        private bool CheckScaleDrawn(string label)
        {
            var scale = _boot.ActiveScale;
            var grid = _boot.Grid;
            int cut = _boot.CutawayLayer;
            float p = _boot.CellSize;
            Func<WalkCell, bool> shown = c => BrickWalkPicking.IsShown(c, cut);
            Check($"{label}: the zoom ({_boot.ZoomLevel}) shows the {BrickScales.NameOf(scale)} scale, or the self-test draws it at this pose (round 11 review), and draws its terrain",
                (_boot.ScaleShownAtThisPose.HasValue ? _boot.ScaleShownAtThisPose.Value == scale : scale == BrickChunkBootstrap.ScaleFor(_boot.ZoomLevel)) &&
                _boot.TerrainScale == scale, $"terrain drawn as {_boot.TerrainScale}; drawn at this pose: {(_boot.ScaleShownAtThisPose.HasValue ? _boot.ScaleShownAtThisPose.Value.ToString() : "no")}");
            int cubesWrong = 0, cubesOn = 0;
            foreach (var cube in _boot.Terrain.SortedCubes())
            {
                _boot.TryGetCubeRenderer(cube, out var r);
                bool should = scale == BrickScale.Fine && cube.Y < cut;
                if (r.enabled) cubesOn++;
                if (r.enabled != should) cubesWrong++;
            }
            var fresh = scale == BrickScale.Fine ? null : BrickScaleMesh.Build(grid, scale, cut);
            int meshesWrong = 0, meshesOn = 0, trianglesOff = 0, coloursOff = 0;
            float worst = 0f;
            if (fresh == null) meshesWrong = _boot.TerrainMeshRenderers.Count;
            else
            {
                meshesWrong += _boot.TerrainMeshRenderers.Keys.Count(k => !fresh.ByCube.ContainsKey(k));
                foreach (var pair in fresh.ByCube)
                {
                    if (!_boot.TerrainMeshRenderers.TryGetValue(pair.Key, out var r) || !r.enabled) { meshesWrong++; continue; }
                    meshesOn++;
                    var um = r.GetComponent<MeshFilter>().sharedMesh;
                    var v = um.vertices;
                    var kinds = pair.Value.Select(i => fresh.Triangles[i].Kind).Distinct().OrderBy(k => (int)k).ToList();
                    if (um.subMeshCount != kinds.Count) { trianglesOff++; continue; }
                    for (int k = 0; k < kinds.Count; k++)
                    {
                        if (!SameColour(BrickChunkBootstrap.SubmeshColor(r, k), BrickChunkBootstrap.TerrainTint(kinds[k]))) coloursOff++;
                        var want = pair.Value.Where(i => fresh.Triangles[i].Kind == kinds[k]).Select(i => fresh.Triangles[i]).ToList();
                        var idx = um.GetTriangles(k);
                        if (idx.Length != 3 * want.Count) { trianglesOff++; continue; }
                        for (int t = 0; t < want.Count; t++)
                        {
                            var w = want[t];
                            var corners = new[] { new Vector3((float)w.AX, (float)w.AY, (float)w.AZ), new Vector3((float)w.BX, (float)w.BY, (float)w.BZ), new Vector3((float)w.CX, (float)w.CY, (float)w.CZ) };
                            for (int c = 0; c < 3; c++)
                            {
                                float err = (r.transform.TransformPoint(v[idx[3 * t + c]]) - corners[c] * p).magnitude;
                                worst = Mathf.Max(worst, err);
                                if (err > 1e-4f) { trianglesOff++; break; }
                            }
                        }
                    }
                }
            }
            string drawnAs = scale == BrickScale.Fine ? "in cubes (those below the cut)" : "only as its terrain meshes, one per cube, for this cut";
            Check($"{label}: the terrain is drawn {drawnAs}, never two ways at once", cubesWrong == 0 && meshesWrong == 0,
                $"{cubesOn} cubes and {meshesOn} meshes drawn; {cubesWrong + meshesWrong} wrong");
            if (fresh != null)
                Check($"{label}: every cube's mesh holds exactly the triangles BrickScaleMesh derives for it from the fine cubes, each kind in its colour",
                    trianglesOff == 0 && coloursOff == 0, $"{fresh.Triangles.Count} triangles in {fresh.ByCube.Count} meshes; {trianglesOff} off, {coloursOff} colours off; worst error {worst:0.0000000}");
            int heightsOff = grid.Cells.Count(c => Math.Abs(_boot.DisplayHeightOf(c) - (fresh != null && shown(c) ? fresh.CentreHeightOf(c) : c.Floor)) > 1e-9);
            Check($"{label}: every walkable cell is drawn at the height of its drawn top at its column's centre (its floor at Scale0)", heightsOff == 0,
                $"{heightsOff} off; deck at {_boot.DisplayHeightOf(Deck)}, tunnel floor at {_boot.DisplayHeightOf(TunnelCell)}");
            bool fineLines = scale == BrickScale.Fine
                ? _boot.GridEdgesDrawn.Select(e => (e.Edge, e.Cell, e.Style)).SequenceEqual(grid.OutlineEdges(shown).Select(e => (e.Edge, e.Cell, e.Style))) &&
                  _boot.BelowSegmentsDrawn.Count == 0
                : _boot.GridEdgesDrawn.Count == 0 && !_boot.GridLevelRenderer.enabled && !_boot.GridStepRenderer.enabled && !_boot.GridLedgeRenderer.enabled;
            Check($"{label}: the styled fine outlines are drawn at Scale0 only", fineLines, $"{_boot.GridEdgesDrawn.Count} styled edges");
            if (fresh != null)
            {
                var cells = fresh.Drape(_boot.LevelOf(scale));
                bool same = SameSegments(cells, _boot.CellSegmentsDrawn);
                Check($"{label}: the black lines are this scale's hexagons (pitch {BrickScales.PitchOf(scale)}), laid on the drawn " +
                      "floors (each piece in one top triangle, following the slope): exactly BrickScaleMesh.Drape", same && cells.Count > 0,
                    $"{cells.Count} black pieces");
                Check($"{label}: round 12 (owner: \"remove the old hex layer ... the bluish imprint\"): the scale below's teal hexagons are not drawn",
                    _boot.BelowSegmentsDrawn.Count == 0 && !_boot.BelowLinesRenderer.enabled,
                    $"{_boot.BelowSegmentsDrawn.Count} teal pieces; renderer {(_boot.BelowLinesRenderer.enabled ? "on" : "off")}");
                string detail = CheckRibbonQuads(_boot.CellLinesRenderer, cells, BrickChunkBootstrap.CellLift, BrickChunkBootstrap.CellLineWidth(scale), out bool quadsOk);
                Check($"{label}: every line quad lies on its piece, in the surface's plane, lifted along its normal", quadsOk, $"black: {detail}");
                Check($"{label}: no line piece is over a hex off the board or on a floor the cut hides",
                    cells.All(pc => grid.IsColumn(pc.Cell.Column) && shown(pc.Cell)), "");
            }
            else
                Check($"{label}: at Scale0 no coarse line is drawn", !_boot.CellLinesRenderer.enabled && !_boot.BelowLinesRenderer.enabled, "");
            var mp = _boot.MarkerRenderer.transform.position;
            var expect = BrickChunkBootstrap.CellCentreAt(_boot.MarkerCell, _boot.DisplayHeightOf(_boot.MarkerCell), BrickChunkBootstrap.MarkerLift + BrickChunkBootstrap.MarkerHeight * 0.5f);
            Check($"{label}: the marker stands on its cell at the cell's display height", (mp - expect).magnitude < 1e-4f, $"marker at {mp}, expected {expect}");
            string status = _boot.StatusText.text ?? "";
            var level = _boot.ActiveLevel;
            int whole = level.Cells.Count(level.IsComplete);
            string scaleLine = scale == BrickScale.Fine ? $"Hexes: FINE (chunk columns), pitch 2:\n  {_boot.BoardGrid.Cells.Count} cells on the board, {grid.Cells.Count} with the ring."
                : scale == BrickScale.Parent ? $"Hexes: PARENTS (2x2x2 chunks), pitch 4:\n  {level.Cells.Count} here ({whole} whole), {level.Surfaces.Count} surfaces."
                : $"Hexes: GRANDPARENTS (2x2x2 parents), pitch 8:\n  {level.Cells.Count} here ({whole} whole), {level.Surfaces.Count} surfaces.";
            string zoomLine = scale == BrickScale.Fine ? $"Terrain: {_boot.Terrain.SortedCubes().Count(c => c.Y < cut)} board cubes + the ring's cubes (one mesh),"
                : $"Terrain: {fresh.ByCube.Count} meshes (one per cube), {fresh.Triangles.Count} triangles,\n  board and ring alike;";
            Check($"{label}: the HUD says the scale, its pitch, its cells and surfaces, and what is drawn",
                status.Contains(scaleLine) && status.Contains(zoomLine), Excerpt(status, "Hexes:"));
            return true;
        }

        private static bool SameSegments(List<SurfaceSegment> a, IReadOnlyList<SurfaceSegment> b) =>
            a.Count == b.Count && a.Zip(b, (x, y) => x.Cell == y.Cell && x.AX == y.AX && x.AY == y.AY && x.AZ == y.AZ &&
                                                     x.BX == y.BX && x.BY == y.BY && x.BZ == y.BZ).All(v => v);

        /// A line mesh against the pieces it should draw: one capped quad per piece, its centre line the piece lifted along
        /// the surface's normal, its corners in the surface's plane.
        private static string CheckRibbonQuads(MeshRenderer renderer, List<SurfaceSegment> pieces, float lift, float width, out bool ok)
        {
            var v = renderer.GetComponent<MeshFilter>().sharedMesh.vertices;
            if (v.Length != 4 * pieces.Count)
            {
                ok = false;
                return $"{v.Length} vertices for {pieces.Count} pieces";
            }
            var t = renderer.transform;
            int bad = 0;
            float worst = 0f;
            for (int q = 0; q < pieces.Count; q++)
            {
                var (a, b, n) = BrickChunkBootstrap.RibbonOf(pieces[q], lift);
                var cap = (b - a).normalized * (width * 0.5f);
                Vector3 p0 = t.TransformPoint(v[4 * q]), p1 = t.TransformPoint(v[4 * q + 1]);
                Vector3 p2 = t.TransformPoint(v[4 * q + 2]), p3 = t.TransformPoint(v[4 * q + 3]);
                float err = Mathf.Max(((p0 + p3) * 0.5f - (a - cap)).magnitude, ((p1 + p2) * 0.5f - (b + cap)).magnitude);
                foreach (var pt in new[] { p0, p1, p2, p3 }) err = Mathf.Max(err, Mathf.Abs(Vector3.Dot(pt - a, n)));
                worst = Mathf.Max(worst, err);
                if (err > 1e-4f) bad++;
            }
            ok = bad == 0;
            return $"{pieces.Count} pieces, {bad} off, worst error {worst:0.0000000}";
        }

        /// Pointing at a scale: the ray against what the scale draws (the fine cubes at Scale0, its terrain meshes at a coarse
        /// scale) gives the fine cell; the scale's cell is the one whose hexagon, at that scale's own pitch, holds the point
        /// the ray met; the surface is that cell's surface holding the fine cell. At a coarse scale one cube is lit (round
        /// 11): that cell's cube in the tier holding the point; nothing else is lit and the HUD names that cube.
        private bool CheckScaleHover(WalkCell target, string label)
        {
            var scale = _boot.ActiveScale;
            var level = _boot.ActiveLevel;
            var grid = _boot.Grid;
            float p = _boot.CellSize;
            var screen = _mouse.position.ReadValue();
            var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            var rule = RulePick(ray, out var hit, out _);
            var cell = scale == BrickScale.Fine ? new CoarseCell(BrickScale.Fine, target.Column.Column, target.Column.Row)
                                                : BrickScales.PickCell(scale, hit.x, hit.z);
            level.TryGetSurface(target, out var owned);
            var surface = owned != null && owned.Cell == cell ? owned : null;
            Check($"{label}: the pointer resolves to {target} ({(scale == BrickScale.Fine ? "the ray against the fine cubes" : "the ray against what this scale draws")}) " +
                  $"and to {BrickScales.NameOf(scale)} cell {cell} (the hexagon at pitch {BrickScales.PitchOf(scale)} holding the hit point)",
                Nullable.Equals(_boot.HoveredCell, target) && Nullable.Equals(rule, target) && Nullable.Equals(_boot.HoveredCoarseCell, cell),
                $"demo: {Name(_boot.HoveredCell)} in {(_boot.HoveredCoarseCell.HasValue ? _boot.HoveredCoarseCell.Value.ToString() : "none")}; rule: {Name(rule)}; " +
                $"hit ({hit.x:0.000}, {hit.y:0.000}, {hit.z:0.000})");
            Check($"{label}: the surface under the pointer is {(surface != null ? surface.ToString() : "none")}, the one of {cell} that holds {target}",
                surface != null && _boot.HoveredSurface == surface, _boot.HoveredSurface != null ? _boot.HoveredSurface.ToString() : "none");
            if (surface == null) return true;
            string help = _boot.HelpText.text ?? "";
            if (scale == BrickScale.Fine)
            {
                Check($"{label}: the HUD names the hovered cell", help.Contains($"Pointer: {BrickChunkBootstrap.CellName(target, grid)}."), Excerpt(help, "Pointer:"));
                return true;
            }
            bool planned = _boot.UnitSelected && target != _boot.MarkerCell;
            Check($"{label}: no neighbour is lit at a coarse scale; a move is previewed only while the unit is selected and the pointer is off its own cell, " +
                  "and then to this hex's centre",
                _boot.LitNeighbours.Count == 0 && (planned ? _boot.HoverPlan != null && _boot.HoverPlan.To == _boot.HoverDestination : _boot.HoverPlan == null),
                $"selected {_boot.UnitSelected}; unit on {_boot.MarkerCell}; plan {(_boot.HoverPlan != null ? _boot.HoverPlan.ToString() : "none")}");
            int cut = _boot.CutawayLayer;
            // Round 11 (owner: "it should look like a single large cube at that scale"): exactly one cube is lit, the cube of
            // the hexagon's cell in the tier holding the point the pointer is on (round 11 review: on a slope that rises past
            // its floor's cube, the cube above); no hex outline, no red refusal outline and no lit block or mesh.
            int tier = BrickScaleMesh.TierAt(scale, hit.y);
            var want = BrickScaleMesh.CubeEdges(scale, cell, tier);
            var drawnEdges = _boot.CubeEdgesDrawn;
            bool sameEdges = want.Count == 12 && drawnEdges.Count == 12 && want.Zip(drawnEdges, (a, b) => a.Equals(b)).All(x => x);
            int tinted = TintedTerrainMeshes();
            int cs = BrickScaleMesh.CubeSizeOf(scale);
            Check($"{label}: exactly one cube is lit: the {cs} x {cs} x {cs} cube of {cell} in tier {tier} (twelve edges), and nothing else: no hex outline, no red refusal outline, no lit block",
                sameEdges && _boot.CubeHighlightRenderer.enabled && Nullable.Equals(_boot.HoveredCube, (cell, tier)) && _boot.HoverEdgesDrawn.Count == 0 &&
                _boot.NeighbourEdgesDrawn.Count == 0 && !_boot.HoverHexRenderer.enabled && !_boot.NeighbourHexRenderer.enabled && tinted == 0 &&
                !_boot.RefusedHexRenderer.enabled && _boot.RefusedEdgesDrawn.Count == 0,
                $"{drawnEdges.Count} cube edges; {_boot.HoverEdgesDrawn.Count} orange and {_boot.NeighbourEdgesDrawn.Count} blue hex edges; {tinted} tinted meshes; " +
                $"red refusal outline {(_boot.RefusedHexRenderer.enabled ? "on" : "off")}");
            var (x0, y0, z0, x1, y1, z1) = BrickScaleMesh.CubeBox(scale, cell, tier);
            Check($"{label}: the lit cube holds the point the pointer is on (height {hit.y:0.###}, the cube's layers {y0:0.#}-{y1:0.#})",
                hit.y >= y0 - 1e-3 && hit.y <= y1 + 1e-3, $"hit ({hit.x:0.###}, {hit.y:0.###}, {hit.z:0.###}); {target}'s own cube is tier {BrickScaleMesh.TierOf(scale, target.Floor)}");
            float hw = BrickChunkBootstrap.HighlightWidth(scale) * 0.5f;
            var bounds = _boot.CubeHighlightRenderer.bounds;
            var lo = new Vector3((float)x0 - hw, (float)y0 - hw, (float)z0 - hw) * p;
            var hi = new Vector3((float)x1 + hw, (float)y1 + hw, (float)z1 + hw) * p;
            int quads = _boot.CubeHighlightRenderer.GetComponent<MeshFilter>().sharedMesh.vertexCount / 4;
            Check($"{label}: the lit cube is drawn as its twelve edges, each a square prism (72 faces), bounding exactly that cube grown by half the line width",
                (bounds.min - lo).magnitude < 1e-3f && (bounds.max - hi).magnitude < 1e-3f && quads == 72,
                $"bounds {bounds.min} - {bounds.max}, cube {lo} - {hi}; {quads} faces");
            var all = level.SurfacesOf(cell);
            int size = BrickScales.ColumnsPerCell(scale);
            string extent = BrickChunkBootstrap.ExtentText(level.MembersOnBoard(cell).Count, size);
            string line = $"Pointer: {BrickScales.NameOf(scale)} {cell} ({extent}), surface {surface.Index} of {all.Count}: {surface.FloorText}, " +
                          $"{(surface.Members.Count == 1 ? "1 hex" : surface.Members.Count + " hexes")} ({surface.MixText}).";
            string lit = $"Lit: the cube of {cell}, layers {tier * cs}-{(tier + 1) * cs} ({cs} x {cs} x {cs} cubes).";
            Check($"{label}: the HUD names the scale, the cell, which of its {all.Count} surfaces, the fine hex under the pointer and the lit cube",
                help.Contains(line) && help.Contains($"Fine hex under the pointer: {BrickChunkBootstrap.CellName(target, grid)}.") && help.Contains(lit), Excerpt(help, "Pointer:"));
            if (target.Column == Deck.Column)
            {
                level.TryGetSurface(Deck, out var deck);
                level.TryGetSurface(TunnelCell, out var tunnel);
                Check($"{label}: the bridge deck and the tunnel floor under it are two different surfaces of {cell}, drawn at two different heights",
                    deck != tunnel && deck.Cell == tunnel.Cell && _boot.DisplayHeightOf(Deck) != _boot.DisplayHeightOf(TunnelCell),
                    $"deck: {deck} at {_boot.DisplayHeightOf(Deck)}; tunnel floor: {tunnel} at {_boot.DisplayHeightOf(TunnelCell)}");
            }
            return true;
        }

        /// A click at a coarse scale, through the virtual mouse at the hovered point: my provisional choice is that it
        /// only points; the walker is not asked.
        private IEnumerator CoarseClick(WalkCell target, string label)
        {
            var before = Triple();
            int refusals = _boot.Refusals, clicks = _boot.CoarseClicks;
            var screen = _mouse.position.ReadValue();
            string surface = _boot.HoveredSurface != null ? _boot.HoveredSurface.ToString() : "none";
            QueueMouse(screen, leftDown: true);
            yield return null;
            yield return null;
            QueueMouse(screen);
            yield return null;
            yield return null;
            if (_finished) yield break;
            Guard(() =>
            {
                var after = Triple();
                string help = _boot.HelpText.text ?? "";
                string line = "No order: the unit is not selected (click it to select it).";
                bool unchanged = before == after;
                _report.coarseClicks.Add(new ClickRecord
                {
                    scale = BrickScales.NameOf(_boot.ActiveScale), target = target.ToString(), surface = surface,
                    before = Show(before), after = Show(after), unchanged = unchanged, hud = Excerpt(help, "No order"),
                });
                Check($"{label}: with the unit not selected, the click did not move, spend, step or refuse anything",
                    unchanged && !_boot.UnitSelected && _boot.Refusals == refusals && !_boot.RefusalFlashActive && _boot.LastPlan == null && _boot.CoarseClicks == clicks + 1,
                    $"before {Show(before)}, after {Show(after)}; refusals {_boot.Refusals}");
                Check($"{label}: the HUD says the click only points, as the unit is not selected", help.Contains(line), Excerpt(help, "No order"));
                return true;
            }, ExitCheckFailed);
        }

        /// The same viewpoint, counted both ways: what the scale's terrain meshes draw, and what the fine cubes draw there,
        /// the camera unmoved in between. Also: how many meshes the scale has at this cut (generated) and how many (scale,
        /// cut) mesh sets the run has derived so far.
        private bool MeasureAtEqualViewpoint(BrickScale scale)
        {
            var pos = _cam.transform.position;
            var rot = _cam.transform.rotation;
            string name = BrickScales.NameOf(scale);
            var coarse = TerrainDrawn(out string coarseNote);
            _boot.SetTerrainScale(BrickScale.Fine);
            var fine = TerrainDrawn(out string fineNote);
            if (_render) Capture($"scale-{name}-in-cubes", false, null, null, ScanScene);
            _boot.SetTerrainScale(scale);
            bool samePose = pos.Equals(_cam.transform.position) && rot.Equals(_cam.transform.rotation);
            var e = rot.eulerAngles;
            var level = _boot.LevelOf(scale);
            var record = new MetricRecord
            {
                scale = name, zoomLevel = _boot.ZoomLevel.ToString(),
                viewpoint = $"camera at ({F(pos.x)}, {F(pos.y)}, {F(pos.z)}), rotation ({F(e.x)}, {F(e.y)}, {F(e.z)}) degrees",
                fineRenderers = fine.renderers, fineTriangles = fine.triangles, coarseRenderers = coarse.renderers, coarseTriangles = coarse.triangles,
                coarseMeshes = _boot.MeshOf(scale, _boot.CutawayLayer).ByCube.Count, coarseMeshesInView = coarse.renderers,
                coarseTrianglesTotal = _boot.MeshOf(scale, _boot.CutawayLayer).Triangles.Count, meshSetsBuilt = _boot.TerrainMeshesBuilt,
                fineCells = _boot.Grid.Cells.Count, coarseCells = level.Cells.Count,
                coarseSurfaces = level.Surfaces.Count, coarseLinePieces = _boot.CellSegmentsDrawn.Count, fineNote = fineNote, coarseNote = coarseNote,
            };
            _report.metrics.Add(record);
            Check($"{name} scale, equal viewpoint: the camera did not move between the two counts", samePose, record.viewpoint);
            Check($"{name} scale, equal viewpoint: its terrain meshes (one per cube) draw with {coarse.renderers} renderers where the cubes need {fine.renderers}",
                coarse.renderers > 0 && coarse.renderers < fine.renderers, $"{coarseNote}; {fineNote}");
            Check($"{name} scale, equal viewpoint: {coarse.triangles} terrain triangles where the cubes submit {fine.triangles}",
                coarse.triangles > 0 && coarse.triangles < fine.triangles, $"{coarseNote}; {fineNote}");
            CheckScaleDrawn($"{name} scale, after the equal-viewpoint count");
            return true;
        }

        /// Terrain submitted for drawing from where the camera stands: enabled cubes and terrain meshes whose bounds touch
        /// the view frustum, and their triangles. A count, not a timing.
        private (int renderers, int triangles) TerrainDrawn(out string note)
        {
            var planes = GeometryUtility.CalculateFrustumPlanes(_cam);
            int fineN = 0, meshN = 0, triangles = 0;
            foreach (var cube in _boot.Terrain.SortedCubes())
                if (_boot.TryGetCubeRenderer(cube, out var r) && r.enabled && GeometryUtility.TestPlanesAABB(planes, r.bounds))
                {
                    fineN++;
                    triangles += Triangles(r);
                }
            foreach (var r in _boot.TerrainMeshRenderers.Values)
                if (r.enabled && GeometryUtility.TestPlanesAABB(planes, r.bounds))
                {
                    meshN++;
                    triangles += Triangles(r);
                }
            note = $"{fineN} cubes and {meshN} terrain meshes enabled and in view, {triangles} triangles";
            return (fineN + meshN, triangles);
        }

        private static int Triangles(Renderer r)
        {
            var filter = r.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return 0;
            long n = 0;
            for (int k = 0; k < filter.sharedMesh.subMeshCount; k++) n += filter.sharedMesh.GetIndexCount(k) / 3;
            return (int)n;
        }

        /// The fine cubes as drawn: on or off, colour, place and size, cube by cube.
        private string TerrainSnapshot()
        {
            var sb = new StringBuilder();
            foreach (var cube in _boot.Terrain.SortedCubes())
            {
                _boot.TryGetCubeRenderer(cube, out var r);
                var c = PaperMaterials.GetColor(r);
                var t = r.transform;
                sb.Append(cube).Append(r.enabled ? " on " : " off ")
                  .Append(c.r.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(c.g.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(c.b.ToString("R", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(t.position.ToString("F6")).Append(t.lossyScale.ToString("F6")).Append(';');
            }
            return sb.ToString();
        }

        /// The rules as data: every cell, and the link (kind, cost, reason) for every ordered pair.
        private string RulesSnapshot()
        {
            var g = _boot.Grid;
            var sb = new StringBuilder(string.Join(" ", g.Cells)).Append(" | ");
            foreach (var a in g.Cells)
                foreach (var b in g.Cells)
                {
                    var l = g.Classify(a, b);
                    sb.Append(l.Kind).Append(' ').Append(l.CostTenths).Append(' ').Append(l.Reason).Append(';');
                }
            return sb.ToString();
        }

        /// The fine outlines as drawn, and the marker.
        private string GridSnapshot()
        {
            var sb = new StringBuilder();
            foreach (var e in _boot.GridEdgesDrawn) sb.Append(e.Cell).Append(' ').Append(e.Edge).Append(' ').Append(e.Style).Append(';');
            sb.Append(" | marker ").Append(_boot.MarkerRenderer.transform.position.ToString("F6")).Append(' ').Append(_boot.MarkerRenderer.enabled);
            return sb.ToString();
        }

        private bool CheckRules(string label, string rulesBefore)
        {
            Check($"{label}: every (column, floor) cell and every link (kind, cost, reason) is exactly as at the fine scale",
                RulesSnapshot() == rulesBefore, $"{_boot.Grid.Cells.Count} cells");
            return true;
        }

        private bool CheckExactReturn(string fineBefore, string rulesBefore, string gridBefore, Vector3 nearPos, Quaternion nearRot,
                                      WalkerState markerBefore)
        {
            string fineAfter = TerrainSnapshot();
            var diffs = fineBefore.Split(';').Zip(fineAfter.Split(';'), (a, b) => (a, b)).Where(d => d.a != d.b).Take(4).Select(d => $"before {d.a} / after {d.b}").ToList();
            Check("back in through every scale: the fine cubes are drawn exactly as before: every cube on or off, colour, place and size",
                fineAfter == fineBefore, $"{_boot.CubeCount} cubes compared" + (diffs.Count > 0 ? "; first differences: " + string.Join(" | ", diffs) : ""));
            CheckRules("back in through every scale", rulesBefore);
            Check("back in through every scale: the fine outlines and the marker are drawn exactly as before", GridSnapshot() == gridBefore,
                $"{_boot.GridEdgesDrawn.Count} edges");
            Check("back in through every scale: the camera is exactly where it was, bit for bit",
                nearPos.Equals(_cam.transform.position) && nearRot.Equals(_cam.transform.rotation), PoseText());
            Check("back in through every scale: the same marker cell, spent and steps", Triple() == markerBefore, Show(Triple()));
            Check("back in through every scale: no terrain mesh of a coarse scale is left, no cube is lit, and every cell is drawn at its own floor",
                _boot.TerrainMeshRenderers.Count == 0 && !_boot.CubeHighlightRenderer.enabled && _boot.Grid.Cells.All(c => _boot.DisplayHeightOf(c) == c.Floor), "");
            return true;
        }

        // ------------------------------------------------------------------ turning the view (round 9)

        private IEnumerator TurnLeg()
        {
            _step = "turn-start";
            QueueMouse(OffBoardPoint());
            yield return null;
            yield return null;
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("before turning: the camera is exactly at the zoom pose (at Scale0, the round-8 fixed view)",
                    _boot.OrbitIsReset && _cam.transform.position.Equals(_boot.ZoomPosePosition) && _cam.transform.rotation.Equals(_boot.ZoomPoseRotation),
                    PoseText());
                return true;
            }, ExitCheckFailed)) yield break;
            var lastPlan = _boot.LastPlan;
            int refusals = _boot.Refusals;

            _step = "turn-drag";
            // Round 9's middle-drag turn (owner, round 15 Amendment 1: "with the middle mouse to turn/tilt as we have it now"); round
            // 15 turns it round the focus (the middle of the view), and a left press during a turning drag never clicks.
            var before = Triple();
            var p = new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f);
            QueueMouseState(p, middle: true);
            yield return null;
            yield return null;
            for (int k = 0; k < 4; k++)
            {
                p += new Vector2(60f, 0f);
                QueueMouseState(p, middle: true);
                yield return null;
                yield return null;
            }
            p += new Vector2(0f, -40f);
            QueueMouseState(p, middle: true);
            yield return null;
            yield return null;
            QueueMouseState(p);
            yield return null;
            yield return null;
            QueueMouse(OffBoardPoint());
            yield return null;
            yield return null;
            if (_finished) yield break;
            if (!Guard(() => CheckTurn("middle-drag 240 px right, then 40 px down", before, 60, 10, lastPlan, refusals), ExitCheckFailed)) yield break;

            _step = "turn-keys";
            foreach (var (key, dYaw, dTilt) in new[] { (Key.Q, -15.0, 0.0), (Key.E, 15.0, 0.0), (Key.PageUp, 0.0, 10.0), (Key.PageDown, 0.0, -10.0) })
            {
                yield return TurnKey(key, dYaw, dTilt, lastPlan, refusals);
                if (_finished) yield break;
            }
            for (int k = 0; k < 5; k++)
            {
                yield return TurnKey(Key.E, 15.0, 0.0, lastPlan, refusals);
                if (_finished) yield break;
            }
            yield return TurnKey(Key.PageDown, 0.0, -10.0, lastPlan, refusals);
            if (_finished) yield break;
            if (_render)
            {
                _step = "render-rotated";
                if (!Guard(() => Capture("rotated", true, null), ExitCheckFailed)) yield break;
                if (!Guard(() => Capture("rotated", false, null, null, ScanScene), ExitCheckFailed)) yield break;
            }

            // Round 10: one turned view at a coarse scale, round the same landmark: the parent scale from the far side.
            _step = "turned-parent";
            var beforeOut = Triple();
            yield return Wheel(-1f);
            if (_finished) yield break;
            if (!Guard(() => CheckZoom("turned 135 degrees, wheel out to the parent scale", beforeOut, ScaleLevel.Scale1), ExitCheckFailed)) yield break;
            if (_render)
            {
                if (!Guard(() => Capture("scale-parent-turned", true, null), ExitCheckFailed)) yield break;
                if (!Guard(() => Capture("scale-parent-turned", false, null, null, ScanScene), ExitCheckFailed)) yield break;
            }
            var beforeIn = Triple();
            yield return Wheel(1f);
            if (_finished) yield break;
            if (!Guard(() => CheckZoom("turned 135 degrees, wheel back in", beforeIn, ScaleLevel.Scale0), ExitCheckFailed)) yield break;

            _step = "turn-clamps";
            for (int k = 0; k < 6; k++)
            {
                yield return TurnKey(Key.PageUp, 0.0, 10.0, lastPlan, refusals);
                if (_finished) yield break;
            }
            if (!Guard(() =>
            {
                Check("tilted up as far as it goes: the tilt stops at the top clamp (elevation 88 degrees)",
                    Math.Abs(CameraElevationDeg() - BrickOrbit.MaxElevationDeg) < 1e-2, $"elevation {F((float)CameraElevationDeg())}");
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("rotated-top", false, null, null, ScanScene), ExitCheckFailed)) yield break;

            // Round 9 review (Codex NB1, Gemini NB3): zooming while turned and tilted to the top. The turn and the tilt
            // asked for are kept; each zoom pose clamps the tilt for itself (Scale2 already looks down 80 degrees, so
            // it stops at 89); back at Scale0 the camera is exactly where it was.
            _step = "turn-zoom";
            var turnedPos = _cam.transform.position;
            var turnedRot = _cam.transform.rotation;
            double turnedYaw = _boot.OrbitYawDeg, askedTilt = _boot.OrbitAskedTiltDeg;
            foreach (var (notch, level) in new[] { (-1f, ScaleLevel.Scale1), (-1f, ScaleLevel.Scale2), (1f, ScaleLevel.Scale1), (1f, ScaleLevel.Scale0) })
            {
                var beforeZoom = Triple();
                yield return Wheel(notch);
                if (_finished) yield break;
                string label = $"turned, wheel {(notch < 0 ? "down, out" : "up, in")} to {level}";
                if (!Guard(() =>
                {
                    CheckZoom(label, beforeZoom, level);
                    CheckTurnedZoom(label, turnedYaw, askedTilt, lastPlan, refusals);
                    return true;
                }, ExitCheckFailed)) yield break;
                if (_render && level == ScaleLevel.Scale2)
                {
                    if (!Guard(() => Capture("turned-far", true, null), ExitCheckFailed)) yield break;
                    if (!Guard(() => Capture("turned-far", false, null, null, ScanScene), ExitCheckFailed)) yield break;
                }
            }
            if (!Guard(() =>
            {
                Check("turned: wheeled out to Scale2 and back in, the camera is exactly where it was before the wheel, bit for bit",
                    turnedPos.Equals(_cam.transform.position) && turnedRot.Equals(_cam.transform.rotation), PoseText());
                return true;
            }, ExitCheckFailed)) yield break;
            for (int k = 0; k < 12; k++)
            {
                yield return TurnKey(Key.PageDown, 0.0, -10.0, lastPlan, refusals);
                if (_finished) yield break;
            }
            if (!Guard(() =>
            {
                float deckTop = Deck.Floor * _boot.CellSize;
                var cp = _cam.transform.position;
                int under = TopUnder(cp.x / _boot.CellSize, cp.z / _boot.CellSize);
                Check("tilted down as far as it goes: the tilt stops at the bottom clamp (elevation 30 degrees), and the camera is still above the bridge deck and above the terrain straight under it",
                    Math.Abs(CameraElevationDeg() - BrickOrbit.MinElevationDeg) < 1e-2 && cp.y > deckTop && cp.y > under * _boot.CellSize,
                    $"elevation {F((float)CameraElevationDeg())}, camera y {F(cp.y)}, deck top y {F(deckTop)}, terrain top under it y {under}");
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("rotated-low", false, null, null, ScanScene), ExitCheckFailed)) yield break;
            yield return TurnReset(lastPlan, refusals);
            if (_finished) yield break;

            _step = "turned-view-steps";
            yield return TurnKey(Key.E, 15.0, 0.0, lastPlan, refusals);
            if (_finished) yield break;
            yield return TurnKey(Key.E, 15.0, 0.0, lastPlan, refusals);
            if (_finished) yield break;
            yield return TurnKey(Key.PageUp, 0.0, 10.0, lastPlan, refusals);
            if (_finished) yield break;
            const string turned = "turned 30 degrees, tilted 10 degrees";
            // Round 14: an order in a turned view behaves as in the session: committed by one click, walked, mirrored by the shadow.
            var walk = new AttemptState { Index = 104, Target = C(2, 0, 3), ExpectArrive = false, View = turned };
            yield return Attempt(walk);
            if (_finished) yield break;
            if (walk.Plan != null) walk.ExpectArrive = walk.Plan.CanMove;
            if (!Guard(() => CheckAttempt(walk), ExitCheckFailed)) yield break;
            while (_boot.HasOrder && !_finished)
            {
                yield return EndTurnStep(105, turned);
                if (_finished) yield break;
            }
            if (!Guard(() =>
            {
                Check("in a turned view the order arrived on [2,0] f3, the demo exactly where the shadow is", _boot.MarkerCell == C(2, 0, 3) && ShadowMatches("turned view"), Show(Triple()));
                return true;
            }, ExitCheckFailed)) yield break;
            QueueMouse(OffBoardPoint());
            yield return null;
            yield return null;
            yield return TurnReset(_boot.LastPlan, _boot.Refusals);
            if (_finished) yield break;
            _report.turnProbe =
                "Middle-drag 240 px right and 40 px down turned 60 degrees and tilted 10 (round 15: round the middle of the view); Q, E, Page Up and Page Down each moved one step; " +
                "the tilt stopped at both clamps; turned, the parent scale was shown and captured; turned and tilted to the top, the wheel out to Scale2 kept the turn and the tilt asked for, " +
                "the far zoom never looked past straight down, and back at Scale0 the camera was exactly where it had been; R returned exactly " +
                "to the zoom pose; in a turned view an order behaved as in the session. No turn or zoom moved the marker, spent " +
                "anything or clicked.";
        }

        private IEnumerator TurnKey(Key key, double dYaw, double dTilt, WalkPlan lastPlan, int refusals)
        {
            var before = Triple();
            double yaw = _boot.OrbitYawDeg + dYaw, tilt = _boot.OrbitTiltDeg + dTilt;
            yield return PressKey(key);
            if (_finished) yield break;
            yield return Park(); // round 10: the parking spot depends on the view, and the view just turned
            if (_finished) yield break;
            Guard(() => CheckTurn($"key {key}", before, yaw, tilt, lastPlan, refusals), ExitCheckFailed);
        }

        // ------------------------------------------------------------------ round 15: the pan (W/A/S/D) and the turn round the new centre

        private Vector2 ScreenOf(Vector3 world)
        {
            var sp = _cam.WorldToScreenPoint(world);
            return new Vector2(sp.x, sp.y);
        }

        /// Round 15: the camera is the zoom pose, turned round the focus by the orbit (exact at no turn; to a part in 10^5 of its
        /// distance from the origin when turned: float).
        private bool PoseAboutFocus(out string detail)
        {
            var t = _cam.transform;
            if (_boot.OrbitIsReset)
            {
                detail = "no turn; " + PoseText();
                return t.position.Equals(_boot.ZoomPosePosition) && t.rotation.Equals(_boot.ZoomPoseRotation);
            }
            var q = Quaternion.AngleAxis((float)_boot.OrbitYawDeg, Vector3.up) * Quaternion.AngleAxis((float)_boot.OrbitTiltDeg, Vector3.right);
            var pos = _boot.OrbitPivot + q * (_boot.ZoomPosePosition - _boot.OrbitPivot);
            float dp = (t.position - pos).magnitude, da = Quaternion.Angle(t.rotation, q * _boot.ZoomPoseRotation);
            detail = $"{PoseText()}; off by {dp:0.000000} units and {da:0.0000} degrees";
            return dp < 1e-5f * Mathf.Max(100f, pos.magnitude) && da < 1e-2f;
        }

        private bool InWorld(Vector3 focus) =>
            focus.x >= _boot.FocusMinX - 1e-3 && focus.x <= _boot.FocusMaxX + 1e-3 && focus.z >= _boot.FocusMinZ - 1e-3 && focus.z <= _boot.FocusMaxZ + 1e-3;

        /// Round 15: what a view change must leave alone: the unit and its movement and turn, the time tier and allowance, the
        /// selection, the committed order, and every order count.
        private (WalkerState walker, List<WalkCell> order, int tier, int allowance, bool selected, int issued, int arrived, int cancelled) GameState() =>
            (Triple(), _boot.OrderPath.ToList(), _boot.TurnTier, _boot.TurnAllowanceTenths, _boot.UnitSelected, _boot.OrdersIssued, _boot.OrdersArrived, _boot.OrdersCancelled);

        private bool SameGame((WalkerState walker, List<WalkCell> order, int tier, int allowance, bool selected, int issued, int arrived, int cancelled) a) =>
            a.walker == Triple() && a.order.SequenceEqual(_boot.OrderPath) && a.tier == _boot.TurnTier && a.allowance == _boot.TurnAllowanceTenths &&
            a.selected == _boot.UnitSelected && a.issued == _boot.OrdersIssued && a.arrived == _boot.OrdersArrived && a.cancelled == _boot.OrdersCancelled;

        private string GameText() =>
            $"{Show(Triple())}; order {_boot.OrderPath.Count} cells; tier {_boot.TurnTier}/{BrickTerrainCosts.Format(_boot.TurnAllowanceTenths)}; " +
            $"{(_boot.UnitSelected ? "selected" : "not selected")}; orders issued {_boot.OrdersIssued}, arrived {_boot.OrdersArrived}, cancelled {_boot.OrdersCancelled}";

        /// Round 15: wheel notches to visual step k (up: in, down: out), each a view: the walker and the focus untouched by it.
        private IEnumerator WheelTo(int k, string label)
        {
            for (int guard = 0; guard < 10 && _boot.VisualStep != k && !_finished; guard++)
            {
                yield return Settle();
                var state = GameState();
                var focus = _boot.OrbitPivot;
                bool moved = !_boot.ViewAtHome;
                yield return Wheel(_boot.VisualStep < k ? -1f : 1f);
                if (_finished) yield break;
                if (!Guard(() =>
                {
                    // A moved view keeps its focus (to float precision: the pan is redone against the new pose's aim) in the middle
                    // of the view; a view at home stays home (round 14's zoom).
                    var now = _boot.OrbitPivot;
                    var mid = _cam.WorldToScreenPoint(now);
                    bool middle = mid.z > 0 && Mathf.Abs(mid.x - _cam.pixelWidth * 0.5f) < 0.5f && Mathf.Abs(mid.y - _cam.pixelHeight * 0.5f) < 0.5f;
                    bool kept = moved ? (now - focus).magnitude < 1e-3f * Mathf.Max(1f, focus.magnitude / 100f) && middle && _cam.transform.position.y > now.y
                                      : _boot.ViewAtHome && now.Equals(_boot.HomeFocus);
                    Check($"{label}: a wheel notch to {BrickScaleLadder.VisualName(_boot.VisualStep)} " +
                          (moved ? "keeps the moved view's focus where it was, in the middle of the view (no snap home)" : "keeps the view at home") + ", and moves nothing",
                        kept && SameGame(state), $"focus ({F(focus.x)}, {F(focus.z)}) -> ({F(now.x)}, {F(now.z)}), drawn at ({F(mid.x)}, {F(mid.y)}); {GameText()}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            Guard(() => { Check($"{label}: at {BrickScaleLadder.VisualName(k)}", _boot.VisualStep == k, $"step {_boot.VisualStep}"); return true; }, ExitCheckFailed);
        }

        /// Round 15: hover a world point where it is drawn: the hex lit is the one the drawn hit lies in, named in the HUD.
        private IEnumerator HoverAndCheckHex(Vector3 world, string label)
        {
            var sp = ScreenOf(world);
            QueueMouse(sp);
            yield return null;
            yield return null;
            yield return null;
            if (_finished) yield break;
            Guard(() =>
            {
                var pt = _boot.OverviewHovered;
                bool ok = pt.HasValue;
                string detail = "nothing hovered";
                if (ok)
                {
                    int k = pt.Value.Step;
                    var own = OwnCellAt(k, pt.Value.Hit.x, pt.Value.Hit.z);
                    string name = BrickScaleLadder.VisualCellName(k, pt.Value.Visual.column, pt.Value.Visual.row);
                    ok = pt.Value.Visual == own && (_boot.HelpText.text ?? "").Contains(name) && pt.Value.Destination.HasValue;
                    detail = $"hit ({F(pt.Value.Hit.x)}, {F(pt.Value.Hit.y)}, {F(pt.Value.Hit.z)}) in {BrickScaleLadder.VisualCellName(k, own.column, own.row)}; lit {name}; " +
                             $"destination {(pt.Value.Destination.HasValue ? pt.Value.Destination.Value.ToString() : "none")}";
                    _report.pan.Add($"{label}: {detail}");
                }
                Check($"{label}: at the new centre the hover lights the hex the drawn hit lies in, names it, and has a destination", ok, detail);
                return true;
            }, ExitCheckFailed);
        }

        /// Round 15: hold a key for `frames` frames through the virtual keyboard, then let it go.
        private IEnumerator HoldKey(Key key, int frames)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            if (_manualPump) _pumpPending = true;
            for (int f = 0; f < frames && !_finished; f++) yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            if (_manualPump) _pumpPending = true;
            yield return null;
            yield return null;
        }

        private IEnumerator WaitSeconds(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until && !_finished) yield return null;
        }

        /// Round 15: orbit keys round the new centre: after each, the focus is unmoved and drawn at the same pixel (to 1 px), and
        /// nothing else changes. A picture after the keys that name one.
        private IEnumerator OrbitAround(string where, (Key key, string frame)[] keys, Vector3? place = null)
        {
            foreach (var (key, frame) in keys)
            {
                var focus = _boot.OrbitPivot;
                var px = ScreenOf(focus);
                var placePx = place.HasValue ? ScreenOf(place.Value) : default;
                var st = GameState();
                yield return PressKey(key);
                yield return Park();
                if (_finished) yield break;
                if (!Guard(() =>
                {
                    var now = ScreenOf(_boot.OrbitPivot);
                    Check($"pan probe, {where}, {key}: the view turns round the new centre: the focus is unmoved and drawn at the same pixel (within 1 px); nothing else changes",
                        _boot.OrbitPivot.Equals(focus) && (now - px).magnitude <= 1f && SameGame(st) && PoseAboutFocus(out _),
                        $"focus drawn at ({F(px.x)}, {F(px.y)}) -> ({F(now.x)}, {F(now.y)}); yaw {F((float)_boot.OrbitYawDeg)}, tilt {F((float)_boot.OrbitTiltDeg)}");
                    if (place.HasValue)
                    {
                        // The focus is on the ground in the middle (put there by the keys' pan), so the place brought there turns round
                        // it and stays by the middle: no further from it than before (1.3 times, the ellipse a turn draws, plus 2 px).
                        var pn = ScreenOf(place.Value);
                        var mid = new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f);
                        float before = (placePx - mid).magnitude, after = (pn - mid).magnitude;
                        Check($"pan probe, {where}, {key}: the place brought to the middle stays by it as the view turns round it",
                            after <= 1.3f * before + 2f, $"the place {before:0.0} px from the middle before, {after:0.0} px after; drawn at ({F(placePx.x)}, {F(placePx.y)}) -> ({F(pn.x)}, {F(pn.y)})");
                    }
                    return true;
                }, ExitCheckFailed)) yield break;
                if (_render && frame != null && !Guard(() => Capture(frame, true, null), ExitCheckFailed)) yield break;
            }
        }

        /// Round 15: hover a point, click it, and see the unit walk there: the click through the production path commits the route
        /// from where the unit stands (checked as every order is: CheckAttempt), and an end-turn press walks it if this turn had nothing left.
        private IEnumerator ClickThereAndWalk(Vector3 world, int index, string where, string frame)
        {
            yield return HoverAndCheckHex(world, $"pan probe, {where}, hovering the high point");
            if (_finished) yield break;
            if (_render && !Guard(() => Capture($"pan-{where}-hover", true, null), ExitCheckFailed)) yield break;
            var there = new AttemptState { Index = index, Target = _boot.HoverDestination ?? _boot.MarkerCell, View = $"pan probe, {where}, at the new centre", Frame = frame, ExpectArrive = false };
            int ordersBefore = _report.orders.Count;
            yield return ClickAndWatch(there);
            if (_finished) yield break;
            if (there.Plan != null) there.ExpectArrive = there.Plan.CanMove;
            if (!Guard(() => CheckAttempt(there), ExitCheckFailed)) yield break;
            if (_boot.HasOrder && there.Record != null && there.Record.walkedSteps == 0)
            {
                yield return EndTurnStep(index + 1, $"pan probe, {where}, at the new centre", frame);
                if (_finished) yield break;
            }
            Guard(() =>
            {
                int walked = _report.orders.Skip(ordersBefore).Sum(o => o.walkedSteps);
                Check($"pan probe, {where}: from the click at the new centre the unit walked", walked > 0, $"{walked} steps; {GameText()}");
                _report.pan.Add($"{where}: clicked {there.Target} at the new centre; the unit walked {walked} steps; {GameText()}");
                return true;
            }, ExitCheckFailed);
        }


        /// Round 15: the highest point of a sampled ground (the whole grid round the focus, on screen or not), named by the band it
        /// is drawn in, its height, its hex at step k and the fine column under it.
        private (Vector3 world, string name)? HighestInGrid(OverviewGrid grid, int k)
        {
            float p = _boot.CellSize;
            double best = double.MinValue;
            Vector3 bestWorld = default;
            // Not within a quarter of the sampled half-width of the world's edge: pulled to the middle of the view, such a place
            // would ask the focus to leave the world (the edge stops it; part C tests that on its own).
            double margin = 0.25 * BrickOverviewTerrain.Spacing(grid.Step) * BrickOverviewTerrain.SamplesPerHalfWidth;
            for (int i = 0; i < grid.PointCount; i++)
            {
                var (x, y, z) = grid.Point(i);
                if (grid.IsSkippedAt(x, z)) continue;
                if (x * p < _boot.FocusMinX + margin * p || x * p > _boot.FocusMaxX - margin * p || z * p < _boot.FocusMinZ + margin * p || z * p > _boot.FocusMaxZ - margin * p) continue;
                if (y > best + 1e-9) { best = y; bestWorld = new Vector3((float)x, (float)y, (float)z) * p; }
            }
            if (best == double.MinValue) return null;
            var column = BrickChunkLayout.ChunkOf(new BrickCell(Mathf.FloorToInt(bestWorld.x / p), Mathf.FloorToInt(bestWorld.z / p)));
            int top = _boot.World.TopFloor(column);
            var band = BrickOverviewTerrain.SampleBox(_boot.World, grid.Spacing, bestWorld.x / p, bestWorld.z / p).band;
            var hex = BrickScaleLadder.ActionableCellAt(k, bestWorld.x / p, bestWorld.z / p);
            string what = band == BrickOverviewTerrain.Band.Snow ? "a snow-capped peak" : band == BrickOverviewTerrain.Band.Rock ? "a rocky summit" :
                          band == BrickOverviewTerrain.Band.Upland ? "an upland top" : "a rise";
            return (bestWorld, $"{what}, the highest ground sampled round the view ({best:0} cubes up): hex {BrickScaleLadder.VisualCellName(k, hex.column, hex.row)}, " +
                               $"over fine column [{column.Column},{column.Row}] (top floor f{top})");
        }


        /// Round 15: hover a world point on the detail region at x2/x4: the fine cell under the pointer, its hexagon at this scale
        /// the one the drawn hit lies in (BrickScaleLadder.ActionableCellAt), a destination, all named in the HUD.
        private IEnumerator HoverDetailAndCheck(Vector3 world, string label)
        {
            QueueMouse(ScreenOf(world));
            yield return null;
            yield return null;
            yield return null;
            if (_finished) yield break;
            Guard(() =>
            {
                var hit = _boot.PointerHit;
                var cell = _boot.HoveredCell;
                var coarse = _boot.HoveredCoarseCell;
                bool ok = hit.HasValue && cell.HasValue && coarse.HasValue && _boot.HoverDestination.HasValue;
                string detail = "nothing hovered";
                if (ok)
                {
                    var own = BrickScaleLadder.ActionableCellAt(_boot.VisualStep, hit.Value.x / _boot.CellSize, hit.Value.z / _boot.CellSize);
                    ok = coarse.Value.Column == own.column && coarse.Value.Row == own.row && (_boot.HelpText.text ?? "").Contains(_boot.HoverDestination.Value.ToString());
                    detail = $"hit ({F(hit.Value.x)}, {F(hit.Value.y)}, {F(hit.Value.z)}); fine cell {cell.Value}; lit {coarse.Value} (the hit's hexagon: [{own.column},{own.row}]); " +
                             $"destination {_boot.HoverDestination.Value}";
                    _report.pan.Add($"{label}: {detail}");
                }
                Check($"{label}: at the new centre the hover lights the hexagon the drawn hit lies in, under a fine cell, with a destination named in the HUD", ok, detail);
                return true;
            }, ExitCheckFailed);
        }

        /// Round 15 review fix: after a pan the focus eases onto the ground in the middle of the view for a moment (EaseFocus); the
        /// checks wait for it to settle (at most 3 s).
        private IEnumerator Settle()
        {
            float until = Time.realtimeSinceStartup + 3f;
            while (_boot.FocusSettling && Time.realtimeSinceStartup < until && !_finished) yield return null;
        }

        /// Round 15: hold keys together for a time (real seconds) through the virtual keyboard, then let them go; in a render run
        /// one picture halfway through, the keys still held. Returns, through `elapsed`, the seconds the keys were held as this
        /// test's frames counted them.
        private IEnumerator HoldKeysFor(Key[] keys, float seconds, string duringFrame, float[] elapsed)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
            if (_manualPump) _pumpPending = true;
            yield return null;
            float start = Time.realtimeSinceStartup;
            float held = 0f;
            bool pictured = duringFrame == null || !_render;
            while (Time.realtimeSinceStartup - start < seconds && !_finished)
            {
                held += Time.unscaledDeltaTime;
                if (!pictured && Time.realtimeSinceStartup - start >= 0.5f * seconds)
                {
                    pictured = true;
                    _report.pan.Add($"{duringFrame}: mid-pan, {string.Join("+", keys)} held, focus ({F(_boot.OrbitPivot.x)}, {F(_boot.OrbitPivot.y)}, {F(_boot.OrbitPivot.z)})");
                    if (!Guard(() => Capture(duringFrame, true, null), ExitCheckFailed)) yield break;
                }
                yield return null;
            }
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            if (_manualPump) _pumpPending = true;
            yield return null;
            yield return null;
            if (elapsed != null && elapsed.Length > 0) elapsed[0] = held;
        }

        /// Round 15 (Amendment 1: "WASD = pan the camera, relative to its current view"): brings a world point to the middle of
        /// the view with W/A/S/D, as a player would: holds the keys towards it (the right/left axis, then the forward/back one), for
        /// as long as their pace (BrickPan.KeyPaceOfDistance x the camera's distance per second) needs, lets go, looks again, until
        /// the point is drawn within `tolerance` of the middle. Each hold is a view: the game untouched (checked). In a render run
        /// one picture mid-hold (`duringFrame`).
        private IEnumerator KeysToCentre(Vector3 world, string where, string duringFrame, float tolerance)
        {
            var centre = new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f);
            var state = GameState();
            int holds = 0;
            string picture = duringFrame;
            for (int round = 0; round < 24 && !_finished; round++)
            {
                var sp = _cam.WorldToScreenPoint(world);
                if (sp.z > 0 && (new Vector2(sp.x, sp.y) - centre).magnitude <= tolerance) break;
                var t = _cam.transform;
                var fwd = Mathf.Abs(t.forward.y) > 0.999f ? t.up : t.forward;
                var r2 = new Vector2(t.right.x, t.right.z).normalized;
                var f2 = new Vector2(fwd.x, fwd.z).normalized;
                var focus = _boot.OrbitPivot;
                var d = new Vector2(world.x - focus.x, world.z - focus.z);
                float dr = Vector2.Dot(d, r2), df = Vector2.Dot(d, f2);
                float pace = (float)BrickPan.KeyPaceOfDistance * (t.position - focus).magnitude;
                if (pace <= 0f) break;
                foreach (var (amount, plus, minus) in new[] { (dr, Key.D, Key.A), (df, Key.W, Key.S) })
                {
                    float secs = Mathf.Abs(amount) / pace;
                    if (secs < 0.004f) continue;
                    yield return HoldKeysFor(new[] { amount > 0 ? plus : minus }, Mathf.Min(secs, 3f), picture, null);
                    if (_finished) yield break;
                    picture = null;
                    holds++;
                }
            }
            yield return Park();
            yield return Settle();
            if (_finished) yield break;
            Guard(() =>
            {
                var fs = ScreenOf(world);
                float off = (fs - centre).magnitude;
                Check($"pan probe, {where}: W/A/S/D brought the place to the middle of the view (within {tolerance:0} px, {holds} holds of the keys)",
                    off <= tolerance && SameGame(state) && InWorld(_boot.OrbitPivot),
                    $"the place drawn at ({F(fs.x)}, {F(fs.y)}), {off:0.0} px from the middle; {GameText()}");
                Check($"pan probe, {where}: holding W/A/S/D spent no movement and changed no order, turn, tier or selection", SameGame(state), GameText());
                // The pan's end let the focus settle on the ground drawn in the middle of the view (EaseFocus), the camera at the zoom
                // pose's own offset from it: above it and looking at it.
                var pivot = _boot.OrbitPivot;
                var mid = ScreenOf(pivot);
                float under = _boot.GroundHeightAlong(new Ray(_cam.transform.position, _cam.transform.forward));
                Check($"pan probe, {where}: the focus settled on the ground drawn in the middle of the view (the place's own ground), not on home's plane; the camera above it",
                        !_boot.FocusSettling && (mid - centre).magnitude <= 0.5f && Mathf.Abs(pivot.y - under) <= 1e-3f * _boot.CellSize &&
                        _cam.transform.position.y > pivot.y && _boot.ZoomPoseElevationDeg() > 0,
                        $"focus ({F(pivot.x)}, {F(pivot.y)}, {F(pivot.z)}) drawn at ({F(mid.x)}, {F(mid.y)}); ground under the middle at height {F(under)}; " +
                        $"{(pivot - world).magnitude:0.000} units from the place");
                _report.pan.Add($"{where}: W/A/S/D brought the place to ({F(fs.x)}, {F(fs.y)}), {off:0.0} px from the middle, in {holds} holds; focus " +
                                $"({F(pivot.x)}, {F(pivot.y)}, {F(pivot.z)}), {(pivot - world).magnitude:0.000} units from the place; {GameText()}");
                return true;
            }, ExitCheckFailed);
        }

        /// Round 15 (Amendment 1: "Pan from a turned and tilted view, proving direction and scale are sensible relative to the
        /// view"): with the view turned and tilted, W then D held: the camera slides along its own forward, then its right,
        /// flattened onto the ground; it stays level and keeps its turn and tilt; the slide is BrickPan.KeyPaceOfDistance of the
        /// camera's distance to the focus per second held (within half of it either way: the frames' clock is the test's own).
        private IEnumerator PanFromTurnedView(string where, string frame)
        {
            foreach (var (key, along) in new[] { (Key.W, "forward"), (Key.D, "right") })
            {
                yield return Settle();
                var t = _cam.transform;
                var fwd = Mathf.Abs(t.forward.y) > 0.999f ? t.up : t.forward;
                var axis = key == Key.D ? new Vector2(t.right.x, t.right.z) : new Vector2(fwd.x, fwd.z);
                axis.Normalize();
                var sight = t.forward;
                var rotAt = t.rotation;
                var focusAt = _boot.OrbitPivot;
                var offsetAt = t.position - focusAt;
                float distance = offsetAt.magnitude;
                double yaw = _boot.OrbitYawDeg, tilt = _boot.OrbitAskedTiltDeg;
                var st = GameState();
                var held = new float[1];
                double applied0 = _boot.KeyPanSeconds;
                yield return HoldKeysFor(new[] { key }, 0.3f, null, held);
                yield return Settle();
                if (_finished) yield break;
                held[0] = (float)(_boot.KeyPanSeconds - applied0); // the frame time the player applied the key for (a long frame counts whole)
                if (!Guard(() =>
                {
                    // The focus moved by the key's slide (level, along the axis) plus the settling glide along the line of sight onto
                    // the ground in the middle: take the glide out (it is (dy / sight.y) x sight) and the key's slide is left.
                    var df = _boot.OrbitPivot - focusAt;
                    var glide = sight.y < -1e-3f ? sight * (df.y / sight.y) : Vector3.zero;
                    var slide = df - glide;
                    var s2 = new Vector2(slide.x, slide.z);
                    float dot = s2.magnitude > 0 ? Vector2.Dot(s2.normalized, axis) : 0f;
                    float pace = held[0] > 0f && distance > 0f ? s2.magnitude / (distance * held[0]) : 0f;
                    var offsetNow = _cam.transform.position - _boot.OrbitPivot;
                    Check($"pan probe, {where}, {key} held from the turned and tilted view (yaw {yaw:0}, tilt {tilt:0}): the view slides along the camera's {along} " +
                          $"(flattened, level), its turn and tilt kept, at about {BrickPan.KeyPaceOfDistance:0.0} of the camera's distance a second, then settles on the " +
                          "ground in the middle with the camera at the same offset from it; the game untouched",
                        s2.magnitude > 1e-3f && dot > 0.999f && Mathf.Abs(slide.y) < 1e-3f * Mathf.Max(1f, distance) && Quaternion.Angle(rotAt, _cam.transform.rotation) < 1e-3f &&
                        _boot.OrbitYawDeg == yaw && _boot.OrbitAskedTiltDeg == tilt && pace > 0.5 * BrickPan.KeyPaceOfDistance && pace < 1.5 * BrickPan.KeyPaceOfDistance &&
                        (offsetNow - offsetAt).magnitude < 1e-3f * Mathf.Max(1f, distance) && SameGame(st) && PoseAboutFocus(out _),
                        $"focus moved ({F(df.x)}, {F(df.y)}, {F(df.z)}): the key's slide {s2.magnitude:0.000} units in {held[0]:0.000} s at distance {distance:0.0} " +
                        $"({pace:0.00} of the distance a second, along the {along} {dot:0.0000}), the glide {glide.magnitude:0.000}; camera offset kept to " +
                        $"{(offsetNow - offsetAt).magnitude:0.0000}; {GameText()}");
                    _report.pan.Add($"{where}: {key} held {held[0]:0.000} s from the turned and tilted view (yaw {yaw:0}, tilt {tilt:0}): the view slid {s2.magnitude:0.000} units " +
                                    $"along the camera's {along} (cosine {dot:0.0000}), {pace:0.00} of its distance a second; then the focus glided {glide.magnitude:0.000} " +
                                    "units along the line of sight onto the ground in the middle");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            yield return Park();
            if (_render && frame != null && !Guard(() => Capture(frame, true, null), ExitCheckFailed)) yield break;
        }

        /// Round 15 review fix (Codex 1, AGY 1): from x128 over a place (the summit) in to x1 and back out to x128: at every step the
        /// camera is above the focus and looks at it (the zoom pose's own offset from it), the focus is drawn in the middle, the place
        /// is on screen near it, and at x1..x8 the hover in the middle has a destination near the place (pickable there).
        private IEnumerator ZoomLadderOverPlace(Vector3 place, string where)
        {
            var centre = new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f);
            var placeColumn = BrickChunkLayout.ChunkOf(new BrickCell(Mathf.FloorToInt(place.x / _boot.CellSize), Mathf.FloorToInt(place.z / _boot.CellSize)));
            var st = GameState();
            foreach (int k in new[] { 6, 5, 4, 3, 2, 1, 0, 1, 2, 3, 4, 5, 6, 7 })
            {
                yield return WheelTo(k, $"pan probe, {where}, the zoom ladder over the place");
                if (_finished) yield break;
                QueueMouse(centre);
                yield return null;
                yield return null;
                yield return null;
                if (_finished) yield break;
                if (!Guard(() =>
                {
                    var focus = _boot.OrbitPivot;
                    var cam = _cam.transform.position;
                    var f = _cam.WorldToScreenPoint(focus);
                    var pp = _cam.WorldToScreenPoint(place);
                    var dest = _boot.HoverDestination ?? (_boot.OverviewHovered.HasValue ? _boot.OverviewHovered.Value.Destination : (WalkCell?)null);
                    // What is pickable is what is in the middle: the hover's destination by the focus's own column (a hex at this step
                    // and a margin). The place itself is on screen from x4 out; nearer in, the W/A/S/D centring left it a few cubes off
                    // the middle (the keys move whole frames), so there the focus must be on the place's own ground (its height).
                    var focusColumn = BrickChunkLayout.ChunkOf(new BrickCell(Mathf.FloorToInt(focus.x / _boot.CellSize), Mathf.FloorToInt(focus.z / _boot.CellSize)));
                    int hexCols = BrickScaleLadder.VisualCubeSize(k) / 2 + 2;
                    bool near = dest.HasValue && Math.Abs(dest.Value.Column.Column - focusColumn.Column) <= hexCols && Math.Abs(dest.Value.Column.Row - focusColumn.Row) <= hexCols;
                    bool placeShown = pp.z > 0 && pp.x >= 0 && pp.x <= _cam.pixelWidth && pp.y >= 0 && pp.y <= _cam.pixelHeight;
                    bool onPlace = Mathf.Abs(focus.y - place.y) <= 2f * _boot.CellSize;
                    Check($"pan probe, {where}, {BrickScaleLadder.VisualName(k)}: over the place the camera is above the focus and looks at it, the focus drawn in the middle, " +
                          (k >= 2 ? "the place on screen" : "the focus on the place's own ground") + (k <= 3 ? ", and the hover in the middle has a destination there" : ""),
                        cam.y > focus.y && f.z > 0 && Mathf.Abs(f.x - centre.x) < 0.5f && Mathf.Abs(f.y - centre.y) < 0.5f && _boot.ZoomPoseElevationDeg() > 0 &&
                        (k >= 2 ? placeShown : onPlace) && (k > 3 || near) && SameGame(st),
                        $"camera y {F(cam.y)} over the focus ({F(focus.x)}, {F(focus.y)}, {F(focus.z)}) drawn at ({F(f.x)}, {F(f.y)}, depth {F(f.z)}); the place at " +
                        $"({F(pp.x)}, {F(pp.y)}, depth {F(pp.z)}), height {F(place.y)}; hover destination {(dest.HasValue ? dest.Value.ToString() : "none")} " +
                        $"(focus column [{focusColumn.Column},{focusColumn.Row}], place column [{placeColumn.Column},{placeColumn.Row}])");
                    _report.pan.Add($"{where}, {BrickScaleLadder.VisualName(k)}: camera y {F(cam.y)}, focus y {F(focus.y)}, the place drawn at ({F(pp.x)}, {F(pp.y)}); hover destination " +
                                    $"{(dest.HasValue ? dest.Value.ToString() : "none")}");
                    return true;
                }, ExitCheckFailed)) yield break;
                if (_render && (k == 2 || k == 0) && !Guard(() => Capture($"pan-{BrickScaleLadder.VisualName(k)}-summit", true, null), ExitCheckFailed)) yield break;
            }
            yield return Park();
        }

        /// Round 15 (Amendment 1: the middle-drag keeps round 9's turn and tilt, now round the new centre): a middle-drag of (dx, dy)
        /// pixels turns by dx and tilts by -dy times BrickOrbit.DragDegPerPixel (the tilt within the pose's clamps), round the focus,
        /// which stays put and drawn at the same pixel; a place brought to the middle stays near it; a left press during the drag
        /// and one straight after click nothing; the game is untouched.
        private IEnumerator MiddleDragTurn(float dx, float dy, string where, string frame, Vector3? place)
        {
            var from = new Vector2(_cam.pixelWidth * 0.5f + 40f, _cam.pixelHeight * 0.5f - 60f); // off the middle, as a hand would
            var focus = _boot.OrbitPivot;
            var px = ScreenOf(focus);
            var placePx = place.HasValue ? ScreenOf(place.Value) : default;
            var centre = new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f);
            double yaw0 = _boot.OrbitYawDeg, asked0 = _boot.OrbitAskedTiltDeg;
            var st = GameState();
            var lastPlan = _boot.LastPlan;
            int refusals = _boot.Refusals;
            QueueMouseState(from, middle: true);
            yield return null;
            yield return null;
            const int steps = 8;
            for (int i = 1; i <= steps && !_finished; i++)
            {
                var at = from + new Vector2(dx, dy) * ((float)i / steps);
                bool left = i == steps / 2;
                QueueMouseState(at, left: left, middle: true);
                yield return null;
                yield return null;
                if (left)
                {
                    QueueMouseState(at, middle: true);
                    yield return null;
                    yield return null;
                }
            }
            var end = from + new Vector2(dx, dy);
            QueueMouseState(end);
            yield return null;
            QueueMouseState(end, left: true); // a left press straight after the drag
            yield return null;
            yield return null;
            QueueMouseState(end);
            yield return null;
            yield return WaitSeconds(BrickChunkBootstrap.DragClickGuardSeconds + 0.1f);
            yield return Park();
            if (_finished) yield break;
            if (!Guard(() =>
            {
                var now = ScreenOf(_boot.OrbitPivot);
                double wantYaw = yaw0 + dx * BrickOrbit.DragDegPerPixel, wantAsked = asked0 - dy * BrickOrbit.DragDegPerPixel;
                Check($"pan probe, {where}: a middle-drag of ({dx:0}, {dy:0}) px turns and tilts round the new centre (yaw {yaw0:0} -> {wantYaw:0}, tilt asked " +
                      $"{asked0:0} -> {wantAsked:0}): the focus unmoved and drawn at the same pixel (within 1 px); a left press during and one straight after clicked nothing; the game untouched",
                    Math.Abs(_boot.OrbitYawDeg - wantYaw) < 1e-6 && Math.Abs(_boot.OrbitAskedTiltDeg - wantAsked) < 1e-6 && _boot.OrbitPivot.Equals(focus) &&
                    (now - px).magnitude <= 1f && SameGame(st) && ReferenceEquals(_boot.LastPlan, lastPlan) && _boot.Refusals == refusals && PoseAboutFocus(out _),
                    $"yaw {F((float)_boot.OrbitYawDeg)}, tilt asked {F((float)_boot.OrbitAskedTiltDeg)} (shown {F((float)_boot.OrbitTiltDeg)}); focus drawn at " +
                    $"({F(px.x)}, {F(px.y)}) -> ({F(now.x)}, {F(now.y)}); {GameText()}");
                if (place.HasValue)
                {
                    var pn = ScreenOf(place.Value);
                    float before = (placePx - centre).magnitude, after = (pn - centre).magnitude;
                    Check($"pan probe, {where}: the place brought to the middle stays by it as the drag turns the view round it (no further from the middle than " +
                          "1.3 times before, plus 2 px)", after <= 1.3f * before + 2f,
                          $"the place {before:0.0} px from the middle before, {after:0.0} px after, drawn at ({F(pn.x)}, {F(pn.y)})");
                }
                _report.pan.Add($"{where}: middle-drag ({dx:0}, {dy:0}) px: yaw {F((float)yaw0)} -> {F((float)_boot.OrbitYawDeg)}, tilt asked {F((float)asked0)} -> " +
                                $"{F((float)_boot.OrbitAskedTiltDeg)}; the focus stayed at ({F(now.x)}, {F(now.y)}); nothing clicked; {GameText()}");
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && frame != null && !Guard(() => Capture(frame, true, null), ExitCheckFailed)) yield break;
        }

        /// Round 15 (owner: "we need to be able to re-center ourselves"; Amendment 1: "WASD for panning the camera makes more sense,
        /// with the middle mouse to turn/tilt as we have it now"): in one run, through the production controls, at a coarse step
        /// (x128) and a fine one (x2): F centres the view on the unit; W/A/S/D bring a distant named place to the middle; Q/E/
        /// Page Up/Page Down and a middle-drag turn and tilt round it (it stays the pivot, to a pixel); from the turned and tilted
        /// view W and D slide along the camera's own forward and right at a sensible pace; the wheel zooms in and out over it (no
        /// snap home); there the hover lights the hex under the pointer and a click commits a route from the unit, which walks; a
        /// committed order, the selection, the turn and the movement left survive every pan, turn and zoom; no key, drag or wheel
        /// of the view spends or orders anything; the world's edge stops a pan; R brings the view home exactly.
        private IEnumerator PanProbe()
        {
            _step = "pan";
            yield return Park();
            if (_finished) yield break;
            int resamples0 = _boot.GroundResamples;
            string coarseName = "", fineName = "";
            float p = _boot.CellSize;
            float tolerance = 0.03f * _cam.pixelHeight; // the keys move whole frames: a few hundredths of the screen at most

            // ---- A: the coarse step, x128, far from home where the unit stands.
            yield return WheelTo(7, "pan probe, out to x128");
            if (_finished) yield break;
            _step = "pan-x128";
            var state = GameState();
            yield return PressKey(Key.F);
            yield return Park();
            if (_finished) yield break;
            var unitAt = _boot.MarkerPoint(_boot.MarkerCell);
            if (!Guard(() =>
            {
                var ua = ScreenOf(unitAt);
                var mid = new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f);
                Check("pan probe, x128: F centres the view on the unit (the focus on its marker, its height too: the unit drawn in the middle, to half a pixel), a view that moves nothing",
                    (_boot.OrbitPivot - unitAt).magnitude < 1e-2f && (ua - mid).magnitude <= 0.5f && SameGame(state) && PoseAboutFocus(out _),
                    $"focus ({F(_boot.OrbitPivot.x)}, {F(_boot.OrbitPivot.y)}, {F(_boot.OrbitPivot.z)}), unit ({F(unitAt.x)}, {F(unitAt.y)}, {F(unitAt.z)}) drawn at ({F(ua.x)}, {F(ua.y)}); {GameText()}");
                _report.pan.Add($"x128: F: focus on the unit {_boot.MarkerCell} at ({F(unitAt.x)}, {F(unitAt.z)})");
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("pan-x128-unit", true, null), ExitCheckFailed)) yield break;

            // A committed order waiting, to show it survives the pans, the turns and the zooms: 1.5 x128 hexes east and 1 south of
            // the unit (on screen below the right panel in both runs; far more than this turn's movement, so it waits).
            {
                var target = unitAt + new Vector3(1.5f * BrickScaleLadder.VisualCubeSize(7) * p, 0f, -1f * BrickScaleLadder.VisualCubeSize(7) * p);
                double h = _boot.ActiveOverview.Grid.HeightAt(target.x / p, target.z / p);
                QueueMouse(ScreenOf(new Vector3(target.x, (float)(double.IsNaN(h) ? 0 : h) * p, target.z)));
                yield return null;
                yield return null;
                yield return null;
                if (_finished) yield break;
                var order = new AttemptState { Index = 901, Target = _boot.HoverDestination ?? _boot.MarkerCell, View = "pan probe, x128, an order to leave waiting", ExpectArrive = false };
                yield return ClickAndWatch(order);
                if (_finished) yield break;
                if (order.Plan != null) order.ExpectArrive = order.Plan.CanMove;
                if (!Guard(() => CheckAttempt(order), ExitCheckFailed)) yield break;
                if (!Guard(() => { Check("pan probe, x128: an order is committed and left waiting before the pans", _boot.HasOrder, GameText()); return true; }, ExitCheckFailed)) yield break;
            }
            yield return Park();
            if (_finished) yield break;
            state = GameState();
            var peak = HighestInGrid(_boot.ActiveOverview.Grid, 7);
            if (!Guard(() => { Check("pan probe, x128: a named high place round the view to pan to", peak.HasValue, "none"); return true; }, ExitCheckFailed) || !peak.HasValue) yield break;
            coarseName = peak.Value.name;
            var pw = peak.Value.world;
            _report.pan.Add($"x128: the place: {coarseName}, at ({F(pw.x)}, {F(pw.y)}, {F(pw.z)}), {(new Vector2(pw.x - unitAt.x, pw.z - unitAt.z)).magnitude / p:0} cubes from the unit; {GameText()}");
            if (_render && !Guard(() => Capture("pan-x128-before", true, null), ExitCheckFailed)) yield break;
            yield return KeysToCentre(pw, "x128", "pan-x128-during", tolerance);
            if (_finished) yield break;
            if (_render && !Guard(() => Capture("pan-x128-after", true, null), ExitCheckFailed)) yield break;
            yield return OrbitAround("x128", new[] { (Key.Q, (string)null), (Key.Q, "pan-x128-orbit-1"), (Key.PageDown, "pan-x128-orbit-2"), (Key.E, (string)null) }, pw);
            if (_finished) yield break;
            yield return MiddleDragTurn(-80f, -24f, "x128", "pan-x128-drag-turn", pw);
            if (_finished) yield break;
            // From the turned and tilted view: W and D slide along the camera's own forward and right.
            yield return PanFromTurnedView("x128", "pan-x128-turned-pan");
            if (_finished) yield break;
            yield return KeysToCentre(pw, "x128, back to the place from the turned view", null, tolerance);
            if (_finished) yield break;

            // Zoom in and out over it: the focus kept, drawn at the same pixel at every overview step, home elsewhere.
            var focusPx = ScreenOf(_boot.OrbitPivot);
            foreach (var (k, frame) in new[] { (6, "pan-x64-zoom-in"), (5, "pan-x32-zoom-in"), (7, "pan-x128-zoom-out") })
            {
                yield return WheelTo(k, "pan probe, zoom over the new centre");
                if (_finished) yield break;
                if (!Guard(() =>
                {
                    var now = ScreenOf(_boot.OrbitPivot);
                    var home = _cam.WorldToScreenPoint(_boot.HomeFocus);
                    bool homeElsewhere = home.z <= 0 || (new Vector2(home.x, home.y) - now).magnitude > 0.1f * _cam.pixelHeight;
                    Check($"pan probe, {BrickScaleLadder.VisualName(k)}: zoomed over the new centre, which stays drawn at the same pixel (within 1 px); home is not where the view looks",
                        (now - focusPx).magnitude <= 1f && homeElsewhere && PoseAboutFocus(out _),
                        $"focus drawn at ({F(now.x)}, {F(now.y)}), was ({F(focusPx.x)}, {F(focusPx.y)}); home at ({F(home.x)}, {F(home.y)}, depth {F(home.z)})");
                    return true;
                }, ExitCheckFailed)) yield break;
                if (_render && frame != null && !Guard(() => Capture(frame, true, null), ExitCheckFailed)) yield break;
            }
            yield return ZoomLadderOverPlace(pw, "x128 summit"); // review fix: in to x1 over the 39-cube summit and back
            if (_finished) yield break;
            if (!Guard(() => { Check("pan probe: after the pans, the turns and the zooms, the committed order, selection, turn and movement left are as they were", SameGame(state), GameText()); return true; }, ExitCheckFailed)) yield break;
            yield return ClickThereAndWalk(pw, 903, "x128", "pan-x128-walk");
            if (_finished) yield break;

            // ---- B: the fine step, x2, at home: the north-east mesa top, the board's landmark high ground.
            _step = "pan-x2";
            yield return PressKey(Key.R);
            yield return Park();
            yield return WheelTo(1, "pan probe, in to x2 at home");
            if (_finished) yield break;
            var mesa = new WalkCell(new BrickChunk(6, 6), 6);
            if (!Guard(() => { Check("pan probe, x2: the north-east mesa top [6,6] f6 is a cell of the board", _boot.World.IsCell(mesa) && _boot.World.IsBoard(mesa.Column), mesa.ToString()); return true; }, ExitCheckFailed)) yield break;
            var mo = BrickChunkLayout.OriginOf(mesa.Column);
            var mw = new Vector3((float)(mo.X + 1.0), (float)_boot.DisplayHeightOf(mesa), (float)(mo.Z + 1.0)) * p;
            fineName = $"the north-east mesa top, {mesa} (the board's high ground, under the right panel at the start)";
            _report.pan.Add($"x2: the place: {fineName}, drawn at ({F(mw.x)}, {F(mw.y)}, {F(mw.z)}); {GameText()}");
            state = GameState();
            if (_render && !Guard(() => Capture("pan-x2-before", true, null), ExitCheckFailed)) yield break;
            yield return KeysToCentre(mw, "x2", "pan-x2-during", tolerance);
            if (_finished) yield break;
            if (_render && !Guard(() => Capture("pan-x2-after", true, null), ExitCheckFailed)) yield break;
            yield return OrbitAround("x2", new[] { (Key.E, (string)null), (Key.PageUp, "pan-x2-orbit") }, mw);
            if (_finished) yield break;
            yield return MiddleDragTurn(60f, 20f, "x2", "pan-x2-drag-turn", mw);
            if (_finished) yield break;
            yield return PanFromTurnedView("x2", null);
            if (_finished) yield break;
            yield return KeysToCentre(mw, "x2, back to the mesa from the turned view", null, tolerance);
            if (_finished) yield break;
            foreach (var (k, frame) in new[] { (0, "pan-x1-zoom-in"), (2, "pan-x4-zoom-out"), (1, (string)null) })
            {
                yield return WheelTo(k, "pan probe, zoom over the fine centre");
                if (_finished) yield break;
                if (!Guard(() =>
                {
                    var now = _cam.WorldToScreenPoint(_boot.OrbitPivot);
                    bool central = now.z > 0 && Mathf.Abs(now.x - _cam.pixelWidth * 0.5f) < 0.5f && Mathf.Abs(now.y - _cam.pixelHeight * 0.5f) < 0.5f;
                    Check($"pan probe, {BrickScaleLadder.VisualName(k)}: zoomed over the new centre: the focus is kept and drawn in the middle of the view (half a pixel)",
                        central && PoseAboutFocus(out _) && SameGame(state), $"focus drawn at ({F(now.x)}, {F(now.y)}); {GameText()}");
                    return true;
                }, ExitCheckFailed)) yield break;
                if (_render && frame != null && !Guard(() => Capture(frame, true, null), ExitCheckFailed)) yield break;
            }
            yield return HoverDetailAndCheck(mw, "pan probe, x2, hovering the mesa top");
            if (_finished) yield break;
            if (_render && !Guard(() => Capture("pan-x2-hover", true, null), ExitCheckFailed)) yield break;
            {
                var there = new AttemptState { Index = 905, Target = _boot.HoverDestination ?? _boot.MarkerCell, View = "pan probe, x2, at the mesa", ExpectArrive = false };
                int ordersBefore = _report.orders.Count;
                yield return ClickAndWatch(there);
                if (_finished) yield break;
                if (there.Plan != null) there.ExpectArrive = there.Plan.CanMove;
                if (!Guard(() => CheckAttempt(there), ExitCheckFailed)) yield break;
                if (_boot.HasOrder && there.Record != null && there.Record.walkedSteps == 0)
                {
                    yield return EndTurnStep(906, "pan probe, x2, at the mesa");
                    if (_finished) yield break;
                }
                if (!Guard(() =>
                {
                    int walked = _report.orders.Skip(ordersBefore).Sum(o => o.walkedSteps);
                    Check("pan probe, x2: from the click at the mesa the unit (far away) committed the route there and walked", walked > 0, $"{walked} steps; {GameText()}");
                    _report.pan.Add($"x2: clicked {there.Target} at the mesa; the unit walked {walked} steps towards it; {GameText()}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            yield return Park();
            yield return PressKey(Key.F);
            yield return Park();
            if (_finished) yield break;
            var unitNow = _boot.MarkerPoint(_boot.MarkerCell);
            if (!Guard(() =>
            {
                var un = ScreenOf(unitNow);
                Check("pan probe, x2: F centres the view on the unit, far from home (drawn in the middle, to half a pixel), the far ground sampled round it",
                    (_boot.OrbitPivot - unitNow).magnitude < 1e-2f && (un - new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f)).magnitude <= 0.5f &&
                    Math.Abs(_boot.FarGroundCentre.x - _boot.OrbitPivot.x / p) <= 0.25 * BrickChunkBootstrap.FarGroundHalfWidth + 1e-6 &&
                    Math.Abs(_boot.FarGroundCentre.z - _boot.OrbitPivot.z / p) <= 0.25 * BrickChunkBootstrap.FarGroundHalfWidth + 1e-6,
                    $"focus ({F(_boot.OrbitPivot.x)}, {F(_boot.OrbitPivot.y)}, {F(_boot.OrbitPivot.z)}), unit ({F(unitNow.x)}, {F(unitNow.y)}, {F(unitNow.z)}) drawn at ({F(un.x)}, {F(un.y)}), " +
                    $"far ground centre ({_boot.FarGroundCentre.x:0.0}, {_boot.FarGroundCentre.z:0.0})");
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("pan-x2-unit", true, null), ExitCheckFailed)) yield break;

            // ---- C: the world's edge, and R home.
            _step = "pan-edge";
            yield return PressKey(Key.R);
            yield return Park();
            yield return WheelTo(7, "pan probe, out to x128 at home");
            if (_finished) yield break;
            {
                var st = GameState();
                var held = new float[1];
                yield return HoldKeysFor(new[] { Key.D }, 2.6f, null, held); // 0.9 of ~1,000 units a second: past x = +1,602
                if (_finished) yield break;
                var at = _cam.transform.position;
                var focusAt = _boot.OrbitPivot;
                yield return HoldKeysFor(new[] { Key.D }, 0.3f, null, null); // more D at the edge moves nothing
                if (_finished) yield break;
                yield return Park();
                if (!Guard(() =>
                {
                    var f = _boot.OrbitPivot;
                    Check("pan probe, x128: D held east from home stops the focus on the world's edge (+800 chunk columns), and more D there moves nothing; the game untouched",
                        Math.Abs(f.x - _boot.FocusMaxX) < 0.05 && InWorld(f) && (_cam.transform.position - at).magnitude < 1e-3f && (f - focusAt).magnitude < 1e-3f && SameGame(st),
                        $"focus ({F(f.x)}, {F(f.z)}) after {held[0]:0.00} s, edge x {_boot.FocusMaxX:0.0}; camera moved {(_cam.transform.position - at).magnitude:0.0000} units on the extra D");
                    _report.pan.Add($"x128: D held {held[0]:0.00} s east stopped the focus on the world's edge: x {F(f.x)} (edge {_boot.FocusMaxX:0.0}), z {F(f.z)}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            if (_render && !Guard(() => Capture("pan-x128-edge", true, null), ExitCheckFailed)) yield break;
            yield return PressKey(Key.R);
            yield return Park();
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("pan probe, x128: R brings the view home: no pan, no turn, the camera exactly at the zoom pose",
                    _boot.PanOffset == Vector3.zero && _boot.ViewAtHome && _boot.OrbitIsReset && _cam.transform.position.Equals(_boot.ZoomPosePosition) &&
                    _boot.OrbitPivot.Equals(_boot.HomeFocus), PoseText());
                return true;
            }, ExitCheckFailed)) yield break;
            if (_render && !Guard(() => Capture("pan-x128-home", true, null), ExitCheckFailed)) yield break;
            yield return WheelTo(0, "pan probe, back in to x1 at home");
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("pan probe: back at x1 the view is the round-8 view again (the zoom pose, no pan, no turn)",
                    _boot.VisualStep == 0 && _boot.PanOffset == Vector3.zero && _boot.ViewAtHome && _boot.OrbitIsReset && _cam.transform.position.Equals(_boot.ZoomPosePosition), PoseText());
                return true;
            }, ExitCheckFailed)) yield break;
            _report.panProbe =
                $"x128: F centred the view on the unit; an order was committed and left waiting; W/A/S/D brought {coarseName} to the middle (the focus " +
                "then on its ground); Q, Q, Page Down, E and a middle-drag turned and tilted the view round it, which stayed at its pixel (a left press during " +
                "and after the drag clicked nothing); from that turned and tilted view W and D slid along the camera's own forward and right; the wheel in to " +
                "x64 and x32 and out to x128 kept the centre (home elsewhere); the order, selection, turn and movement left were untouched; there the hover lit " +
                $"the hex under the pointer and a click committed a route from the unit, which walked. x2, home: W/A/S/D brought {fineName} to the middle, E, " +
                "Page Up and a middle-drag turned round it, W and D slid from the turned view, the wheel to x1 and x4 kept it; the hover lit its hexagon and a " +
                "click committed a route there from the far unit, which walked; F then centred the view on the unit far away (the far ground sampled round " +
                "it). At x128 D held east stopped on the world's edge; R brought the view home exactly; back at x1 the round-8 view. " +
                $"Ground resampled {_boot.GroundResamples - resamples0} time(s), the last in {_boot.LastResampleMs:0.0} ms (one spot timing).";
        }

        // ------------------------------------------------------------------ round 15: the movement mode (turn-based / live)

        /// Round 15 (Amendment 2): one leg of an order as live mode walked it: the cells, the turn, and the marker seen walking it.
        [Serializable]
        private sealed class LiveLeg
        {
            public int turn, steps, spentTenths, samples, inBetween, distinct, pictures;
            public string from = "", stop = "", cells = "", frames = "";
            public bool arrived;
        }

        /// Round 15 (Amendment 2): what the mode probe did, leg by leg, in both modes.
        [Serializable]
        private sealed class ModeRecord
        {
            public string start = "", target = "", forecast = "", turnBasedStops = "", liveStops = "", switchTarget = "", switchForecast = "";
            public int turnBasedSpentTenths, liveSpentTenths, liveTurnsStarted, pauseFrames, switchSpentTenths;
            public bool sameRoute, pass;
            public List<LiveLeg> liveBack = new List<LiveLeg>();
            public List<LiveLeg> live = new List<LiveLeg>();
            public List<string> notes = new List<string>();
        }

        private static string Cells(IReadOnlyList<WalkCell> cells) => string.Join(" ", cells);

        /// Round 15: presses L and checks the switch itself: the mode flipped and named in the HUD, and nothing of the game changed
        /// in that frame (no step, no turn, no movement, the order untouched). Live mode may then walk on in a later frame.
        private IEnumerator SwitchMode(MoveMode want, string label)
        {
            var before = Triple();
            var order = _boot.OrderPath.ToList();
            int tier = _boot.TurnTier, allowance = _boot.TurnAllowanceTenths, arrived = _boot.OrdersArrived;
            bool animating = _boot.MarkerAnimating;
            float progress = _boot.AnimationProgress;
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.L));
            if (_manualPump) _pumpPending = true;
            yield return null; // the frame L is read: the switch (and, in live mode at a stop, its first turn) happens here
            if (_finished) yield break;
            var mid = Triple();
            bool sameFrame = mid == before && _boot.OrderPath.SequenceEqual(order);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            if (_manualPump) _pumpPending = true;
            yield return null;
            Guard(() =>
            {
                string hud = _boot.HelpText.text ?? "";
                bool walkingOn = want == MoveMode.Live && order.Count >= 2 && !animating;
                // In live mode with an order waiting at a stop, the next turn starts in the frame L is read (the end-turn key's own turn, checked
                // by the caller); otherwise the switch changes nothing at all.
                bool untouched = walkingOn || (sameFrame && Triple() == before && _boot.OrderPath.SequenceEqual(order) && _boot.TurnTier == tier &&
                                               _boot.TurnAllowanceTenths == allowance && _boot.OrdersArrived == arrived);
                Check($"{label}: L switched to {(want == MoveMode.Live ? "live" : "turn-based")} mode, named in the HUD; " +
                      (walkingOn ? "the order waiting at a stop walks on by itself (checked next)" : "the switch itself changed nothing: no step, no turn, no movement, the order untouched") +
                      (animating ? $"; the walk under way goes on (was {100 * progress:0}% of its leg)" : ""),
                    _boot.Mode == want && hud.Contains(BrickLive.Describe(want)) && untouched && (!animating || _boot.MarkerAnimating || _boot.AnimationProgress >= 1f),
                    $"before {Show(before)}, after {Show(Triple())}; order {order.Count} -> {_boot.OrderPath.Count}; mode {_boot.Mode}; animating {animating} -> {_boot.MarkerAnimating}");
                return true;
            }, ExitCheckFailed);
        }

        /// Round 15 (Amendment 2): watches live mode walk an order from the leg under way to its end: each turn live mode starts by
        /// itself is a new leg (the shadow walker takes the same end of turn); every frame the marker is sampled; in a render run
        /// each leg is pictured at a quarter, a half and three quarters. Counts the frames the unit stood still with the order left.
        private IEnumerator WatchLive(string frame, List<LiveLeg> legs, int[] pauses, float maxSeconds = 30f, string fLabel = null)
        {
            // Review fix (Codex 2): with fLabel, F is pressed halfway through the first leg: the view centres the marker as drawn
            // there (on its way), not the turn stop the walker already holds.
            int fState = fLabel != null ? 0 : 3;
            var step = _boot.LastOrderStep;
            LiveLeg leg = null;
            var samples = new List<Vector3>();
            IReadOnlyList<Vector3> legPoints = null;
            int taken = 0;
            var marks = new[] { 0.25f, 0.5f, 0.75f };
            void Open(OrderStep s)
            {
                leg = new LiveLeg
                {
                    turn = _boot.Turn, steps = s != null ? s.StepsWalked : 0, spentTenths = s != null ? s.SpentTenths : 0, arrived = s != null && s.Arrived,
                    from = s != null && s.Walked.Count > 0 ? s.Walked[0].ToString() : "", stop = s != null && s.Walked.Count > 0 ? s.Walked[s.Walked.Count - 1].ToString() : "",
                    cells = s != null ? Cells(s.Walked) : "",
                };
                samples.Clear();
                legPoints = _boot.AnimationPoints.ToList();
                taken = 0;
            }
            void Close()
            {
                if (leg == null) return;
                leg.samples = samples.Count;
                if (legPoints != null && legPoints.Count >= 2)
                {
                    Vector3 a = legPoints[0], b = legPoints[legPoints.Count - 1];
                    var between = samples.Where(q => (q - a).magnitude > 0.05f && (q - b).magnitude > 0.05f).ToList();
                    leg.inBetween = between.Count;
                    leg.distinct = between.Select(q => (Mathf.RoundToInt(q.x * 1000f), Mathf.RoundToInt(q.y * 1000f), Mathf.RoundToInt(q.z * 1000f))).Distinct().Count();
                }
                leg.pictures = taken;
                legs.Add(leg);
            }
            Open(step);
            float start = Time.realtimeSinceStartup;
            while ((_boot.HasOrder || _boot.MarkerAnimating) && Time.realtimeSinceStartup - start < maxSeconds && !_finished)
            {
                if (!ReferenceEquals(_boot.LastOrderStep, step))
                {
                    // A turn live mode started by itself: the same end of turn as the end-turn key, so the shadow takes one too.
                    Close();
                    step = _boot.LastOrderStep;
                    _shadow.AdvanceTurn(BrickScaleLadder.TimeTierAt(_boot.VisualStep));
                    Open(step);
                }
                if (fState == 0 && legs.Count == 0 && _boot.MarkerAnimating && _boot.AnimationProgress >= 0.5f)
                {
                    _keyboard.MakeCurrent();
                    InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.F));
                    if (_manualPump) _pumpPending = true;
                    fState = 1;
                }
                else if (fState == 1)
                {
                    InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
                    if (_manualPump) _pumpPending = true;
                    fState = 2;
                }
                else if (fState == 2)
                {
                    fState = 3;
                    var focus = _boot.OrbitPivot;
                    var pts = legPoints ?? new List<Vector3>();
                    float onPath = float.MaxValue;
                    for (int i = 0; i + 1 < pts.Count; i++)
                    {
                        var ab = pts[i + 1] - pts[i];
                        float tt = ab.sqrMagnitude > 0 ? Mathf.Clamp01(Vector3.Dot(focus - pts[i], ab) / ab.sqrMagnitude) : 0f;
                        onPath = Mathf.Min(onPath, (pts[i] + ab * tt - focus).magnitude);
                    }
                    var stopPoint = pts.Count > 0 ? pts[pts.Count - 1] : focus;
                    var fm = ScreenOf(focus);
                    Check($"{fLabel}: F halfway through a live leg centres the marker as drawn on its way (on the leg's path, not the turn stop the walker holds)",
                        onPath < 1e-3f * _boot.CellSize && (focus - stopPoint).magnitude > 0.25f * _boot.CellSize &&
                        (fm - new Vector2(_cam.pixelWidth * 0.5f, _cam.pixelHeight * 0.5f)).magnitude <= 0.5f && _boot.MarkerAnimating,
                        $"focus ({F(focus.x)}, {F(focus.y)}, {F(focus.z)}), {onPath:0.0000} units off the leg's path, {(focus - stopPoint).magnitude:0.000} from its stop; drawn at ({F(fm.x)}, {F(fm.y)})");
                }
                if (_boot.HasOrder && !_boot.MarkerAnimating) pauses[0]++;
                if (_boot.MarkerAnimating) samples.Add(_boot.MarkerPosition);
                if (_render && frame != null && taken < marks.Length && _boot.MarkerAnimating && _boot.AnimationProgress >= marks[taken])
                {
                    string label = $"{frame}-turn{_boot.Turn}-walk-{taken + 1}";
                    var pos = _boot.MarkerPosition;
                    if (!Guard(() => Capture(label, true, null), ExitCheckFailed)) yield break;
                    leg.frames += (leg.frames.Length > 0 ? "; " : "") + $"{label} at {100 * _boot.AnimationProgress:0}%, marker ({F(pos.x)}, {F(pos.y)}, {F(pos.z)})";
                    taken++;
                }
                yield return null;
            }
            Close();
        }

        /// Round 15 (Amendment 2): a click through the production path in live mode, then the whole order watched (WatchLive):
        /// the shadow walker is given the same order and the same turns.
        private IEnumerator ClickLive(WalkCell target, string label, string frame, List<LiveLeg> legs, int[] pauses, bool pressFMidway = false)
        {
            yield return PointAtDisplayed(target, $"{label}: pointing at {target}");
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check($"{label}: the preview goes to {target}", Nullable.Equals(_boot.HoverDestination, target) && _boot.HoverPlan != null && _boot.HoverPlan.To == target,
                    $"destination {Name(_boot.HoverDestination)}");
                return true;
            }, ExitCheckFailed)) yield break;
            var screen = _mouse.position.ReadValue();
            QueueMouse(screen, leftDown: true);
            yield return null;
            QueueMouse(screen);
            yield return null;
            if (_finished) yield break;
            _shadow.Issue(target);
            if (_boot.HasOrder)
                Check($"{label}: in live mode the HUD says the order walks on by itself (and how to cancel it)",
                    (_boot.HelpText.text ?? "").Contains("Live: it walks on by itself; Esc or right-click cancels it.") &&
                    (_boot.HelpText.text ?? "").Contains(BrickLive.Describe(MoveMode.Live)), Excerpt(_boot.HelpText.text ?? "", "ORDER"));
            yield return WatchLive(frame, legs, pauses, 30f, pressFMidway ? label : null);
        }

        /// Round 15 (Amendment 2: "the same multi-turn route walked in both modes ... Switch modes mid-route and back to manual"): run
        /// right after the three-turn probe, from home on a whole turn, at x4 a destination exactly three turns away: (1) turn-based:
        /// one click and two end-turn presses, three stops, arrived once; (2) live: back home with one click and no end-turn press (at x2, where home
        /// is a click's own landing); (3) live: the SAME route again, one click, no end-turn press, through the same stops, arrived once, the
        /// walk never pausing; (4) a new three-turn order, turn-based to its first stop, switched to live there (the next turn starts
        /// by itself: the end-turn key's own, nothing more), switched back to turn-based in the middle of that leg (the walk finishes its leg and
        /// waits), then one end-turn press to arrive, exactly once; (5) live home again, then turn-based and a whole turn, so the probes after
        /// this one start as they did before it. Position, route progress and movement are as the shadow walker says at every step;
        /// no switch refills anything.
        private IEnumerator ModeProbe()
        {
            _step = "mode";
            var rec = _report.modeRecord;
            yield return Park();
            if (_finished) yield break;
            var home = _boot.MarkerCell;
            int cutBefore = _boot.CutawayLayer;
            if (!Guard(() => { Check("mode probe: the movement mode starts turn-based (the default)", _boot.Mode == MoveMode.TurnBased && (_boot.HelpText.text ?? "").Contains(BrickLive.Describe(MoveMode.TurnBased)), _boot.Mode.ToString()); return true; }, ExitCheckFailed)) yield break;
            if (cutBefore != BrickWalkPicking.NoCut)
            {
                yield return CutTo(BrickWalkPicking.NoCut, "mode probe: every floor shown");
                if (_finished) yield break;
            }
            if (_boot.HasOrder || _boot.RemainingTenths != _boot.TurnAllowanceTenths)
            {
                if (_boot.HasOrder) { yield return EscCancel("mode probe: no order left from before"); if (_finished) yield break; }
                yield return EndTurnStep(940, "mode probe: a whole turn first");
                if (_finished) yield break;
            }
            yield return WheelTo(2, "mode probe, out to x4");
            if (_finished) yield break;
            if (!_boot.OrbitIsReset || !_boot.ViewAtHome) { yield return PressKey(Key.R); yield return Park(); }
            if (_finished) yield break;
            var start = _boot.MarkerCell;
            var choice = ThreeTurnDestination(out string why);
            if (!Guard(() => { Check("mode probe, x4: a destination exactly three turns away, its stops on screen", choice.HasValue, why); return true; }, ExitCheckFailed) || !choice.HasValue) yield break;
            var target = choice.Value.cell;
            var forecast = choice.Value.forecast;
            rec.start = start.ToString();
            rec.target = target.ToString();
            rec.forecast = forecast.ToString();
            rec.notes.Add($"choice: {why}");

            // (1) Turn-based: one click, two end-turn presses.
            _step = "mode-turn-based";
            yield return PointAtDisplayed(target, $"mode probe, x4: pointing at {target}");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            var tbPath = _boot.HoverPlan != null ? _boot.HoverPlan.Path.ToList() : new List<WalkCell>();
            int arrived0 = _boot.OrdersArrived, turn0 = _boot.Turn, spent0 = _boot.SpentTenths;
            var tbStops = new List<string>();
            var click = new AttemptState { Index = 941, Target = target, View = "mode probe, x4, turn-based", Frame = "mode-turn-x4", ExpectArrive = false };
            yield return ClickAndWatch(click);
            if (_finished || !Guard(() => CheckAttempt(click), ExitCheckFailed)) yield break;
            tbStops.Add(_boot.MarkerCell.ToString());
            yield return NoAutoAdvance("mode probe, turn-based: the order waits at stop 1", 1.0f);
            if (_finished) yield break;
            yield return EndTurnStep(942, "mode probe, x4, turn-based", "mode-turn-x4");
            if (_finished) yield break;
            tbStops.Add(_boot.MarkerCell.ToString());
            yield return NoAutoAdvance("mode probe, turn-based: the order waits at stop 2", 1.0f);
            if (_finished) yield break;
            yield return EndTurnStep(943, "mode probe, x4, turn-based", "mode-turn-x4");
            if (_finished) yield break;
            tbStops.Add(_boot.MarkerCell.ToString());
            rec.turnBasedStops = string.Join(" ", tbStops);
            rec.turnBasedSpentTenths = _boot.SpentTenths - spent0;
            if (!Guard(() =>
            {
                Check("mode probe, turn-based: one click and two " + EK + " presses walked the three stops and arrived once (" + EK + " started each turn)",
                    _boot.MarkerCell == target && !_boot.HasOrder && _boot.OrdersArrived == arrived0 + 1 && _boot.Turn == turn0 + 2 &&
                    tbStops.SequenceEqual(forecast.Stops.Select(st => st.Cell.ToString())),
                    $"stops {rec.turnBasedStops}; forecast {forecast}; {GameText()}");
                ShadowMatches("mode probe, turn-based, arrived");
                return true;
            }, ExitCheckFailed)) yield break;

            // (2) Live: back to the start, one click, no end-turn press (at x2, where the start is a click's own landing).
            _step = "mode-live-back";
            yield return EndTurnStep(944, "mode probe, x4: a whole turn");
            if (_finished) yield break;
            yield return SwitchMode(MoveMode.Live, "mode probe: to live with no order");
            if (_finished) yield break;
            yield return ZoomStep(1f, ScaleLevel.Scale1, "mode probe: wheel up, in to x2");
            if (_finished) yield break;
            int arrived1 = _boot.OrdersArrived, turn1 = _boot.Turn, live1 = _boot.LiveTurns;
            var pauses = new int[1];
            yield return ClickLive(start, "mode probe, live, back to the start", "mode-live-back-x2", rec.liveBack, pauses);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("mode probe, live: one click and no " + EK + " press walked the unit back to the start through its turn stops, and the order arrived once",
                    _boot.MarkerCell == start && !_boot.HasOrder && _boot.OrdersArrived == arrived1 + 1 && rec.liveBack.Count >= 1 &&
                    _boot.Turn - turn1 == rec.liveBack.Count - 1 && _boot.LiveTurns - live1 == rec.liveBack.Count - 1 && rec.liveBack.All(l => l.steps > 0),
                    $"{rec.liveBack.Count} legs: {string.Join(" | ", rec.liveBack.Select(l => $"turn {l.turn}: {l.from} -> {l.stop}, {l.steps} steps"))}; {GameText()}");
                ShadowMatches("mode probe, live, back at the start");
                return true;
            }, ExitCheckFailed)) yield break;

            // (3) Live: the SAME route again, from the same start on a whole turn, at x4.
            _step = "mode-live";
            yield return EndTurnStep(945, "mode probe, x2: a whole turn (" + EK + " works in live mode too)");
            if (_finished) yield break;
            yield return ZoomStep(-1f, ScaleLevel.Scale2, "mode probe: wheel down, out to x4");
            if (_finished) yield break;
            yield return PointAtDisplayed(target, $"mode probe, live: pointing at {target} again");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            var livePath = _boot.HoverPlan != null ? _boot.HoverPlan.Path.ToList() : new List<WalkCell>();
            int arrived2 = _boot.OrdersArrived, turn2 = _boot.Turn, spent2 = _boot.SpentTenths, live2 = _boot.LiveTurns;
            pauses[0] = 0;
            yield return ClickLive(target, "mode probe, live, the same route", "mode-live-x4", rec.live, pauses);
            if (_finished) yield break;
            rec.liveStops = string.Join(" ", rec.live.Select(l => l.stop));
            rec.liveSpentTenths = _boot.SpentTenths - spent2;
            rec.liveTurnsStarted = _boot.LiveTurns - live2;
            rec.pauseFrames = pauses[0];
            rec.sameRoute = livePath.SequenceEqual(tbPath) && rec.liveStops == rec.turnBasedStops && rec.liveSpentTenths == rec.turnBasedSpentTenths;
            if (!Guard(() =>
            {
                Check("mode probe, live: the same route as turn-based (same path, same three stops, same movement spent), walked with one click and no " + EK + " press",
                    rec.sameRoute && rec.live.Count == 3, $"path {Cells(livePath)} vs {Cells(tbPath)}; stops {rec.liveStops} vs {rec.turnBasedStops}; " +
                    $"spent {BrickTerrainCosts.Format(rec.liveSpentTenths)} vs {BrickTerrainCosts.Format(rec.turnBasedSpentTenths)}");
                Check("mode probe, live: it walked straight through the turn stops: each of the two stops started the next turn by itself in the frame the walk " +
                      "reached it (no frame standing still with the order left), and the order arrived exactly once, on the last leg",
                    rec.pauseFrames == 0 && rec.liveTurnsStarted == 2 && _boot.Turn == turn2 + 2 && _boot.OrdersArrived == arrived2 + 1 && !_boot.HasOrder &&
                    _boot.MarkerCell == target && rec.live.Count == 3 && rec.live.Take(2).All(l => !l.arrived) && rec.live[2].arrived,
                    $"pause frames {rec.pauseFrames}; turns started by live mode {rec.liveTurnsStarted}; turn {turn2} -> {_boot.Turn}; arrived {arrived2} -> {_boot.OrdersArrived}");
                Check("mode probe, live: every leg was seen walking (at least three in-between frames at distinct places)" + (_render ? ", and pictured three times" : ""),
                    rec.live.Count == 3 && rec.live.All(l => l.steps > 0 && l.distinct >= 3 && (!_render || l.pictures == 3)),
                    string.Join(" | ", rec.live.Select(l => $"turn {l.turn}: {l.steps} steps, {l.samples} samples, {l.distinct} distinct in between, {l.pictures} pictures")));
                ShadowMatches("mode probe, live, arrived");
                return true;
            }, ExitCheckFailed)) yield break;

            // (3b) Live: a right-click cancels a live order in the middle of its first leg: the leg finishes where the walker already
            // stands (no jump), no turn starts by itself after it, nothing is refunded or spent.
            _step = "mode-live-cancel";
            yield return EndTurnStep(950, "mode probe, x4: a whole turn before the live cancel");
            if (_finished) yield break;
            yield return PressKey(Key.F);
            yield return Park();
            if (_finished) yield break;
            var choiceC = ThreeTurnDestination(out string whyC);
            if (!Guard(() => { Check("mode probe, x4: a destination three turns away to cancel live", choiceC.HasValue, whyC); return true; }, ExitCheckFailed) || !choiceC.HasValue) yield break;
            yield return PointAtDisplayed(choiceC.Value.cell, $"mode probe, live cancel: pointing at {choiceC.Value.cell}");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            {
                int cancelled0 = _boot.OrdersCancelled, arrivedC = _boot.OrdersArrived, turnC = _boot.Turn;
                var screen = _mouse.position.ReadValue();
                QueueMouse(screen, leftDown: true);
                yield return null;
                QueueMouse(screen);
                yield return null;
                if (_finished) yield break;
                _shadow.Issue(choiceC.Value.cell);
                float untilC = Time.realtimeSinceStartup + 3f;
                while (_boot.MarkerAnimating && _boot.AnimationProgress < 0.3f && Time.realtimeSinceStartup < untilC && !_finished) yield return null;
                var atCancel = Triple();
                var markerAt = _boot.MarkerPosition;
                QueueMouseState(_mouse.position.ReadValue(), right: true);
                yield return null;
                QueueMouseState(_mouse.position.ReadValue());
                yield return null;
                if (_finished) yield break;
                bool shadowCancelled = _shadow.CancelOrder();
                bool walkingOn = _boot.MarkerAnimating && (_boot.MarkerPosition - markerAt).magnitude < 2f * _boot.CellSize;
                untilC = Time.realtimeSinceStartup + 4f;
                while (_boot.MarkerAnimating && Time.realtimeSinceStartup < untilC && !_finished) yield return null;
                yield return NoAutoAdvance("mode probe, live: after the cancel no turn starts by itself", 1.0f);
                if (_finished) yield break;
                if (!Guard(() =>
                {
                    Check("mode probe, live: a right-click in the middle of the first leg cancelled the order: the leg finished where the walker stood (no jump), " +
                          "no order left, no turn started by itself, nothing refunded or spent",
                        shadowCancelled && !_boot.HasOrder && _boot.OrdersCancelled == cancelled0 + 1 && _boot.OrdersArrived == arrivedC && Triple() == atCancel &&
                        _boot.Turn == turnC && walkingOn && _boot.Mode == MoveMode.Live,
                        $"at the cancel {Show(atCancel)}, after {Show(Triple())}; cancelled {cancelled0} -> {_boot.OrdersCancelled}; walking on after the click {walkingOn}");
                    ShadowMatches("mode probe, live, cancelled");
                    rec.notes.Add($"live cancel: right-click mid-leg 1 to {choiceC.Value.cell}: stopped on {_boot.MarkerCell}, turn {_boot.Turn}, cancelled {_boot.OrdersCancelled}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }

            // (4) Switches mid-route: turn-based to stop 1, live from there, turn-based again mid-leg, the end-turn key to arrive.
            _step = "mode-switch";
            yield return SwitchMode(MoveMode.TurnBased, "mode probe: back to turn-based with no order");
            if (_finished) yield break;
            yield return EndTurnStep(946, "mode probe, x4: a whole turn");
            if (_finished) yield break;
            yield return PressKey(Key.F); // the unit in the middle of the view, so a three-turn destination round it is on screen
            yield return Park();
            if (_finished) yield break;
            var choice2 = ThreeTurnDestination(out string why2);
            if (!Guard(() => { Check("mode probe, x4: a second destination exactly three turns away for the switches", choice2.HasValue, why2); return true; }, ExitCheckFailed) || !choice2.HasValue) yield break;
            var target2 = choice2.Value.cell;
            rec.switchTarget = target2.ToString();
            rec.switchForecast = choice2.Value.forecast.ToString();
            yield return PointAtDisplayed(target2, $"mode probe, switches: pointing at {target2}");
            if (_finished || !Guard(() => true, ExitCheckFailed)) yield break;
            var plan2 = _boot.HoverPlan;
            int arrived3 = _boot.OrdersArrived, turn3 = _boot.Turn, spent3 = _boot.SpentTenths;
            var click2 = new AttemptState { Index = 947, Target = target2, View = "mode probe, x4, switches", Frame = "mode-switch-x4", ExpectArrive = false };
            yield return ClickAndWatch(click2);
            if (_finished || !Guard(() => CheckAttempt(click2), ExitCheckFailed)) yield break;
            yield return NoAutoAdvance("mode probe, switches: turn-based, the order waits at stop 1", 1.0f);
            if (_finished) yield break;
            yield return PressKey(Key.F); // the unit in the middle, so the next leg is walked in view (a view: nothing else changes)
            yield return Park();
            if (_finished) yield break;
            // At stop 1: L to live. The next turn starts by itself, the end-turn key's own: one turn, that tier's movement, the next leg walked.
            var atStop1 = Triple();
            var order1 = _boot.OrderPath.ToList();
            yield return SwitchMode(MoveMode.Live, "mode probe, switches: at stop 1, to live");
            if (_finished) yield break;
            var expect = _shadow.AdvanceTurn(BrickScaleLadder.TimeTierAt(_boot.VisualStep));
            if (!Guard(() =>
            {
                var now = Triple();
                int allowance = BrickScaleLadder.TurnAllowanceTenths(BrickScaleLadder.TimeTierAt(_boot.VisualStep));
                Check("mode probe, switches: at stop 1 the switch to live started exactly one turn by itself (" + EK + "'s own: that tier's movement, nothing more), and the " +
                      "next leg walked on from stop 1: no teleport, no second charge, no refill",
                    now.turn == atStop1.turn + 1 && now.spent == atStop1.spent + expect.SpentTenths && now.remaining == allowance - expect.SpentTenths &&
                    expect.StepsWalked > 0 && _boot.MarkerAnimating && _boot.AnimationPoints.Count > 0 &&
                    (_boot.AnimationPoints[0] - _boot.MarkerPoint(atStop1.pos)).magnitude < 1e-3f && order1.Count >= 2,
                    $"at stop 1 {Show(atStop1)}; now {Show(now)}; the leg {expect}; marker {Vec(_boot.MarkerPosition)}");
                ShadowMatches("mode probe, switches: live from stop 1");
                return true;
            }, ExitCheckFailed)) yield break;
            // In the middle of that leg: L back to turn-based. The walk finishes its leg; then the order waits.
            float until = Time.realtimeSinceStartup + 3f;
            while (_boot.MarkerAnimating && _boot.AnimationProgress < 0.35f && Time.realtimeSinceStartup < until && !_finished) yield return null;
            if (_render && !Guard(() => Capture("mode-switch-x4-live-leg2", true, null), ExitCheckFailed)) yield break;
            var midLeg = Triple();
            float midProgress = _boot.AnimationProgress;
            var midMarker = _boot.MarkerPosition;
            yield return SwitchMode(MoveMode.TurnBased, "mode probe, switches: mid-leg, back to turn-based");
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("mode probe, switches: mid-leg, the switch back to turn-based changed nothing: the walk goes on from where the marker was (no jump), the walker as it was",
                    Triple() == midLeg && _boot.MarkerAnimating && _boot.AnimationProgress > midProgress && (_boot.MarkerPosition - midMarker).magnitude < 2f * _boot.CellSize,
                    $"mid-leg {Show(midLeg)} at {100 * midProgress:0}%; now {Show(Triple())} at {100 * _boot.AnimationProgress:0}%; marker {Vec(midMarker)} -> {Vec(_boot.MarkerPosition)}");
                return true;
            }, ExitCheckFailed)) yield break;
            until = Time.realtimeSinceStartup + 4f;
            while (_boot.MarkerAnimating && Time.realtimeSinceStartup < until && !_finished) yield return null;
            yield return NoAutoAdvance("mode probe, switches: back in turn-based mode the order waits at stop 2 (no turn starts by itself)", 1.2f);
            if (_finished) yield break;
            yield return EndTurnStep(948, "mode probe, x4, switches", "mode-switch-x4");
            if (_finished) yield break;
            rec.switchSpentTenths = _boot.SpentTenths - spent3;
            if (!Guard(() =>
            {
                Check("mode probe, switches: then one " + EK + " press walked the last leg and the order arrived exactly once; the movement spent is the route's cost, " +
                      "two turns passed (one started by live mode, one by " + EK + ")",
                    _boot.MarkerCell == target2 && !_boot.HasOrder && _boot.OrdersArrived == arrived3 + 1 && _boot.Turn == turn3 + 2 &&
                    plan2 != null && rec.switchSpentTenths == plan2.CostTenths,
                    $"{GameText()}; spent {BrickTerrainCosts.Format(rec.switchSpentTenths)} of the route's {(plan2 != null ? BrickTerrainCosts.Format(plan2.CostTenths) : "?")}");
                ShadowMatches("mode probe, switches, arrived");
                return true;
            }, ExitCheckFailed)) yield break;

            // (5) Home again, live (one click), then turn-based and a whole turn: the probes after this one start as before it.
            _step = "mode-home";
            yield return PressKey(Key.R);
            yield return Park();
            yield return ZoomStep(1f, ScaleLevel.Scale1, "mode probe: wheel up, in to x2");
            if (_finished) yield break;
            yield return SwitchMode(MoveMode.Live, "mode probe: to live, to walk home");
            if (_finished) yield break;
            var homeLegs = new List<LiveLeg>();
            int arrived4 = _boot.OrdersArrived;
            pauses[0] = 0;
            yield return ClickLive(home, "mode probe, live, home again", null, homeLegs, pauses, pressFMidway: true);
            if (_finished) yield break;
            yield return PressKey(Key.R);
            yield return Park();
            yield return SwitchMode(MoveMode.TurnBased, "mode probe: back to turn-based (the default) at home");
            if (_finished) yield break;
            yield return EndTurnStep(949, "mode probe, x2: a whole turn for the next probe");
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check($"mode probe: home again on {home} (live, {homeLegs.Count} legs, arrived once), turn-based, no order, a whole turn at time tier 0",
                    _boot.MarkerCell == home && !_boot.HasOrder && _boot.OrdersArrived == arrived4 + 1 && _boot.Mode == MoveMode.TurnBased &&
                    _boot.RemainingTenths == _boot.TurnAllowanceTenths && _boot.TurnTier == 0, $"{Show(Triple())}; mode {_boot.Mode}");
                ShadowMatches("mode probe, home again");
                return true;
            }, ExitCheckFailed)) yield break;
            yield return Park();
            yield return ZoomStep(1f, ScaleLevel.Scale0, "mode probe: wheel up, back in to x1");
            if (_finished) yield break;
            if (cutBefore != BrickWalkPicking.NoCut)
            {
                yield return CutTo(cutBefore, "mode probe: the cut as it was");
                if (_finished) yield break;
            }
            rec.pass = true;
            _report.modeProbe =
                $"x4, from {rec.start} to {rec.target} (three turns: {rec.forecast}). Turn-based: one click and two {EK} presses, stops {rec.turnBasedStops}, arrived once. " +
                $"Live: back to the start at x2 with one click and no {EK} press ({rec.liveBack.Count} legs); then the same route at x4 with one click and no {EK} press: stops " +
                $"{rec.liveStops}, the same path and movement ({BrickTerrainCosts.Format(rec.liveSpentTenths)}), {rec.liveTurnsStarted} turns started by live mode, " +
                $"{rec.pauseFrames} frames standing still with the order left, arrived once. Switches: to {rec.switchTarget}, turn-based to stop 1, live from there " +
                "(one turn by itself, " + EK + "'s own), turn-based again mid-leg (the walk finished its leg, then waited 1.2 s), one " + EK + " press to arrive, exactly once; " +
                $"spent {BrickTerrainCosts.Format(rec.switchSpentTenths)}, the route's cost. A right-click mid-leg cancelled a live order cleanly. Home again live ({homeLegs.Count} legs), then turn-based and a whole turn. " +
                "The shadow walker agreed at every step.";
        }

        private IEnumerator TurnReset(WalkPlan lastPlan, int refusals)
        {
            var before = Triple();
            yield return PressKey(Key.R);
            if (_finished) yield break;
            yield return Park();
            if (_finished) yield break;
            Guard(() =>
            {
                CheckTurn("key R (reset)", before, 0, 0, lastPlan, refusals);
                Check("key R: the camera is exactly at the zoom pose again (at Scale0, the round-8 fixed view), bit for bit",
                    _boot.OrbitIsReset && _cam.transform.position.Equals(_boot.ZoomPosePosition) && _cam.transform.rotation.Equals(_boot.ZoomPoseRotation),
                    PoseText());
                return true;
            }, ExitCheckFailed);
        }

        /// A2: a turn is a view. It moves the camera round the pivot and nothing else: no step, no spend, no click.
        private bool CheckTurn(string label, WalkerState before, double expectYaw, double expectTilt,
                               WalkPlan lastPlan, int refusals)
        {
            var after = Triple();
            bool unchanged = before == after;
            _report.viewChanges.Add(new ViewRecord
            {
                key = "turn: " + label, cutBefore = _boot.CutawayLayer, cutAfter = _boot.CutawayLayer, before = Show(before), after = Show(after), unchanged = unchanged,
            });
            double wantYaw = BrickOrbit.Wrap(expectYaw);
            double wantTilt = BrickOrbit.ClampTilt(expectTilt, ZoomPoseElevationDeg(), ZoomPoseLookPitchDeg());
            Check($"turn, {label}: turned to {F((float)wantYaw)} degrees and tilted {F((float)wantTilt)} (after the clamp)",
                Math.Abs(_boot.OrbitYawDeg - wantYaw) < 1e-3 && Math.Abs(_boot.OrbitTiltDeg - wantTilt) < 1e-3,
                $"yaw {F((float)_boot.OrbitYawDeg)}, tilt {F((float)_boot.OrbitTiltDeg)}");
            Check($"turn, {label}: the camera is at the zoom pose turned by exactly that", PoseMatchesOrbit(out string pose), pose);
            Check($"turn, {label}: a view change moved and spent nothing: position, spent and steps unchanged (A2)", unchanged,
                $"before {Show(before)}, after {Show(after)}");
            Check($"turn, {label}: nothing was clicked: the last move and the refusal count are unchanged",
                ReferenceEquals(_boot.LastPlan, lastPlan) && _boot.Refusals == refusals, $"refusals {_boot.Refusals}");
            double elevation = CameraElevationDeg();
            Check($"turn, {label}: the camera's elevation over the board centre stays within {BrickOrbit.MinElevationDeg}..{BrickOrbit.MaxElevationDeg} degrees",
                elevation >= BrickOrbit.MinElevationDeg - 1e-2 && elevation <= BrickOrbit.MaxElevationDeg + 1e-2, F((float)elevation));
            double look = CameraLookPitchDeg();
            Check($"turn, {label}: the camera looks down at most {BrickOrbit.MaxLookPitchDeg} degrees, never past straight down",
                look <= BrickOrbit.MaxLookPitchDeg + 1e-2, F((float)look));
            return true;
        }

        /// Round 9 review: a zoom step while turned keeps the turn and the tilt asked for. The camera shows that tilt
        /// within this zoom pose's clamps, so it never looks past straight down and still faces the board centre.
        private bool CheckTurnedZoom(string label, double yaw, double askedTilt, WalkPlan lastPlan, int refusals)
        {
            double want = BrickOrbit.ClampTilt(askedTilt, ZoomPoseElevationDeg(), ZoomPoseLookPitchDeg());
            Check($"{label}: the turn ({F((float)yaw)}) and the tilt asked for ({F((float)askedTilt)}) are kept; the camera shows the tilt within this zoom's clamps ({F((float)want)})",
                _boot.OrbitYawDeg == yaw && _boot.OrbitAskedTiltDeg == askedTilt && Math.Abs(_boot.OrbitTiltDeg - want) < 1e-3,
                $"yaw {F((float)_boot.OrbitYawDeg)}, asked {F((float)_boot.OrbitAskedTiltDeg)}, shown {F((float)_boot.OrbitTiltDeg)}");
            var forward = _cam.transform.forward;
            var toPivot = _boot.OrbitPivot - _cam.transform.position;
            double look = CameraLookPitchDeg(), elevation = CameraElevationDeg();
            Check($"{label}: the camera looks down at most {BrickOrbit.MaxLookPitchDeg} degrees, never past straight down, still faces the board centre, and its elevation stays within {BrickOrbit.MinElevationDeg}..{BrickOrbit.MaxElevationDeg}",
                look <= BrickOrbit.MaxLookPitchDeg + 1e-2 && forward.x * toPivot.x + forward.z * toPivot.z > 0f &&
                elevation >= BrickOrbit.MinElevationDeg - 1e-2 && elevation <= BrickOrbit.MaxElevationDeg + 1e-2,
                $"looks down {F((float)look)}, elevation {F((float)elevation)}; {PoseText()}");
            Check($"{label}: nothing was clicked: the last move and the refusal count are unchanged",
                ReferenceEquals(_boot.LastPlan, lastPlan) && _boot.Refusals == refusals, $"refusals {_boot.Refusals}");
            return true;
        }

        /// Where the camera should be: the zoom pose, turned round the pivot by the orbit (exactly the zoom pose when
        /// nothing is turned).
        private bool PoseMatchesOrbit(out string detail)
        {
            var t = _cam.transform;
            if (_boot.OrbitIsReset)
            {
                bool exact = t.position.Equals(_boot.ZoomPosePosition) && t.rotation.Equals(_boot.ZoomPoseRotation);
                detail = "no turn; " + PoseText();
                return exact;
            }
            var q = Quaternion.AngleAxis((float)_boot.OrbitYawDeg, Vector3.up) * Quaternion.AngleAxis((float)_boot.OrbitTiltDeg, Vector3.right);
            var pos = _boot.OrbitPivot + q * (_boot.ZoomPosePosition - _boot.OrbitPivot);
            var rot = q * _boot.ZoomPoseRotation;
            float dp = (t.position - pos).magnitude, da = Quaternion.Angle(t.rotation, rot);
            detail = $"{PoseText()}; off by {dp:0.000000} units and {da:0.0000} degrees";
            return dp < 1e-4f && da < 1e-2f;
        }

        private double ZoomPoseElevationDeg()
        {
            var o = _boot.ZoomPosePosition - _boot.OrbitPivot;
            return BrickOrbit.ElevationDeg(o.x, o.y, o.z);
        }

        /// The top of the highest cube in the cube column straight under a point (0 if none).
        private int TopUnder(float x, float z)
        {
            for (int y = _boot.Terrain.MaxY; y >= 0; y--)
                if (_boot.Terrain.IsSolid(Mathf.FloorToInt(x), y, Mathf.FloorToInt(z))) return y + 1;
            return 0;
        }

        private double CameraElevationDeg()
        {
            var o = _cam.transform.position - _boot.OrbitPivot;
            return BrickOrbit.ElevationDeg(o.x, o.y, o.z);
        }

        /// How far down a view looks, read from its forward vector (not from the player's own Euler reading).
        private double ZoomPoseLookPitchDeg() => LookPitchDeg(_boot.ZoomPoseRotation * Vector3.forward);
        private double CameraLookPitchDeg() => LookPitchDeg(_cam.transform.forward);
        private static double LookPitchDeg(Vector3 forward) => Math.Asin(Math.Max(-1.0, Math.Min(1.0, -(double)forward.y))) * 180.0 / Math.PI;

        private string PoseText()
        {
            var t = _cam.transform;
            var e = t.rotation.eulerAngles;
            return $"camera ({F(t.position.x)}, {F(t.position.y)}, {F(t.position.z)}) rotation ({F(e.x)}, {F(e.y)}, {F(e.z)}); " +
                   $"zoom {_boot.ZoomLevel}, turn {F((float)_boot.OrbitYawDeg)}, tilt {F((float)_boot.OrbitTiltDeg)} (asked {F((float)_boot.OrbitAskedTiltDeg)})";
        }

        // ------------------------------------------------------------------ rendering

        private sealed class SampleSpec
        {
            public string What;
            public string Expected;
            public Vector3 World;
        }

        private List<SampleSpec> OverviewSamples() => new List<SampleSpec>
        {
            new SampleSpec { What = "the marker on [1,0] f2, top face", Expected = "purple",
                             World = BrickChunkBootstrap.CellCentreWorld(BrickChunkBootstrap.MarkerStart, BrickChunkBootstrap.MarkerLift + BrickChunkBootstrap.MarkerHeight) },
        };

        private List<SampleSpec> HoverSamples(WalkCell cell, Vector3 aim) => new List<SampleSpec>
        {
            new SampleSpec { What = $"hovered {cell}: its floor at the pointer, no longer painted (round 13)",
                             Expected = "dark|red|purple|orange|white|grey|green|blue|clay|sand|other", World = aim },
        };

        /// The marker's top, where it is drawn; above the cutaway it is hidden and there is nothing of it to sample.
        private List<SampleSpec> AttemptSamples(AttemptState a)
        {
            var samples = new List<SampleSpec>();
            if (_boot.MarkerRenderer.enabled)
                samples.Add(new SampleSpec
                {
                    What = $"the marker on {_boot.MarkerCell}, top face", Expected = _boot.RefusalFlashActive ? "red" : "purple",
                    World = BrickChunkBootstrap.CellCentreWorld(_boot.MarkerCell, BrickChunkBootstrap.MarkerLift + BrickChunkBootstrap.MarkerHeight),
                });
            return samples;
        }

        private const float KeyBlack = 0.03f;   // max channel (sRGB 0..1) below which a pixel is the scan's black background
        private const float LineChange = 0.04f; // RGB distance by which a grid-line pixel must change with the grid switched off
        // A grid-line pixel is dark grey or darker. Seen from above the lit line material reads about 0.10-0.15; seen at a
        // grazing angle (round 9's 30-degree turned view) it reads up to about 0.30. Round 8 used 0.30; round 9 relaxed it
        // to 0.40. That alone does not tell a line from terrain: some shaded terrain is darker than 0.40 (a timber side
        // reads about 0.29). The toggle is the proof: the pixel must also change when the grid is switched off.
        private const float LineDark = 0.40f;
        private const int ScanStride = 2;
        // The missing-geometry check needs enough sampled pixels inside the cubes to mean something: a scan that met no
        // cube would pass with nothing to fail on. Round 8 asked for more than 10000, which its close views all had.
        // Round 9's far frame (Scale2, turned) shows the whole board small and has 5641, with none of them background,
        // so the floor is now 2000, still far from an empty scan. The counts are reported for every frame.
        private const int MinInsideSamples = 2000;
        // Each cube and block is its own mesh, so where several meet the rasteriser can leave one pixel uncovered (its
        // rounding differs per mesh): round 10's pass 6 saw one such pixel in 200906, at a corner with terrain drawn in
        // all eight pixels round it, and the saved frame of the same view drew that pixel. A background pixel with no
        // background next to it is counted as such a crack and reported, not judged as missing geometry; a patch of two
        // or more pixels is judged, and more than this many lone cracks in one frame fails as well.
        private const int MaxLoneCracks = 8;

        /// Scene scans, on three extra renders of the same view with a black background in place of the sky (the saved
        /// frame keeps the sky): with the lines, without them, and with the terrain hidden too.
        ///  (1) Missing geometry, against what is drawn at the scale (the fine cubes, or the scale's blocks). A pixel is
        ///      inside the drawn terrain when its ray, and the rays ScanStride pixels away each way, meet it (the pure
        ///      raycast, same cutaway); none of those may show the black background. So that the scan provably can tell,
        ///      with the terrain hidden those same pixels must show the background (round 10: the bigger board fills the
        ///      near view, so there may be no sky in it); where sky is in view, pixels clear of the terrain must show it.
        ///      A lone background pixel inside, with terrain in all eight pixels round it, is a crack where meshes meet
        ///      (see MaxLoneCracks): counted and reported, not judged.
        ///  (2) Lines. Points along every drawn line: the styled fine outlines (a quarter of the line's width in from its
        ///      centre towards its own cell, as round 8), the black hexagons of a coarse scale and the teal lines of the
        ///      scale below (on their centre lines). Where the raycast says the camera sees such a point (and it is not
        ///      under the marker), a pixel within two of it must change when the lines are switched off; the fine and the
        ///      black lines must also be dark.
        private void ScanScene(RenderTexture rt, FrameRecord frame)
        {
            float p = _boot.CellSize;
            int cut = _boot.CutawayLayer;
            var scale = _boot.TerrainScale;
            var mesh = scale == BrickScale.Fine ? null : _boot.MeshOf(scale, cut);
            var terrain = _boot.World.DetailTerrain; // round 14: the board's cubes and the ring's (one mesh), as drawn at x1
            // What is drawn: the fine cubes (round 8's ray) at Scale0, the scale's terrain triangles (front faces) otherwise.
            bool Drawn(Ray ray, out double t)
            {
                if (mesh == null)
                {
                    bool any = terrain.Raycast(ray.origin.x / p, ray.origin.y / p, ray.origin.z / p, ray.direction.x, ray.direction.y, ray.direction.z, cut, out var h);
                    t = h.T;
                    return any;
                }
                return mesh.PickTriangle(ray.origin.x / p, ray.origin.y / p, ray.origin.z / p, ray.direction.x, ray.direction.y, ray.direction.z, out t) >= 0;
            }
            var flags = _cam.clearFlags;
            var sky = _cam.backgroundColor;
            var lines = new Renderer[] { _boot.GridLevelRenderer, _boot.GridStepRenderer, _boot.GridLedgeRenderer, _boot.BelowLinesRenderer, _boot.CellLinesRenderer };
            var extras = new Renderer[] { _boot.HoverHexRenderer, _boot.NeighbourHexRenderer, _boot.RefusedHexRenderer, _boot.CubeHighlightRenderer, _boot.PathLineRenderer,
                                          _boot.PathLaterLineRenderer, _boot.OrderLineRenderer };
            // Round 14: this scan judges the detail region as drawn (the board's cubes and the ring's mesh at x1; the scale's meshes,
            // over both, at x2 and x4) against its own ray model; the far ground beyond, which the model does not hold, is hidden for its
            // three renders (the normal captures show it; the world tests cover it).
            var world = new Renderer[] { _boot.FarGroundRenderer }.Where(r => r != null && r.enabled).ToList();
            var terrainOn = (scale == BrickScale.Fine
                ? _boot.Terrain.SortedCubes().Select(c => { _boot.TryGetCubeRenderer(c, out var r); return r; }).Append(_boot.RingCubesRenderer)
                : _boot.TerrainMeshRenderers.Values.Cast<Renderer>()).Where(r => r.enabled).ToList();
            var linesWasOn = lines.Select(r => r.enabled).ToArray();
            var extrasWasOn = extras.Select(r => r.enabled).ToArray();
            Texture2D keyed = null, bare = null, empty = null;
            try
            {
                try
                {
                    _cam.clearFlags = CameraClearFlags.SolidColor;
                    _cam.backgroundColor = Color.black;
                    foreach (var r in world) r.enabled = false;
                    _cam.Render();
                    keyed = ReadBack(rt);
                    foreach (var r in lines) r.enabled = false;
                    _cam.Render();
                    bare = ReadBack(rt);
                    foreach (var r in extras) r.enabled = false;
                    foreach (var r in terrainOn) r.enabled = false;
                    _cam.Render();
                    empty = ReadBack(rt);
                }
                finally
                {
                    foreach (var r in world) r.enabled = true;
                    foreach (var r in terrainOn) r.enabled = true;
                    for (int i = 0; i < lines.Length; i++) lines[i].enabled = linesWasOn[i];
                    for (int i = 0; i < extras.Length; i++) extras[i].enabled = extrasWasOn[i];
                    _cam.clearFlags = flags;
                    _cam.backgroundColor = sky;
                }
                var k = keyed.GetPixels32();
                var b = bare.GetPixels32();
                var z0 = empty.GetPixels32();

                // (1) Missing geometry.
                int w = CaptureWidth / ScanStride, h = CaptureHeight / ScanStride;
                var meets = new bool[w * h];
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                        meets[j * w + i] = Drawn(_cam.ScreenPointToRay(new Vector3(i * ScanStride + 0.5f, j * ScanStride + 0.5f, 0f)), out _);
                int inside = 0, insideBlack = 0, clear = 0, clearBlack = 0, hiddenBlack = 0, cracks = 0;
                var holes = new List<string>();
                var crackAt = new List<string>();
                bool KeyBlackAt(int x, int y) => x >= 0 && y >= 0 && x < CaptureWidth && y < CaptureHeight && IsKeyBlack(k[y * CaptureWidth + x]);
                for (int j = 1; j < h - 1; j++)
                    for (int i = 1; i < w - 1; i++)
                    {
                        bool m = meets[j * w + i];
                        if (meets[j * w + i - 1] != m || meets[j * w + i + 1] != m || meets[(j - 1) * w + i] != m || meets[(j + 1) * w + i] != m)
                            continue; // on an outline: left to the rasteriser
                        int q = j * ScanStride * CaptureWidth + i * ScanStride;
                        bool black = IsKeyBlack(k[q]);
                        if (m)
                        {
                            inside++;
                            if (IsKeyBlack(z0[q])) hiddenBlack++;
                            if (!black) continue;
                            int px = i * ScanStride, py = j * ScanStride;
                            bool lone = true;
                            for (int dy = -1; dy <= 1 && lone; dy++)
                                for (int dx = -1; dx <= 1; dx++)
                                    if ((dx != 0 || dy != 0) && KeyBlackAt(px + dx, py + dy)) { lone = false; break; }
                            if (lone)
                            {
                                cracks++;
                                if (crackAt.Count < 6) crackAt.Add($"({px},{py})");
                                continue;
                            }
                            insideBlack++;
                            if (holes.Count < 6) holes.Add($"({px},{py})");
                        }
                        else
                        {
                            clear++;
                            if (black) clearBlack++;
                        }
                    }
                string drawnAs = scale == BrickScale.Fine ? "cubes" : $"the {BrickScales.NameOf(scale)} scale's terrain meshes";
                Check($"render '{frame.label}': no missing geometry: no pixel inside the drawn terrain ({drawnAs}) shows the background",
                    insideBlack == 0 && cracks <= MaxLoneCracks && inside > MinInsideSamples,
                    $"{insideBlack} of {inside} pixels inside (every {ScanStride}nd pixel each way, by the raycast; more than {MinInsideSamples} needed) are background black" +
                    (holes.Count > 0 ? " at " + string.Join(" ", holes) : "") +
                    $"; {cracks} lone one-pixel crack(s) where meshes meet (at most {MaxLoneCracks})" +
                    (crackAt.Count > 0 ? " at " + string.Join(" ", crackAt) : ""));
                Check($"render '{frame.label}': the scan can tell: with the terrain hidden, the pixels inside its outline show the background",
                    inside > 0 && hiddenBlack >= 0.95f * inside, $"{hiddenBlack} of {inside} pixels inside are background black with the terrain hidden");
                if (clear >= 500)
                    Check($"render '{frame.label}': and pixels clear of the terrain do show the background", clearBlack >= 0.95f * clear,
                        $"{clearBlack} of {clear} pixels clear of the terrain are background black");

                // (2) Lines.
                bool markerOn = _boot.MarkerRenderer.enabled;
                var markerBounds = _boot.MarkerRenderer.bounds;
                int thin = 0;
                (int seen, int drawn, List<string> misses) Probe(IEnumerable<(Vector3 pt, Vector3 half, Vector3 normal, string what)> points, bool needDark)
                {
                    int seenN = 0, drawnN = 0;
                    var missed = new List<string>();
                    foreach (var (pt, half, normal, what) in points)
                    {
                        var sp = _cam.WorldToScreenPoint(pt);
                        int x = Mathf.FloorToInt(sp.x), y = Mathf.FloorToInt(sp.y);
                        if (sp.z <= 0f || x < 2 || y < 2 || x >= CaptureWidth - 2 || y >= CaptureHeight - 2) continue;
                        // A line seen thinner than 1.5 pixels across (far off, at a grazing angle) cannot be asked to show in
                        // every pixel: the rasteriser may skip it. Such points are counted, not judged (round 10's bigger board).
                        var s0 = _cam.WorldToScreenPoint(pt - half);
                        var s1 = _cam.WorldToScreenPoint(pt + half);
                        if (new Vector2(s1.x - s0.x, s1.y - s0.y).magnitude < 1.5f)
                        {
                            thin++;
                            continue;
                        }
                        var ray = _cam.ScreenPointToRay(new Vector3(x + 0.5f, y + 0.5f, 0f));
                        // Seen at a grazing angle (under 15 degrees to the surface it lies on) a line and the surface under it
                        // shrink to a sliver the rasteriser may skip: counted with the thin ones, not judged. Round 11: measured
                        // against that surface's own normal, since a coarse scale's mesh tops slope (a facet of the east hill
                        // seen 0.6 degrees from edge-on hid its piece of a parent line, and the facet with it).
                        if (Mathf.Asin(Mathf.Min(1f, Mathf.Abs(Vector3.Dot(ray.direction, normal)))) * Mathf.Rad2Deg < 15f)
                        {
                            thin++;
                            continue;
                        }
                        float toPoint = Vector3.Distance(ray.origin, pt);
                        if (Drawn(ray, out double ht) && ht * p < toPoint - 0.01f) continue; // the drawn terrain hides it
                        // The marker stands above the lines; a point it hides (within two pixels) is not judged.
                        if (markerOn)
                        {
                            var mb = markerBounds;
                            mb.Expand(0.15f);
                            if (mb.IntersectRay(ray, out float toMarker) && toMarker < toPoint) continue;
                        }
                        seenN++;
                        bool ok = false;
                        for (int dy = -2; dy <= 2 && !ok; dy++)
                            for (int dx = -2; dx <= 2 && !ok; dx++)
                            {
                                int q = (y + dy) * CaptureWidth + x + dx;
                                ok = (!needDark || Mathf.Max(k[q].r, Mathf.Max(k[q].g, k[q].b)) < LineDark * 255f) && Distance(k[q], b[q]) >= LineChange;
                            }
                        if (ok) drawnN++;
                        else if (missed.Count < 6)
                        {
                            var c = (Color)k[y * CaptureWidth + x];
                            missed.Add($"{what} -> ({x},{y}) rgb({F(c.r)}, {F(c.g)}, {F(c.b)})");
                        }
                    }
                    return (seenN, drawnN, missed);
                }
                IEnumerable<(Vector3, Vector3, Vector3, string)> FinePoints()
                {
                    foreach (var e in _boot.GridEdgesDrawn)
                    {
                        float lift = e.Style == WalkEdgeStyle.Step ? BrickChunkBootstrap.StepLift : e.Style == WalkEdgeStyle.Ledge ? BrickChunkBootstrap.LedgeLift : 0f;
                        float width = e.Style == WalkEdgeStyle.Ledge ? BrickChunkBootstrap.LedgeLineWidth : BrickChunkBootstrap.GridLineWidth;
                        var a = BrickChunkBootstrap.HexPointAt(e.Edge.A, e.Cell.Floor, lift);
                        var z = BrickChunkBootstrap.HexPointAt(e.Edge.B, e.Cell.Floor, lift);
                        var along = (z - a).normalized;
                        var inward = new Vector3(-along.z, 0f, along.x);
                        if (Vector3.Dot(inward, BrickChunkBootstrap.CellCentreWorld(e.Cell, lift) - a) < 0f) inward = -inward;
                        var fractions = e.Style == WalkEdgeStyle.Step
                            ? Enumerable.Range(0, BrickChunkBootstrap.DashesPerEdge).Select(n => (n + 0.5f) / BrickChunkBootstrap.DashesPerEdge)
                            : new[] { 0.2f, 0.35f, 0.5f, 0.65f, 0.8f };
                        foreach (float f in fractions)
                            yield return (Vector3.Lerp(a, z, f) + inward * (0.25f * width), inward * (0.5f * width), Vector3.up, $"{e.Cell} edge {e.Index} {e.Style} at {f:0.00}");
                    }
                }
                IEnumerable<(Vector3, Vector3, Vector3, string)> SegmentPoints(IEnumerable<SurfaceSegment> segments, float lift, float width)
                {
                    foreach (var seg in segments)
                    {
                        var (a, z, n) = BrickChunkBootstrap.RibbonOf(seg, lift);
                        var across = Vector3.Cross(n, (z - a).normalized) * (0.5f * width);
                        var fractions = (z - a).magnitude >= 0.3f ? new[] { 0.25f, 0.5f, 0.75f } : new[] { 0.5f };
                        foreach (float f in fractions) yield return (Vector3.Lerp(a, z, f), across, n, $"line on {seg.Cell} at {f:0.00}");
                    }
                }
                var active = _boot.ActiveScale;
                var fineLines = Probe(FinePoints(), true);
                // Round 11: a coarse scale's lines are laid on that scale's terrain mesh; in the metric's control frame (the
                // fine cubes drawn at the coarse pose) they are not on the terrain drawn, so they are not judged there.
                bool linesOnTerrain = _boot.TerrainScale == active;
                var none = new List<(Vector3, Vector3, Vector3, string)>();
                var blackLines = Probe(linesOnTerrain ? SegmentPoints(_boot.CellSegmentsDrawn, BrickChunkBootstrap.CellLift, BrickChunkBootstrap.CellLineWidth(active)) : none, true);
                var tealLines = Probe(linesOnTerrain ? SegmentPoints(_boot.BelowSegmentsDrawn, BrickChunkBootstrap.BelowLift, BrickChunkBootstrap.BelowLineWidth(active)) : none, false);
                if (_boot.GridEdgesDrawn.Count > 0)
                    Check($"render '{frame.label}': a fine outline shows at every outline point the camera can see (dark, and gone with the lines off)",
                        fineLines.seen > 0 && fineLines.drawn == fineLines.seen, $"{fineLines.drawn} of {fineLines.seen} points" + (fineLines.misses.Count > 0 ? "; not drawn: " + string.Join("; ", fineLines.misses) : ""));
                if (linesOnTerrain && _boot.CellSegmentsDrawn.Count > 0)
                    Check($"render '{frame.label}': this scale's black hexagon lines show at every sampled point the camera can see (dark, and gone with the lines off)",
                        blackLines.seen > 0 && blackLines.drawn == blackLines.seen, $"{blackLines.drawn} of {blackLines.seen} points" + (blackLines.misses.Count > 0 ? "; not drawn: " + string.Join("; ", blackLines.misses) : ""));
                if (linesOnTerrain && _boot.BelowSegmentsDrawn.Count > 0)
                    Check($"render '{frame.label}': the teal lines of the scale below show at every sampled point the camera can see (gone with the lines off)",
                        tealLines.seen > 0 && tealLines.drawn == tealLines.seen, $"{tealLines.drawn} of {tealLines.seen} points" + (tealLines.misses.Count > 0 ? "; not drawn: " + string.Join("; ", tealLines.misses) : ""));

                frame.scanFile = WritePng(keyed, $"brick-{frame.label}-scan.png");
                frame.note = $"scan renders on black, terrain drawn as {drawnAs}: {inside} pixels inside it ({insideBlack} black, {cracks} lone one-pixel crack(s){(crackAt.Count > 0 ? " at " + string.Join(" ", crackAt) : "")}; {hiddenBlack} black with it hidden), " +
                             $"{clear} clear of it ({clearBlack} black); line points seen/drawn: fine {fineLines.seen}/{fineLines.drawn}, black {blackLines.seen}/{blackLines.drawn}, teal {tealLines.seen}/{tealLines.drawn}; {thin} seen thinner than 1.5 px or under 15 degrees to their surface, not judged" +
                             (linesOnTerrain ? "" : "; the coarse lines are laid on the scale's mesh, not on the cubes drawn here: not judged");
            }
            finally
            {
                if (keyed != null) Destroy(keyed);
                if (bare != null) Destroy(bare);
                if (empty != null) Destroy(empty);
            }
        }

        private static bool IsKeyBlack(Color32 c) => Mathf.Max(c.r, Mathf.Max(c.g, c.b)) < KeyBlack * 255f;

        private static float Distance(Color32 a, Color32 b) => Distance((Color)a, (Color)b);

        private static float Distance(Color a, Color b)
            => Mathf.Sqrt((a.r - b.r) * (a.r - b.r) + (a.g - b.g) * (a.g - b.g) + (a.b - b.b) * (a.b - b.b));

        private bool CaptureCloseUp()
        {
            // A three-quarter view from the south-east, low, into the sunken road: the tunnel mouth under the bridge.
            var t = _cam.transform;
            var position = t.position;
            var rotation = t.rotation;
            try
            {
                var focus = new Vector3(3.2f, 2.0f, 4.2f) * _boot.CellSize;
                t.position = new Vector3(6.4f, 5.6f, -0.6f) * _boot.CellSize;
                t.LookAt(focus);
                return Capture("closeup", false, null, null, ScanScene);
            }
            finally
            {
                t.SetPositionAndRotation(position, rotation);
            }
        }

        private bool Capture(string label, bool withHud, List<SampleSpec> samples, Vector3? pointer = null,
                             Action<RenderTexture, FrameRecord> scan = null)
        {
            var frame = new FrameRecord { label = label, withHud = withHud, width = CaptureWidth, height = CaptureHeight, cutawayLayer = _boot.CutawayLayer };
            var rt = new RenderTexture(CaptureWidth, CaptureHeight, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var canvas = _boot.GetComponentInChildren<Canvas>(true);
            var prevTarget = _cam.targetTexture;
            bool canvasWasEnabled = canvas.enabled;
            var prevMode = canvas.renderMode;
            var prevCamera = canvas.worldCamera;
            float prevDistance = canvas.planeDistance;
            Texture2D tex = null;
            try
            {
                _cam.targetTexture = rt;
                var points = new List<(SampleSpec spec, int x, int y)>();
                if (samples != null)
                    foreach (var spec in samples)
                    {
                        var sp = _cam.WorldToScreenPoint(spec.World); // texture pixels: the camera targets rt
                        points.Add((spec, Mathf.Clamp(Mathf.RoundToInt(sp.x), 0, CaptureWidth - 1),
                                          Mathf.Clamp(Mathf.RoundToInt(sp.y), 0, CaptureHeight - 1)));
                    }

                if (withHud)
                {
                    canvas.enabled = true;
                    canvas.renderMode = RenderMode.ScreenSpaceCamera; // draw the HUD into the same texture
                    canvas.worldCamera = _cam;
                    canvas.planeDistance = 1f;
                    Canvas.ForceUpdateCanvases();
                }
                else
                {
                    canvas.enabled = false;
                }
                bool canvasInRange = !withHud || (canvas.planeDistance > _cam.nearClipPlane && canvas.planeDistance < _cam.farClipPlane);
                _cam.Render();
                tex = ReadBack(rt);
                Analyse(tex, frame, points);
                if (withHud)
                {
                    // Round 13 (pass 1 lost the HUD at the overview steps: a raised near clip plane cut the canvas off): the canvas
                    // lies inside the camera's clip range, and the left panel is really in the picture: rendered again without
                    // the canvas, most pixels of the panel's box change (darkened panel, text) — none would if it were missing.
                    var panel = _boot.StatusPanel;
                    var size = panel.sizeDelta;
                    canvas.enabled = false;
                    _cam.Render();
                    var bare = ReadBack(rt);
                    canvas.enabled = true;
                    int changed = 0, seen = 0;
                    for (int y = CaptureHeight - 24 - (int)(size.y * 0.8f); y < CaptureHeight - 24; y += 3)
                        for (int x = 24; x < 16 + (int)(size.x * 0.8f); x += 3)
                        {
                            var a = tex.GetPixel(x, y);
                            var b = bare.GetPixel(x, y);
                            seen++;
                            if (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) > 0.06f) changed++;
                        }
                    Destroy(bare);
                    float share = seen > 0 ? (float)changed / seen : 0f;
                    Check($"render '{label}' (with HUD): the HUD is in the frame: its canvas inside the camera's clip range, the left panel drawn over the scene",
                        canvasInRange && share > 0.5f, $"canvas at {canvas.planeDistance}, clip {_cam.nearClipPlane}..{_cam.farClipPlane}; {share:P0} of the panel box changed by the HUD");
                }
                scan?.Invoke(rt, frame); // still targeting rt, so world points map to texture pixels
                if (pointer.HasValue)
                {
                    var sp = _cam.WorldToScreenPoint(pointer.Value);
                    int px = Mathf.FloorToInt(sp.x), py = Mathf.FloorToInt(sp.y);
                    frame.pointerPixel = $"({px},{py}), y from the bottom; crosshair drawn after analysis";
                    DrawCrosshair(tex, px, py);
                }
                frame.file = WritePng(tex, $"brick-{label}{(withHud ? "-hud" : "-scene")}.png");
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
                if (tex != null) Destroy(tex);
            }

            _report.frames.Add(frame);
            _report.renderCaptured = true;
            string name = label + (withHud ? " (with HUD)" : "");
            Check($"render '{name}': the frame has content (not a flat fill)", frame.distinctColours > 50,
                frame.distinctColours + " distinct colours");
            Check($"render '{name}': no magenta pixels (Unity's colour for a missing or unsupported shader)",
                frame.magentaPixels == 0, frame.magentaPixels + " of " + (CaptureWidth * CaptureHeight) + " pixels");
            return true;
        }

        private void Analyse(Texture2D tex, FrameRecord frame, List<(SampleSpec spec, int x, int y)> points)
        {
            var pixels = tex.GetPixels32();
            int magenta = 0;
            var distinct = new HashSet<int>();
            foreach (var c in pixels)
            {
                if (c.r > 153 && c.b > 153 && c.g < 90) magenta++;
                if (distinct.Count < 200000) distinct.Add((c.r << 16) | (c.g << 8) | c.b);
            }
            frame.magentaPixels = magenta;
            frame.distinctColours = distinct.Count;

            foreach (var (spec, x, y) in points)
            {
                var c = Average(tex, x, y, 1);
                var s = new SampleRecord
                {
                    what = spec.What, expected = spec.Expected, x = x, y = y, r = c.r, g = c.g, b = c.b,
                    colourClass = Classify(c),
                };
                s.matches = string.IsNullOrEmpty(s.expected) || s.expected.Split('|').Contains(s.colourClass);
                frame.samples.Add(s);
                if (!string.IsNullOrEmpty(s.expected))
                    Observe($"render '{frame.label}': {s.what} reads as {s.expected}", s.matches,
                        $"rgb({F(c.r)}, {F(c.g)}, {F(c.b)}) at ({x},{y}) -> {s.colourClass}");
            }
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
                    var c = tex.GetPixel(Mathf.Clamp(x + dx, 0, tex.width - 1), Mathf.Clamp(y + dy, 0, tex.height - 1));
                    r += c.r;
                    g += c.g;
                    b += c.b;
                    n++;
                }
            return new Color(r / n, g / n, b / n, 1f);
        }

        /// Marks the virtual pointer in a saved frame: a small white cross with a dark rim and an open centre,
        /// drawn after the frame was analysed. The demo itself draws no cursor.
        private static void DrawCrosshair(Texture2D tex, int x, int y)
        {
            const int gap = 3, arm = 9;
            for (int d = gap - 1; d <= arm + 1; d++)
                for (int w = -1; w <= 1; w++)
                {
                    Plot(tex, x + d, y + w, Color.black);
                    Plot(tex, x - d, y + w, Color.black);
                    Plot(tex, x + w, y + d, Color.black);
                    Plot(tex, x + w, y - d, Color.black);
                }
            for (int d = gap; d <= arm; d++)
            {
                Plot(tex, x + d, y, Color.white);
                Plot(tex, x - d, y, Color.white);
                Plot(tex, x, y + d, Color.white);
                Plot(tex, x, y - d, Color.white);
            }
            tex.Apply(false);
        }

        private static void Plot(Texture2D tex, int x, int y, Color c)
        {
            if (x >= 0 && y >= 0 && x < tex.width && y < tex.height) tex.SetPixel(x, y, c);
        }

        /// Coarse colour name for a sample (sRGB 0..1), for the report and the soft checks only.
        private static string Classify(Color c)
        {
            float r = c.r, g = c.g, b = c.b;
            float max = Mathf.Max(r, Mathf.Max(g, b));
            float min = Mathf.Min(r, Mathf.Min(g, b));
            if (r > 0.6f && b > 0.6f && g < 0.35f) return "magenta";
            if (max < 0.30f) return "dark";                                     // grid lines
            if (r > 0.6f && g < 0.3f && b < 0.3f) return "red";                 // refusal flash
            if (r > g + 0.12f && b > g + 0.12f) return "purple";                // marker
            if (r > 0.75f && g > 0.3f && g < 0.75f && b < 0.3f && r - g > 0.2f) return "orange"; // hovered outline
            if (max - min < 0.08f) return max > 0.92f ? "white" : "grey";
            if (g > r + 0.06f && g > b + 0.06f) return "green";
            if (b > r + 0.10f && b >= g - 0.02f) return b > 0.75f && r > 0.45f ? "light blue" : "blue";
            if (r >= g && g >= b && r - b > 0.45f && g > 0.6f) return "yellow";
            if (r >= g && g >= b && r - g > 0.15f) return "clay";
            if (r >= g && g >= b && r - b > 0.06f) return "sand";
            return "other";
        }

        // ------------------------------------------------------------------ plumbing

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
            Log($"RESULT {_report.result} exitCode={exitCode} checks={_report.checksPassed}/{_report.checks.Count} " +
                $"observations={_report.observations.Count(o => o.pass)}/{_report.observations.Count} reason={_report.failureReason}");
            Application.Quit(exitCode);
        }

        private static void Log(string message) => Debug.Log(LogPrefix + message);

        private static bool SameColour(Color a, Color b)
            => Mathf.Abs(a.r - b.r) < 1e-4f && Mathf.Abs(a.g - b.g) < 1e-4f && Mathf.Abs(a.b - b.b) < 1e-4f;

        private static string F(float f) => f.ToString("0.000", CultureInfo.InvariantCulture);

        private static string Name(WalkCell? cell) => cell.HasValue ? cell.Value.ToString() : "no cell";

        /// The HUD text from the first occurrence of `from`, one paragraph's worth: the part a check is about.
        private static string Excerpt(string text, string from)
        {
            text = text ?? "";
            int i = text.IndexOf(from, StringComparison.Ordinal);
            if (i < 0) i = 0;
            text = text.Substring(i);
            if (text.Length > 300) text = text.Substring(0, 300);
            return text.Replace("\n", " | ");
        }

        private static string Shown(string text)
        {
            text = text ?? "";
            if (text.Length > 600) text = text.Substring(0, 600);
            return text.Replace("\n", " | ");
        }
    }
}
