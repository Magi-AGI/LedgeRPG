using System;
using System.Collections.Generic;
using System.Linq;
using LedgeRPG.Scaled;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Brick-chunk demo. Round 6 built the owner's 2 x 2 x 2 chunk of 8 cubes in a bricklayer pattern; round 7 removed
    /// the gaps and laid a hex grid over the cube tops. Round 8, owner: "Sure, we can try that first. We should also
    /// bring in the different terrain movement costs from the previous lane's generations. ... let's start with the
    /// simple examples for now." The accepted proposal: the hex grid goes on WALKABLE SURFACES, a hex cell is
    /// (column, floor), vertical faces get no hexes, and the test is a bridge over a tunnel. Everything is built at
    /// runtime from one GameObject in BrickChunkDemo.unity:
    ///   - TERRAIN (the cubes, authoritative): BrickTerrain.Round8Demo, chunks stacked in tiers, every cube drawn
    ///     exactly over its own cell (no gaps) and tinted by its terrain kind.
    ///   - TOPOLOGY and RULES (BrickWalkGrid): cells come from the cubes (a solid top with two cubes of air above);
    ///     a link between neighbouring cells is Walk (same floor, or a one-cube step with headroom) or Blocked.
    ///     Nothing else this round: no climbing, dropping, jumping or pathfinding.
    ///   - PRESENTATION: each cell's hexagon is drawn at its own floor. Thin line: the same floor continues across;
    ///     dashed: a one-cube step you can walk; heavy: no walking across here (a ledge, wall or the board's edge).
    ///   - PICKING (BrickWalkPicking): the pointer's ray against the real cubes, never a plane. A top face picks
    ///     the cell whose outline contains the point at that floor; a wall or underside picks nothing.
    ///   - VIEW: the cutaway hides everything from a chosen layer up (C: cut one floor deeper; V: show all): the
    ///     cubes, the cells above the cut, and the marker if it stands up there (the HUD then says so), so a floor
    ///     under a bridge can be seen and picked. A cut also ends a running refusal flash. A2, binding: changing the
    ///     view costs nothing and changes no game state.
    ///   - MOVEMENT (the demo layer; LedgeRPG.Core is untouched): one unit, a BrickWalker. Round 12: click the unit to
    ///     select or deselect it (it starts selected). Selected, hovering a cell previews the move from where the unit
    ///     stands along the cheapest walkable path, with its cost (a white line, or red if too far); a click makes exactly
    ///     that move, whole, if this turn's movement (8 steps on open ground, provisional) pays for it, and otherwise is
    ///     refused (HUD line, red flash) and changes nothing. The end-turn key ends the turn: the only refresh. Round 19 (owner:
    ///     "make enter the enter key, leave space for a potential jump"): Enter (and the keypad's Enter) ends the turn; Space is
    ///     reserved and inert (nothing reads it). One switch: BrickControls.EnterEndsTurn.
    ///   - TURN (round 9, VIEW only): middle-drag, Q/E and Page Up/Down turn and tilt the camera round the board (round 15:
    ///     round the focus, the middle of the view); R resets to the zoom controller's pose (the round-8 fixed view at Scale0).
    ///     BrickOrbit holds the angles. PAN (round 15): W/A/S/D move the focus; F puts it on the unit.
    ///   - MODE (round 15): L switches turn-based (the end-turn key walks an order on, the default) and live (it walks on by itself).
    ///   - SCALES (round 10, as amended by the owner: "eight chunks to a super chunk ... powers of 2 cubed"): the wheel
    ///     changes what a CELL is, doubling every axis per scale. Scale0: the fine hexes (chunk columns, pitch 2), drawn
    ///     in cubes. Scale1: parents, super-chunk columns (2 x 2 x 2 chunks, pitch 4). Scale2: grandparents (2 x 2 x 2
    ///     parents, pitch 8). A coarse cell's hexagon is drawn black on every walkable floor beneath it (round 12: the
    ///     scale below's teal lines are gone). Pointing picks the cell by that scale's own pitch and names the surface under
    ///     the pointer (a cell keeps a list of surfaces: the bridge deck and the road under it are two) and the fine hex.
    ///     Round 12 (owner: "I want to be able to move that when we're moving into the larger scale"): with the unit
    ///     selected, a click at a coarse scale moves it to that hex's centre (BrickCoarseMove), priced in fine steps from
    ///     where it stands and shown in that scale's moves (8 steps = 4 parent moves = 2 grandparent moves on open ground).
    ///     The wheel is inverted (round 12): up zooms in, down zooms out. The board is 15 x 12 columns
    ///     (BrickTerrain.Round10Board) round the round-8 scene, which the camera frames at Scale0 exactly as in rounds 8, 9.
    ///   - CUBE AND TERRAIN (round 11, owner: "we need to distinguish the terrain from the cube size"): at a coarse scale
    ///     the cube a hex stands for (4 cubes on a side at Scale1, 8 at Scale2) is the unit of space: hovering lights that
    ///     ONE cube, as a wire cube (BrickScaleMesh.CubeBox). The terrain inside it is a surface mesh derived from the fine
    ///     cubes, one mesh per cube (BrickScaleMesh): walkable steps smoothed into slopes, cliffs kept as walls, the bridge
    ///     kept exact (deck, underside, open road, banks), shared edges from one rule. Picking casts against those meshes.
    ///     (Round 10's coarse blocks, BrickScaleBlocks, and round 9's BrickCoarse are no longer drawn.)
    /// Terrain costs are PROVISIONAL - not inherited, awaiting owner review (BrickTerrainCosts). The zoom reuses
    /// ScaleZoomController's poses unchanged (it is shared with the food game): this scene switches off its own wheel
    /// reading and calls its SetScale (round 12, HandleWheel); the turn is applied on top of its pose.
    /// Every primitive and mesh is painted through PaperMaterials (round 4's pink fix).
    /// Runs after the default script order (round 9 review, Codex). Since round 12 this script reads the wheel itself, at
    /// the start of its Update, before it picks, so a wheel step and a click in one frame still pick with the new camera.
    ///   - ROUND 14 (owner: hexes must match chunks one to one at x16..x128; the home board and the world round it one seamless
    ///     surface, coarser as you zoom out; the unit walks a clicked route a turn at a time; movement at every scale, with longer
    ///     turns as the scale grows):
    ///       ONE ACTIONABLE GRID PER STEP: at visual step k what is drawn, hovered, clicked and moved to is the level-(k+1) chunk
    ///       column (BrickScaleLadder.ActionableCellAt); the round-13 dashed decimal grid is gone (the decimal ladder now sets
    ///       the time tier). ONE WORLD (BrickWorld): the board plus ground that continues it, walkable across the old edge; the
    ///       board and a ring round it are real cubes at x1..x4 (one grid, no seam), the far ground and every step from x8 one
    ///       sampled surface (BrickOverviewTerrain) where the board is sampled like everything else. ORDERS: a click commits the
    ///       whole route, walks this turn's part (animated) and waits; the end-turn key (Enter since round 19) walks the next part;
    ///       Esc or a right-click cancels.
    ///       TIME TIERS: the turn's movement is its tier's (8.0, 16.0, 128.0), latched at the turn's start.
    [DefaultExecutionOrder(100)]
    public sealed class BrickChunkBootstrap : MonoBehaviour
    {
        /// Round 19: the keys that end the turn and the keys kept free, from the one switch BrickControls.EnterEndsTurn. Update reads
        /// the end-turn keys (one end of turn per frame however many go down together; a held key never repeats it); nothing reads
        /// the reserved keys.
        public static readonly Key[] EndTurnKeys = BrickControls.EnterEndsTurn ? new[] { Key.Enter, Key.NumpadEnter } : new[] { Key.Space };
        public static readonly Key[] ReservedKeys = BrickControls.EnterEndsTurn ? new[] { Key.Space } : new Key[0];

        /// Round 19: whether an end-turn key went down this frame (wasPressedThisFrame: the press, never the hold).
        public static bool EndTurnPressed(Keyboard keyboard)
        {
            if (keyboard == null) return false;
            foreach (var key in EndTurnKeys)
                if (keyboard[key].wasPressedThisFrame) return true;
            return false;
        }

        /// Round 21: the resume key (BrickControls.ResumeKey names it in the HUD). Update reads it only with the resume route
        /// (EncounterResumeArg); without it nothing reads this key.
        public static readonly Key[] ResumeKeys = { Key.G };

        /// Round 21: whether the resume key went down this frame (the press, never the hold).
        public static bool ResumePressed(Keyboard keyboard)
        {
            if (keyboard == null) return false;
            foreach (var key in ResumeKeys)
                if (keyboard[key].wasPressedThisFrame) return true;
            return false;
        }

        // Board and drawing constants are constants, not serialized fields: a scene's saved values silently
        // override a corrected default (round 5).

        /// Round 10's board: 15 x 12 chunk columns around the round-8 scene (BrickTerrain.Round10Board).
        public const int Columns = BrickTerrain.Round10Columns;
        public const int Rows = BrickTerrain.Round10Rows;

        // Cube drawing constants live in BrickCubeDrawing (pure C#, checked by LedgeRPG.BrickChunks.Tests).
        public const float Pitch = (float)BrickCubeDrawing.Pitch;         // world size of one cube cell, on every axis
        public const float CubeFill = (float)BrickCubeDrawing.CubeFill;   // 1 since round 7: no gaps
        public const float ChunkPull = (float)BrickCubeDrawing.ChunkPull; // 1 since round 7: no pull

        // PRESENTATION of the cell outlines. Cosmetic only: cells, links and the hexagons come from BrickWalkGrid
        // and BrickHexGrid.
        public const float OverlayLift = 0.02f;        // a cell's outline floats this far above its floor
        public const float GridLineWidth = 0.06f;      // Level and Step edges
        public const float LedgeLineWidth = 0.12f;     // Ledge edges: no walking across here
        public const float HighlightLineWidth = 0.10f; // hovered, neighbour and refused outlines
        // Extra lifts so line layers never z-fight: level 0, step, ledge, then the highlights.
        public const float StepLift = 0.001f;
        public const float LedgeLift = 0.002f;
        public const float NeighbourLift = 0.004f;
        public const float HoverLift = 0.006f;
        public const float RefusedLift = 0.008f;
        public const float MarkerLift = 0.01f;         // the marker's base above its floor
        public const float MarkerDiameter = 0.8f;
        public const float MarkerHeight = 0.12f;
        public const float RefusalFlashSeconds = 0.6f;
        public const int DashesPerEdge = 4;            // a Step edge is drawn as this many dashes
        public const float DashFill = 0.55f;           // share of the edge the dashes cover
        // Round 10, coarse scales. Black: the outlines of the cells of the scale you are at; teal: the scale below (not
        // drawn since round 12; BelowLift and BelowLineColor stay for the empty teal mesh). Wider at Scale2, where the
        // camera is farther away. Cosmetic only.
        public const float BelowLift = 0.001f;
        public const float CellLift = 0.003f;
        public static float CellLineWidth(BrickScale scale) => scale == BrickScale.Grandparent ? 0.30f : 0.16f;
        public static float BelowLineWidth(BrickScale scale) => scale == BrickScale.Grandparent ? 0.10f : 0.05f;
        /// Round 12: the planned path's line, lifted above the floors it runs over, wider at the coarse scales.
        public const float PathLift = 0.12f;
        public static float PathLineWidth(BrickScale scale) => scale == BrickScale.Fine ? 0.12f : scale == BrickScale.Parent ? 0.18f : 0.28f;
        public static float HighlightWidth(BrickScale scale) =>
            scale == BrickScale.Fine ? HighlightLineWidth : scale == BrickScale.Parent ? 0.14f : 0.24f;

        /// The marker starts on [1,0] floor 2: the way down into the sunken road, at the front of the board.
        public static readonly WalkCell MarkerStart = new WalkCell(new BrickChunk(1, 0), 2);

        // Round 18: the encounter slice (BrickEncounters). Off unless the player is launched with EncounterSliceArg or the
        // Inspector box is ticked; off, none of it exists and the demo is exactly round 17's.
        public const string EncounterSliceArg = "--encounter-slice";
        /// Round 21: the resume route, opt-in. It also switches the slice on, adds a second actor that the kept route meets after the
        /// wanderer, and turns on the resume key (ResumeKeys). Without it the slice is rounds 18-20's exactly.
        public const string EncounterResumeArg = BrickSliceActors.ResumeRouteArg;

        /// Round 24 (Stage 1 of the round-23 plan, opt-in): the planet layer (BrickPlanetView). With it, the wheel keeps zooming out past
        /// x128, gliding the same camera continuously up to an Earth-size sphere in orbit and back; without it the demo is round 22's
        /// exactly. Beyond x128 is a VIEW: the visual step the rules and drawings use stays x128 (so the time tier, the legibility, the
        /// order and every cell are exactly as at x128), hover and clicks do nothing, and zooming back in lands on x128's own pose.
        public const string PlanetArg = "--planet";
        /// The planet's top zoom step: 2^23 base hexes, one hex wider than Earth's diameter (round 23: 24 levels counting x1).
        public const int TopPlanetStep = 23;
        /// The glide's speed, in doublings a second.
        public const double PlanetZoomRate = 4.0;
        private BrickPlanetView _planet;
        private int _planetStep;      // 0, or the planet step (8..TopPlanetStep) the wheel has asked for
        private double _planetZoom = BrickScaleLadder.TopVisualStep; // the zoom exponent drawn now; glides to the step asked for
        /// Round 24 review (Codex 1): notches in (finer than x128) asked for while the camera is still gliding down to x128. They are
        /// taken one a frame once it is there (DrainPendingInward), so a fast scroll in never cuts the glide short.
        private int _pendingInward;
        public BrickPlanetView Planet => _planet;
        public bool PlanetOn => _planet != null;
        /// The planet step asked for (0 = not beyond x128).
        public int PlanetStep => _planetStep;
        /// The zoom exponent the camera is drawn at (2^z base hexes across a hex): continuous while it glides.
        public double PlanetZoom => _planetZoom;
        /// The view is beyond x128 (asked for, or still gliding back).
        public bool BeyondBoard => _planet != null && (_planetStep > 0 || _planetZoom > BrickScaleLadder.TopVisualStep);
        /// Frames the glide has moved the camera (the zoom crossed the scales over this many drawn frames).
        public int PlanetGlideFrames { get; private set; }
        // Round 21: the ids and cells come from BrickSliceActors, the one list the demo and its tests share (same values as before).
        public static readonly ActorId UnitActorId = BrickSliceActors.UnitId;
        public static readonly ActorId WandererId = BrickSliceActors.WandererId;
        public const string WandererName = BrickSliceActors.WandererName;
        /// Open ground just east of the round-8 scene, out of contact with the start; the route east to [4,4] f3 meets it at [2,1].
        public static readonly WalkCell WandererCell = BrickSliceActors.WandererCell;
        public static readonly Color WandererColor = new Color(0.98f, 0.80f, 0.15f); // gold: a standing pillar, not the unit's disc
        /// Round 21: the resume route's second actor, a sky-blue pillar on BrickSliceActors.SecondCell ([4,2] f3).
        public static readonly Color SecondActorColor = new Color(0.40f, 0.70f, 1.00f);
        public const float ActorDiameter = 0.55f;
        public const float ActorHeight = 0.45f;
        public static readonly Color EncounterOpenPanelColor = new Color(0.30f, 0.04f, 0.04f, 0.88f);

        /// Added to the HUD's marker line while the cutaway hides the marker's floor (and so the marker).
        public const string MarkerHiddenNote = " (above the cutaway, hidden)";
        public const string HiddenDestinationNote = "(hidden by the cutaway)";

        // Rounds 8-12 painted the hovered cell's floor yellow and its walkable neighbours light blue at Scale0. Round 13 (owner)
        // removed both; the colours stay named so the self-test can assert that nothing is painted in them.
        public static readonly Color HoverChunkColor = new Color(1.00f, 0.90f, 0.35f); // yellow (not painted since round 13)
        public static readonly Color NeighbourColor = new Color(0.55f, 0.75f, 1.00f);  // light blue (not painted since round 13)
        public static readonly Color GridLineColor = new Color(0.10f, 0.11f, 0.14f);     // near black
        public static readonly Color HoverHexColor = new Color(0.95f, 0.55f, 0.05f);     // orange
        public static readonly Color NeighbourHexColor = new Color(0.10f, 0.30f, 0.85f); // deep blue
        public static readonly Color RefusedColor = new Color(0.95f, 0.10f, 0.10f);      // red
        public static readonly Color MarkerColor = new Color(0.45f, 0.10f, 0.55f);       // purple
        public static readonly Color BelowLineColor = new Color(0.00f, 0.45f, 0.52f);    // teal: the scale below (not drawn since round 12)
        public static readonly Color PathColor = new Color(0.97f, 0.97f, 0.97f);         // white: the planned path (round 12)
        // Round 13: the route's turn labels. The number carries the meaning; the colour only repeats it (turn 1 dark, later red).
        public static readonly Color RouteLabelFirstColor = new Color(0.06f, 0.06f, 0.07f, 0.90f);
        public static readonly Color RouteLabelLaterColor = new Color(0.62f, 0.05f, 0.05f, 0.92f);
        public static readonly Color PlaceLabelColor = new Color(0f, 0f, 0f, 0.65f);
        public static readonly Color HudPanelColor = new Color(0f, 0f, 0f, 0.55f);       // translucent black behind HUD text
        public const float HudPanelPadding = 8f;                                         // pixels of panel around the text

        /// Cube colour by terrain kind: the tint now shows what matters for movement.
        public static Color TerrainTint(BrickTerrainKind kind)
        {
            switch (kind)
            {
                case BrickTerrainKind.Ground: return new Color(0.82f, 0.74f, 0.55f); // sandy earth
                case BrickTerrainKind.Rock: return new Color(0.60f, 0.60f, 0.62f);   // grey
                case BrickTerrainKind.Timber: return new Color(0.62f, 0.42f, 0.24f); // brown
                case BrickTerrainKind.Tunnel: return new Color(0.45f, 0.48f, 0.56f); // slate
                case BrickTerrainKind.Rubble: return new Color(0.74f, 0.54f, 0.46f); // reddish scree
                default: return Color.white;
            }
        }

        private BrickTerrain _terrain;        // the round-10 board's cubes (drawn one renderer each at x1, as since round 8)
        private BrickWalkGrid _grid;          // round 14: the DETAIL grid, the board and the ring round it (BrickWorld.DetailGrid)
        private BrickWorld _world;            // round 14: the one walkable world (the board, the ring, the ground beyond)
        private BrickWalker _walker;
        private readonly Dictionary<BrickCube, Renderer> _cubes = new Dictionary<BrickCube, Renderer>();
        private readonly List<BrickChunk> _columns = new List<BrickChunk>();
        private readonly List<WalkEdge> _gridEdges = new List<WalkEdge>();
        private readonly List<(HexEdge3 edge, int floor)> _hoverEdges = new List<(HexEdge3, int)>();
        private readonly List<(HexEdge3 edge, int floor)> _neighbourEdges = new List<(HexEdge3, int)>();
        private readonly List<(HexEdge3 edge, int floor)> _refusedEdges = new List<(HexEdge3, int)>();
        private readonly List<WalkCell> _litNeighbours = new List<WalkCell>();
        private MeshRenderer _gridLevel, _gridStep, _gridLedge, _neighbourHexes, _hoverHex, _refusedHex;
        private Renderer _marker;
        private float _flashUntil = -1f;
        private int _cut = BrickWalkPicking.NoCut;
        private Camera _cam;
        private ScaleZoomController _zoom;
        private readonly BrickOrbit _orbit = new BrickOrbit();
        private Vector3 _pivot, _basePos;
        private Quaternion _baseRot = Quaternion.identity;
        /// Round 15, VIEW: the focus's offset from home's focus (world units, its height too: review fix, Codex 1 / AGY 1). The
        /// camera, its orbit and its zoom poses are all home's, moved by this; home is _pivot (the round-8 landmark frame).
        private Vector3 _pan;
        /// Round 9: the cursor's last position during a middle-drag (it turns and tilts). Round 15: whether the drag turned, and
        /// until when a left press is not a click (a press during a turning drag, or straight after one, never commits a route).
        private Vector2? _dragFrom;
        private bool _dragMoved;
        private float _dragGuardUntil = -1f;
        /// Round 15 (Amendment 2): how orders move on (turn-based, the default, or live), and whether the last turn live mode
        /// started by itself walked nothing (then it waits for the player instead of passing turn after turn).
        private MoveMode _mode = MoveMode.TurnBased;
        private bool _liveStalled;
        /// Round 15: the centre (cubes) of the far ground at x1..x4 as last sampled.
        private double _farCx, _farCz;
        private BrickScale _terrainScale = BrickScale.Fine;
        private readonly Dictionary<(BrickScale scale, int cut), BrickScaleMesh> _meshes = new Dictionary<(BrickScale, int), BrickScaleMesh>();
        private readonly Dictionary<BrickSlot, MeshRenderer> _terrainMeshes = new Dictionary<BrickSlot, MeshRenderer>();
        private (BrickScale scale, int cut)? _terrainMeshesFor;
        private Transform _terrainMeshParent;
        private MeshRenderer _cubeHighlight;
        private MeshRenderer _pathLine;       // round 13: the part of the route this turn's movement pays for (white)
        private MeshRenderer _pathLineLater;  // round 13: the later turns' part (red)
        private readonly List<WalkCell> _pathCells = new List<WalkCell>();
        private readonly List<WalkCell> _pathTurnOne = new List<WalkCell>();
        private readonly List<WalkCell> _pathLater = new List<WalkCell>();
        private RectTransform _labelLayer;
        private readonly List<MapLabel> _routeLabels = new List<MapLabel>();
        private readonly List<MapLabel> _placeLabels = new List<MapLabel>();
        private float _wheelAccumulator;
        private bool _refusedCube;
        private readonly List<((double x, double y, double z) a, (double x, double y, double z) b)> _cubeEdges =
            new List<((double, double, double), (double, double, double))>();
        private static MaterialPropertyBlock _kindBlock;
        private Dictionary<WalkCell, double> _heights = new Dictionary<WalkCell, double>();
        private readonly BrickScaleLevel[] _levels = new BrickScaleLevel[3];
        private readonly List<SurfaceSegment> _belowSegments = new List<SurfaceSegment>();
        private readonly List<SurfaceSegment> _cellSegments = new List<SurfaceSegment>();
        private MeshRenderer _belowLines, _cellLines;
        // Round 13, SCALES (BrickScaleLadder): the visual step, 0..7 (x1 .. x128). Steps 0, 1, 2 are the zoom controller's
        // three poses, exactly as in round 12; steps 3..7 are the overview, posed here (the x4 pose's offset from the pivot
        // doubled per step).
        private int _visualStep;
        private Vector3 _scale2BasePos;
        private Quaternion _scale2BaseRot = Quaternion.identity;
        private bool _haveScale2Pose;
        private float _defaultNear = 0.3f, _defaultFar = 1000f;
        private HashSet<BrickChunk> _boardColumns;
        private Dictionary<BrickChunk, int> _columnTop;
        private readonly Dictionary<int, OverviewStep> _overview = new Dictionary<int, OverviewStep>();
        private Transform _overviewParent;
        private MeshRenderer _overviewGround, _overviewLines;
        // Round 14: the ring's cubes at x1 (one mesh, submesh per colour band), the far ground beyond the detail region at x1..x4,
        // the committed route (dashed, teal) and the marker's animation along the part of the route walked.
        private MeshRenderer _ringCubes, _farGround, _orderLine, _overviewHoverHex, _pathLineUnder;
        private OverviewGrid _farGrid;
        private Mesh _ringMesh;
        private int _ringMeshCut = int.MinValue;
        private readonly List<MapLabel> _orderLabels = new List<MapLabel>();
        private readonly List<Vector3> _animPoints = new List<Vector3>();
        private readonly List<WalkCell> _animCells = new List<WalkCell>();
        private float _animStart = -1f, _animDuration;
        private readonly List<(float t, Vector3 p)> _animTrace = new List<(float, Vector3)>();
        private Text _status;
        private Text _help;
        private RectTransform _statusPanel;
        private RectTransform _helpPanel;
        private Text _hudHint;                 // round 16: the one-line H hint, bottom left, shown with the panels on or off
        private RectTransform _hudHintPanel;
        [SerializeField, Tooltip("Round 18: the encounter slice (also switched on by launching with --encounter-slice).")]
        private bool encounterSlice;
        private BrickEncounters _encounters;   // round 18: null unless the slice is on
        private Renderer _wandererMarker;
        private Renderer _secondMarker;        // round 21: the resume route's second actor (null without the route)
        private bool _resumeRoute;             // round 21: launched with EncounterResumeArg
        private RectTransform _encounterPanel; // round 18: the encounter banner, bottom centre; H does not hide it
        private Text _encounterText;

        /// Round 18: the encounter slice, when it is on (null otherwise).
        public BrickEncounters Encounters => _encounters;
        public bool EncounterSliceOn => _encounters != null;
        /// Round 18: an encounter is open: the map is held (no order, no end of turn, live mode waits).
        public bool EncounterPaused => _encounters != null && _encounters.Paused;
        public Renderer WandererMarker => _wandererMarker;
        /// Round 21: the resume route is on (a second actor; the resume key is read).
        public bool ResumeRouteOn => _resumeRoute;
        public Renderer SecondActorMarker => _secondMarker;
        public Text EncounterBannerText => _encounterText;
        public RectTransform EncounterBannerPanel => _encounterPanel;
        /// Round 18: where an actor's pillar stands on a cell at the step on screen (as MarkerPoint, for the taller pillar).
        public Vector3 ActorPoint(WalkCell cell) =>
            CellCentreAt(cell, DisplayHeightOf(cell), (MarkerLift + ActorHeight * 0.5f) * LegibilityScale(_visualStep));

        /// The round-10 board's cubes (rounds 8-13): drawn one renderer each at x1.
        public BrickTerrain Terrain => _terrain;
        /// Round 14: the DETAIL grid (the board and a ring of BrickWorld.RingColumns chunk columns round it, as real cubes): what
        /// x1..x4 draw, pick and walk on. Inside it the board's cells and links are round 10's exactly (BoardGrid).
        public BrickWalkGrid Grid => _grid;
        /// Round 14: the board alone, as rounds 8-13 had it (181 cells).
        public BrickWalkGrid BoardGrid => _world.BoardGrid;
        /// Round 14: the one walkable world (the walker plans and walks on it).
        public BrickWorld World => _world;
        public IReadOnlyList<BrickChunk> Chunks => _columns;
        public int CubeCount => _cubes.Count;
        /// The marker's exact cell; MOVEMENT goes only through the walker.
        public WalkCell MarkerCell => _walker.Position;
        public int SpentTenths => _walker.SpentTenths;
        public int Steps => _walker.Steps;
        /// PICKING: the cell under the pointer, if any.
        public WalkCell? HoveredCell { get; private set; }
        /// Round 12: the move a click would make, shown before the click: from where the unit stands to the hovered
        /// cell (Scale0) or to the hovered hex's centre (a coarse scale), priced along its cheapest path. Null when the
        /// unit is not selected or nothing is pointed at.
        public WalkPlan HoverPlan { get; private set; }
        /// Where a click would send the unit: the hovered fine cell, or the coarse destination (BrickCoarseMove).
        public WalkCell? HoverDestination { get; private set; }
        /// Round 12: the unit takes moves only while selected (click it to select or deselect); it starts selected.
        public bool UnitSelected { get; private set; } = true;
        public int Turn => _walker.Turn;
        /// Movement left this turn, in tenths of a step (never rounded).
        public int RemainingTenths => _walker.RemainingTenths;
        public int Moves => _walker.Moves;
        /// The planned path as drawn (its cells, in order; empty when none is drawn).
        public IReadOnlyList<WalkCell> PathCellsDrawn => _pathCells;
        public MeshRenderer PathLineRenderer => _pathLine;
        /// Round 13: the route as drawn: turn 1's part (white, from the unit to where this turn's movement runs out) and the
        /// later turns' part (red, from there to the destination); each lists its cells in order, sharing the turn-1 stop.
        public IReadOnlyList<WalkCell> PathTurnOneCells => _pathTurnOne;
        public IReadOnlyList<WalkCell> PathLaterCells => _pathLater;
        public MeshRenderer PathLaterLineRenderer => _pathLineLater;
        /// Round 13: the turn forecast of the route drawn now (null when no route is drawn).
        public TurnForecast RouteForecast { get; private set; }
        /// Round 13: the numbered labels drawn on the route now: one per turn stop, in order.
        public IReadOnlyList<MapLabelState> RouteLabelsShown => _routeLabels.Where(l => l.Wanted).Select(l => l.State()).ToList();
        /// Round 13: the place labels drawn at the overview steps ("home board", "unit").
        public IReadOnlyList<MapLabelState> PlaceLabelsShown => _placeLabels.Where(l => l.Wanted).Select(l => l.State()).ToList();
        /// Round 12: the wheel is read here (up zooms in, down zooms out); the shared ScaleZoomController's own wheel
        /// reading is switched off in this scene, its code untouched (the food game shares it).
        public bool WheelReadHere => _zoom != null && !_zoom.enabled;
        /// Where the pointer's ray met the cubes, in world units.
        public Vector3? PointerHit { get; private set; }
        /// What the last click did (a move made, or refused); null after a click that asked nothing of the walker.
        public WalkPlan LastPlan { get; private set; }
        public string LastMove { get; private set; } = "";
        public int Refusals { get; private set; }
        public WalkCell? RefusedCell { get; private set; }
        public bool RefusalFlashActive => _flashUntil >= 0f;
        /// VIEW: cube layers from this one up are hidden (BrickWalkPicking.NoCut: nothing hidden).
        public int CutawayLayer => _cut;
        public IReadOnlyList<WalkEdge> GridEdgesDrawn => _gridEdges;
        public IReadOnlyList<(HexEdge3 edge, int floor)> HoverEdgesDrawn => _hoverEdges;
        public IReadOnlyList<(HexEdge3 edge, int floor)> NeighbourEdgesDrawn => _neighbourEdges;
        public IReadOnlyList<(HexEdge3 edge, int floor)> RefusedEdgesDrawn => _refusedEdges;
        public IReadOnlyList<WalkCell> LitNeighbours => _litNeighbours;
        public MeshRenderer GridLevelRenderer => _gridLevel;
        public MeshRenderer GridStepRenderer => _gridStep;
        public MeshRenderer GridLedgeRenderer => _gridLedge;
        public MeshRenderer NeighbourHexRenderer => _neighbourHexes;
        public MeshRenderer HoverHexRenderer => _hoverHex;
        public MeshRenderer RefusedHexRenderer => _refusedHex;
        public Renderer MarkerRenderer => _marker;
        // ------------------------------------------------------------------ round 13: the two scale ladders
        /// The visual step drawn now: 0..7, hexes 2^k base hexes across (binary, the display LOD ladder).
        public int VisualStep => _visualStep;
        /// The gameplay scale shown now: the largest g with 10^g <= 2^k (decimal; BrickScaleLadder.GameplayScaleAt).
        public int GameplayScale => BrickScaleLadder.GameplayScaleAt(_visualStep);
        /// Visual steps 3..7: the overview (board plus procedural ground; clicks only point).
        public bool IsOverview => _visualStep >= BrickScaleLadder.InteractiveVisualSteps;
        public OverviewStep ActiveOverview => IsOverview ? OverviewOf(_visualStep) : null;
        public MeshRenderer OverviewGroundRenderer => _overviewGround;
        public MeshRenderer OverviewLinesRenderer => _overviewLines;
        /// Round 14: the hovered actionable hex's outline at x8..x128 (orange, draped), drawn with its one cube.
        public MeshRenderer OverviewHoverHexRenderer => _overviewHoverHex;
        // ------------------------------------------------------------------ round 14: the world, orders, time tiers
        /// The ring's cubes at x1 (one mesh), the far ground at x1..x4 and its sampled grid, the committed route's line.
        public MeshRenderer RingCubesRenderer => _ringCubes;
        public MeshRenderer FarGroundRenderer => _farGround;
        public OverviewGrid FarGrid => _farGrid;
        public MeshRenderer OrderLineRenderer => _orderLine;
        /// The committed route, from where the unit stands to its destination (empty when none), and its turn forecast (turn 1 is
        /// this turn, from what is left; later turns from the tier the next turn would latch at this zoom).
        public IReadOnlyList<WalkCell> OrderPath => _walker.OrderPath;
        public bool HasOrder => _walker.HasOrder;
        public TurnForecast OrderForecast { get; private set; }
        public IReadOnlyList<MapLabelState> OrderLabelsShown => _orderLabels.Where(l => l.Wanted).Select(l => l.State()).ToList();
        public IReadOnlyList<WalkCell> OrderCellsDrawn => _orderCellsDrawn;
        private readonly List<WalkCell> _orderCellsDrawn = new List<WalkCell>();
        public int OrdersIssued => _walker.OrdersIssued;
        public int OrdersArrived => _walker.OrdersArrived;
        public int OrdersCancelled => _walker.OrdersCancelled;
        /// What the last click, end of turn or cancel did to the order (null before any).
        public OrderStep LastOrderStep { get; private set; }
        /// The time tier of the turn in progress (latched at its start) and the movement it started with.
        public int TurnTier => _walker.TurnTier;
        public int TurnAllowanceTenths => _walker.TurnAllowanceTenths;
        /// The tier the next turn would latch if the end-turn key were pressed now: the time tier of the visual step on screen.
        public int NextTurnTier => BrickScaleLadder.TimeTierAt(_visualStep);
        /// The marker's animation along the part of the route just walked: running or not, how far (0..1), and every frame's
        /// sample (time since start, marker position) of the last animation, for the self-test's in-between frames.
        public bool MarkerAnimating => _animStart >= 0f;
        public float AnimationProgress => MarkerAnimating && _animDuration > 0f ? Mathf.Clamp01((Time.unscaledTime - _animStart) / _animDuration) : 1f;
        public IReadOnlyList<(float t, Vector3 p)> AnimationTrace => _animTrace;
        public IReadOnlyList<WalkCell> AnimationCells => _animCells;
        public IReadOnlyList<Vector3> AnimationPoints => _animPoints;
        public float AnimationDuration => _animDuration;
        public Vector3 MarkerPosition => _marker.transform.position;
        public float MarkerScale => _marker.transform.localScale.x / MarkerDiameter;
        /// What the pointer is on at an overview step (null when nothing).
        public OverviewPoint? OverviewHovered { get; private set; }
        public int OverviewClicks { get; private set; }
        public float DefaultNearClip => _defaultNear;
        public float DefaultFarClip => _defaultFar;
        public Text StatusText => _status;
        public Text HelpText => _help;
        public RectTransform StatusPanel => _statusPanel;
        public RectTransform HelpPanel => _helpPanel;
        public Text HudHint => _hudHint;
        public Camera ViewCamera => _cam;
        /// VIEW (round 9): the turn and tilt over the zoom pose, driven only by the input handler.
        public double OrbitYawDeg => _orbit.YawDeg;
        /// The tilt the camera shows at the current zoom: the asked tilt within this zoom pose's clamps.
        public double OrbitTiltDeg => _cam != null ? _orbit.EffectiveTiltDeg(ZoomPoseElevationDeg(), ZoomPoseLookPitchDeg()) : _orbit.TiltDeg;
        /// The tilt asked for, which a zoom step leaves alone (round 9 review: zooming back gives the same view).
        public double OrbitAskedTiltDeg => _orbit.TiltDeg;
        public bool OrbitIsReset => _orbit.IsReset;
        /// The zoom controller's camera pose for the current scale, which the turn is applied to; at Scale0 this is
        /// the round-8 fixed view.
        public Vector3 ZoomPosePosition => _basePos + _pan;
        public Quaternion ZoomPoseRotation => _baseRot;
        /// Round 15: the point the camera turns round and, once the view is moved, zooms over: the ground point (at home's height)
        /// the zoom pose aims at, the middle of the view, moved by the pan. The zoom poses (ScaleZoomController's, shared with
        /// the food game, unchanged; and round 13's overview poses scaled from x4's) aim up to 12 degrees off the round-8 landmark,
        /// so round 9's turn round the landmark swung the middle of the view about: from round 15 the view turns round its middle.
        /// The focus is a point in space: after a pan it eases onto the ground drawn at the middle of the view (ReanchorFocus,
        /// EaseFocus), and F puts it on the unit, so what is in the middle stays there as the view turns and zooms. Review fix (Codex
        /// 1, AGY 1): the camera keeps the zoom pose's own offset from the focus, its height too (`_pan` is 3D), so an elevated focus
        /// (a 39-cube summit) is never behind or above the camera at any zoom step; at home the pan is zero and the view is round 14's.
        public Vector3 OrbitPivot => HomeAim() + _pan;
        /// Round 15: where the view looks at home at this zoom (no pan): the zoom pose's aim on home's plane; R returns here.
        public Vector3 HomeFocus => HomeAim();
        /// Round 15: the view is at home: no pan.
        public bool ViewAtHome => _pan == Vector3.zero;

        /// Round 15: where the current zoom pose's line of sight meets home's plane (the landmark's height): the middle of the view
        /// at home. The camera is the zoom pose moved by the pan, so the focus is this point moved by the pan.
        private Vector3 HomeAim() => PoseAimAt(_pivot.y);

        private Vector3 PoseAimAt(float y)
        {
            var forward = _baseRot * Vector3.forward;
            if (forward.y > -1e-6f) return new Vector3(_pivot.x, y, _pivot.z);
            float t = (y - _basePos.y) / forward.y;
            return _basePos + forward * t;
        }

        /// Round 15: the ground is sampled round the landmark at home (round 14's grids, unchanged) and round the focus once moved.
        private Vector3 SampleCentre => ViewAtHome ? _pivot : OrbitPivot;

        /// Round 15: set before a zoom step while the view is moved: the focus the new pose must keep in the middle of the view.
        private Vector3? _keepFocus;

        /// Round 15: after a zoom pose is set, a moved view keeps its focus: the pan is redone against the new pose's aim, so the
        /// focus is on the new pose's line of sight at that pose's own distance (above an elevated focus as over home).
        private void KeepFocus()
        {
            if (!_keepFocus.HasValue) return;
            _pan = _keepFocus.Value - HomeAim();
        }
        /// Round 15: the focus's offset from home (world units; its y is the focus's height above home's plane).
        public Vector3 PanOffset => _pan;
        /// Round 9 / 15: a middle-drag (a turn and tilt) is under way.
        public bool Dragging => _dragFrom.HasValue;
        /// Round 15 (Amendment 2): the movement mode, the turns live mode started by itself, and the L presses.
        public MoveMode Mode => _mode;
        public int LiveTurns { get; private set; }
        /// Round 18 review: times live mode walked a route on in the SAME turn (movement an encounter left), starting no turn.
        public int LiveResumes { get; private set; }
        public int ModeSwitches { get; private set; }
        public bool LiveStalled => _liveStalled;
        /// Round 15: the world's square the focus stays in (world units): +-800 chunk columns.
        public double FocusMinX => -2.0 * BrickWorld.HalfExtentColumns * Pitch;
        public double FocusMaxX => (2.0 * BrickWorld.HalfExtentColumns + 2.0) * Pitch;
        public double FocusMinZ => -2.0 * BrickWorld.HalfExtentColumns * Pitch;
        public double FocusMaxZ => (2.0 * BrickWorld.HalfExtentColumns + 2.0) * Pitch;
        /// Round 15: the centre (cubes) of the far ground at x1..x4 as sampled now, and of the overview step on screen.
        public (double x, double z) FarGroundCentre => (_farCx, _farCz);
        /// Round 15: re-samples of the ground round the focus since the start (a pan or zoom far from where it was sampled), and
        /// the last one's time (one Stopwatch, offscreen batch: a spot measurement, not a frame time).
        public int GroundResamples { get; private set; }
        public double LastResampleMs { get; private set; }
        public ScaleLevel ZoomLevel => _zoom != null ? _zoom.Current : ScaleLevel.Scale0;
        /// SCALES: which scale's terrain is drawn: the active scale's, unless the self-test counts another one at the same
        /// viewpoint (SetTerrainScale). Scale0: the fine cubes; Scale1 and Scale2: that scale's terrain meshes.
        public BrickScale TerrainScale => _terrainScale;
        /// Round 11: a coarse scale's terrain at a cut, as meshes derived from the fine cubes (built once, then kept).
        public BrickScaleMesh MeshOf(BrickScale scale, int cut)
        {
            if (scale == BrickScale.Fine) return null;
            if (!_meshes.TryGetValue((scale, cut), out var mesh)) _meshes[(scale, cut)] = mesh = BrickScaleMesh.Build(_grid, scale, cut);
            return mesh;
        }
        /// The terrain mesh drawn now (null at Scale0, where the cubes are drawn).
        public BrickScaleMesh ActiveMesh => MeshOf(_terrainScale, _cut);
        /// The renderers of the terrain meshes drawn now: one per cube of the scale drawn.
        public IReadOnlyDictionary<BrickSlot, MeshRenderer> TerrainMeshRenderers => _terrainMeshes;
        /// How many (scale, cut) terrain meshes have been derived and kept so far: generated, not necessarily drawn.
        public int TerrainMeshesBuilt => _meshes.Count;
        /// Where a walkable cell is drawn at the active scale: its floor at Scale0; at a coarse scale the height of its
        /// drawn top at its column's centre (its floor where the top is flat or protected; on a smoothed slope the mean of its
        /// corner heights; on a grandparent's merged top, that top's height there).
        /// Round 14: from x8 out, the sampled world's height under the cell's centre; at x1..x4, a cell beyond the detail region
        /// stands on the far ground's height there.
        public double DisplayHeightOf(WalkCell cell)
        {
            if (IsOverview || !_world.IsDetail(cell.Column))
            {
                var c = BrickHexGrid.Centre3(cell.Column);
                double h = DrawnGroundAt(c.X3 / 3.0, c.Z3 / 3.0);
                if (!double.IsNaN(h)) return h;
            }
            return _heights.TryGetValue(cell, out var known) ? known : cell.Floor;
        }
        /// Round 11: the one cube lit at a coarse scale: the hexagon's cell under the pointer, in the tier holding the point
        /// the pointer is on (BrickScaleMesh.TierAt; round 11 review: a slope can rise past its floor's own cube). None when
        /// that cell owns no chunk column on the board (round 11 review, Codex: its cube would hold no ground at all).
        public (CoarseCell cell, int tier)? HoveredCube { get; private set; }
        public MeshRenderer CubeHighlightRenderer => _cubeHighlight;
        /// The lit cube's edges as drawn (cube units).
        public IReadOnlyList<((double x, double y, double z) a, (double x, double y, double z) b)> CubeEdgesDrawn => _cubeEdges;
        /// The cell under the pointer at the active scale, picked by that scale's own pitch (BrickScales.PickCell).
        public CoarseCell? HoveredCoarseCell { get; private set; }

        /// SCALES (round 10): which cells the wheel shows. Scale0 the fine hexes, Scale1 parents, Scale2 grandparents.
        public static BrickScale ScaleFor(ScaleLevel level) =>
            level == ScaleLevel.Scale0 ? BrickScale.Fine : level == ScaleLevel.Scale1 ? BrickScale.Parent : BrickScale.Grandparent;
        public BrickScale ActiveScale => _viewOverride ?? ScaleFor(ZoomLevel);
        private BrickScale? _viewOverride;
        /// The scale the self-test is drawing at the present pose instead of the zoom's own (ShowScaleAtThisPose), if any.
        public BrickScale? ScaleShownAtThisPose => _viewOverride;

        /// Round 11 review (Codex): draws one scale complete (its terrain, its lines, its heights and the marker) at the
        /// camera's present pose, so the self-test can capture all three scales from ONE pose and the difference is the
        /// level of detail, not the zoom's magnification. View only, like a zoom step without the camera move: the zoom
        /// level, camera, cells, links and walker are untouched. Null returns to the zoom's own scale; any real zoom does.
        public void ShowScaleAtThisPose(BrickScale? scale)
        {
            if (RefusalFlashActive) EndRefusalFlash();
            ClearHover();
            _viewOverride = scale;
            SetTerrainScale(ActiveScale);
            RecomputeHeights();
            PlaceMarker();
            RebuildGrid();
            RefreshHud();
        }
        public BrickScaleLevel LevelOf(BrickScale scale) => _levels[(int)scale];
        public BrickScaleLevel ActiveLevel => LevelOf(ActiveScale);
        /// The surface of the active scale under the pointer (at Scale0, the hovered cell itself).
        public CoarseSurface HoveredSurface { get; private set; }
        /// Drawn now: the active coarse scale's hexagons, laid on the drawn floors (BrickScaleMesh.Drape). The scale
        /// below's hexagons (BelowSegmentsDrawn) are not drawn since round 12 (owner), so that list stays empty.
        public IReadOnlyList<SurfaceSegment> BelowSegmentsDrawn => _belowSegments;
        public IReadOnlyList<SurfaceSegment> CellSegmentsDrawn => _cellSegments;
        public MeshRenderer BelowLinesRenderer => _belowLines;
        public MeshRenderer CellLinesRenderer => _cellLines;
        /// Clicks made at a coarse scale. Round 10's provisional "they never move" ended in round 12: with the unit
        /// selected, a click there moves it to the hex's centre (Click).
        public int CoarseClicks { get; private set; }

        /// Draws the terrain as one scale's. The zoom calls this on every scale change; the self-test also calls it to
        /// count two scales at one viewpoint. Drawing only: cells, links, picking and the walker are untouched.
        public void SetTerrainScale(BrickScale scale)
        {
            if (scale == _terrainScale) return;
            _terrainScale = scale;
            ApplyTerrainVisibility();
            RefreshHud();
        }
        public int ChunkColumns => Columns;
        public int ChunkRows => Rows;
        public float CellSize => Pitch;
        public float CubeEdge => CubeFill * Pitch;

        /// Height of tier 0's chunk centres; the camera frames this height, as in round 7.
        public static float ChunkMidY => (float)BrickCubeDrawing.ChunkMidY;

        public bool IsBuilt(BrickChunk chunk) => _grid != null && _grid.IsColumn(chunk);
        public bool TryGetCubeRenderer(BrickCube cube, out Renderer renderer) => _cubes.TryGetValue(cube, out renderer);

        /// Whether a cell can be seen and picked with the current cutaway.
        public bool IsShown(WalkCell cell) => BrickWalkPicking.IsShown(cell, _cut);

        /// A hex grid point (thirds of a cube) at a floor, raised by the outline lift plus `lift`.
        public static Vector3 HexPointAt(HexPoint3 point, int floor, float lift = 0f)
            => new Vector3((float)BrickHexGrid.ToWorld(point.X3), floor * Pitch + OverlayLift + lift, (float)BrickHexGrid.ToWorld(point.Z3));

        /// The centre of a cell's hexagon at its floor, raised by the outline lift plus `lift`.
        public static Vector3 CellCentreWorld(WalkCell cell, float lift = 0f)
            => HexPointAt(BrickHexGrid.Centre3(cell.Column), cell.Floor, lift);

        /// Where a cube is drawn: since round 7 the centre of its own cell, in any tier (BrickCubeDrawing).
        public static Vector3 CubeCentre(BrickCube cube)
        {
            BrickCubeDrawing.TieredCubeCentre(cube, out double x, out double y, out double z);
            return new Vector3((float)x, (float)y, (float)z);
        }

        /// The four cubes a cell stands on.
        public static IEnumerable<BrickCube> FloorCubesOf(WalkCell cell)
        {
            foreach (var footprint in BrickChunkLayout.CellsOf(cell.Column))
                yield return new BrickCube(footprint.X, cell.Floor - 1, footprint.Z);
        }

        /// Round 13: a label over the map, on the HUD canvas at a world point's screen position (route turn numbers; the
        /// overview's place names). Screen is in pixels from the bottom left, as WorldToScreenPoint gives it.
        public readonly struct MapLabelState
        {
            public MapLabelState(string text, int turn, WalkCell? cell, Vector3 world, bool onScreen, Vector2 screen, Color back, Vector2 size, int fontSize, Rect box)
            {
                Text = text; Turn = turn; Cell = cell; World = world; OnScreen = onScreen; Screen = screen; Back = back; Size = size; FontSize = fontSize; Box = box;
            }
            /// The box as placed on screen (pixels from the bottom left; PlaceLabel): wholly on screen, clear of the others.
            public Rect Box { get; }
            public string Text { get; }
            public int Turn { get; }
            public WalkCell? Cell { get; }
            public Vector3 World { get; }
            public bool OnScreen { get; }
            public Vector2 Screen { get; }
            public Color Back { get; }
            public Vector2 Size { get; }
            public int FontSize { get; }
        }

        private sealed class MapLabel
        {
            public RectTransform Rect;
            public Image Back;
            public Text Text;
            public Vector3 World;
            public bool Wanted;
            public bool OnScreen;
            public Vector2 Screen;
            public int Turn;
            public WalkCell? Cell;
            public float Rise = LabelRise; // preferred pixels from the world point up to the box's bottom
            public Rect Box;
            public MapLabelState State() => new MapLabelState(Text.text, Turn, Cell, World, OnScreen, Screen, Back.color, Rect.sizeDelta, Text.fontSize, Box);
        }

        /// Round 13, as round 14 has it: one step's drawing from x8 out, built once on first visit: the world sampled at the
        /// step's spacing (BrickOverviewTerrain: board and world alike), its mesh, and the step's actionable hexes (black: the
        /// level-(k+1) chunk columns) draped on it. No second grid.
        public sealed class OverviewStep
        {
            public int Step;
            public OverviewGrid Grid;
            public Mesh Ground;
            public List<(Vector3 a, Vector3 b)> VisualSegments = new List<(Vector3, Vector3)>();
            public int VisualHexes;
            /// One spot timing of building all of the above, in milliseconds (a single measurement, not a frame time).
            public double BuildMs;
            /// Round 15: the focus (cubes) the step's world was sampled round.
            public double CentreX, CentreZ;
        }

        /// Round 13, as round 14 has it: the point under the pointer from x8 out: the drawn ground's hit, the actionable hex
        /// holding it (the ONE function, BrickScaleLadder.ActionableCellAt), its cube's tier, and where a click there would send
        /// the unit (the walkable top of the fine column at the hex's centre; none outside the world).
        public readonly struct OverviewPoint : IEquatable<OverviewPoint>
        {
            public OverviewPoint(Vector3 hit, bool onBoard, int step, (int column, int row) visual, int tier, WalkCell? destination)
            {
                Hit = hit; OnBoard = onBoard; Step = step; Visual = visual; Tier = tier; Destination = destination;
            }
            /// Cubes.
            public Vector3 Hit { get; }
            public bool OnBoard { get; }
            public int Step { get; }
            public (int column, int row) Visual { get; }
            public int Tier { get; }
            public WalkCell? Destination { get; }
            public bool Equals(OverviewPoint o) => OnBoard == o.OnBoard && Step == o.Step && Visual == o.Visual && Tier == o.Tier &&
                                                   Nullable.Equals(Destination, o.Destination);
            public override bool Equals(object obj) => obj is OverviewPoint o && Equals(o);
            public override int GetHashCode() => Visual.GetHashCode() * 31 + Tier;
        }

        /// Round 14: one-off spot timings of the start (milliseconds; single measurements, not frame times).
        public double WorldBuildMs { get; private set; }
        public double LevelsBuildMs { get; private set; }
        public double RingMeshBuildMs { get; private set; }
        public double FarGroundBuildMs { get; private set; }

        private void Start()
        {
            // Round 35 (opt-in): launched with WheelExplorer.FlagArg, the Ledge Wheel feature explorer (a flat map of the northern face)
            // takes the scene instead (the same pattern as rounds 26 and 29). Without the flag, this line changes nothing.
            if (Array.IndexOf(Environment.GetCommandLineArgs(), WheelExplorer.FlagArg) >= 0)
            {
                gameObject.AddComponent<WheelExplorer>();
                enabled = false;
                return;
            }
            // Round 26 (opt-in): launched with OblatePlanetDemo.FlagArg, the walkable oblate planet takes the scene instead and nothing
            // of the flat board is built (this component then stays disabled). Without the flag, this line changes nothing.
            if (Array.IndexOf(Environment.GetCommandLineArgs(), OblatePlanetDemo.FlagArg) >= 0)
            {
                gameObject.AddComponent<OblatePlanetDemo>();
                enabled = false;
                return;
            }
            // Round 29 (opt-in): launched with VoxelPlanetDemo.FlagArg, the cube planet takes the scene instead (the same pattern as
            // round 26). Without the flag, this line changes nothing.
            if (Array.IndexOf(Environment.GetCommandLineArgs(), VoxelPlanetDemo.FlagArg) >= 0)
            {
                gameObject.AddComponent<VoxelPlanetDemo>();
                enabled = false;
                return;
            }
            _terrain = BrickTerrain.Round10Board();
            _columns.AddRange(BrickTerrain.Round10ColumnsList());
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _world = new BrickWorld(_terrain, _columns);
            WorldBuildMs = watch.Elapsed.TotalMilliseconds;
            _grid = _world.DetailGrid;
            _walker = new BrickWalker(_world, MarkerStart);
            // Round 21: the resume route (EncounterResumeArg) switches the slice on, with the second actor; the default slice's list is
            // the wanderer alone, as before.
            var args = Environment.GetCommandLineArgs();
            _resumeRoute = Array.IndexOf(args, EncounterResumeArg) >= 0;
            if (encounterSlice || _resumeRoute || Array.IndexOf(args, EncounterSliceArg) >= 0)
                _encounters = new BrickEncounters(_walker, UnitActorId, BrickSliceActors.Actors(_resumeRoute),
                                                  new UnavailableEncounterPort()); // round 18: no card-game entry can be called yet
            _boardColumns = new HashSet<BrickChunk>(_columns);
            watch.Restart();
            foreach (var scale in new[] { BrickScale.Fine, BrickScale.Parent, BrickScale.Grandparent })
                _levels[(int)scale] = new BrickScaleLevel(_grid, scale); // derived once: the cells and links never change
            LevelsBuildMs = watch.Elapsed.TotalMilliseconds;
            BuildCubes();
            BuildRingCubes();
            ApplyTerrainVisibility();
            RecomputeHeights();
            BuildHexGrid();
            BuildMarker();
            BuildActorMarkers();   // round 18: only with the encounter slice
            BuildHud();
            BuildEncounterBanner(); // round 18: only with the encounter slice
            ConfigureCamera();
            BuildFarGround();
            // Round 24: the planet layer, opt-in (PlanetArg); without the flag nothing of it exists.
            if (Array.IndexOf(args, PlanetArg) >= 0 && _cam != null)
            {
                _planet = gameObject.AddComponent<BrickPlanetView>();
                _planet.Init(_cam);
            }
            RefreshHud();
        }

        private void BuildCubes()
        {
            var parent = new GameObject("Cubes").transform;
            parent.SetParent(transform, worldPositionStays: false);
            foreach (var cube in _terrain.SortedCubes())
            {
                _terrain.TryGetKind(cube, out var kind);
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = $"Cube {cube.X},{cube.Y},{cube.Z} {kind}";
                go.transform.SetParent(parent, worldPositionStays: true);
                go.transform.position = CubeCentre(cube);
                go.transform.localScale = Vector3.one * CubeEdge; // a real cube, a whole cell: no gaps
                Destroy(go.GetComponent<Collider>());              // picking is a ray against the cube grid, not physics
                var renderer = go.GetComponent<Renderer>();
                PaperMaterials.Paint(renderer, TerrainTint(kind));
                _cubes[cube] = renderer;
            }
        }

        /// The terrain drawn: the fine cubes below the cut at Scale0 (round 14: the board's, one renderer each, and the ring's,
        /// one mesh); at Scale1 and Scale2 that scale's terrain meshes for the cut (round 11), over the board and the ring alike;
        /// at x1..x4 the far ground beyond; from x8 out none of these (the sampled world, OverviewOf, is the whole picture).
        private void ApplyTerrainVisibility()
        {
            bool detail = !IsOverview;
            bool fine = detail && _terrainScale == BrickScale.Fine;
            foreach (var pair in _cubes) pair.Value.enabled = fine && pair.Key.Y < _cut;
            if (_ringCubes != null)
            {
                if (fine) RebuildRingMesh();
                _ringCubes.enabled = fine && _ringMesh != null && _ringMesh.vertexCount > 0;
            }
            RebuildTerrainMeshes();
            if (_farGround != null) _farGround.enabled = detail;
        }

        /// Round 14: the ring's cubes (the detail region off the board) as one mesh: every face of a cube below the cut that no
        /// drawn cube covers (the board's cubes count: they are drawn one by one), a submesh per colour band, flat-shaded. A cube
        /// wears its own kind's tint, the top cube of open ground its height band's (BrickOverviewTerrain.BandOf), so low ground is
        /// the board's own sand and the board and the ring read as one terrain. Rebuilt when the cut changes.
        private void RebuildRingMesh()
        {
            if (_ringMeshCut == _cut && _ringMesh != null) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var t = _world.DetailTerrain;
            var (minC, maxC, minR, maxR) = _world.DetailRange;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var subs = new List<int>[BrickOverviewTerrain.BandCount];
            for (int b = 0; b < subs.Length; b++) subs[b] = new List<int>();
            bool Drawn(int x, int y, int z) => y < _cut && t.IsSolid(x, y, z) &&
                                               _world.IsDetail(BrickChunkLayout.ChunkOf(new BrickCell(x, z)));
            var dirs = new[] { (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, 1, 0) };
            for (int r = minR; r <= maxR; r++)
                for (int c = minC; c <= maxC; c++)
                {
                    var column = new BrickChunk(c, r);
                    if (_world.IsBoard(column)) continue;
                    int floor = _world.ExtensionFloor(column);
                    var topBand = BrickOverviewTerrain.BandOf(_world.ExtensionKind(column), floor);
                    foreach (var cell in BrickChunkLayout.CellsOf(column))
                        for (int y = 0; y < Math.Min(floor, _cut); y++)
                        {
                            t.TryGetKind(new BrickCube(cell.X, y, cell.Z), out var kind);
                            var band = y == floor - 1 ? topBand : BrickOverviewTerrain.BandOf(kind, 0);
                            foreach (var (dx, dy, dz) in dirs)
                            {
                                if (Drawn(cell.X + dx, y + dy, cell.Z + dz)) continue;
                                AddCubeFace(vertices, normals, subs[(int)band], cell.X, y, cell.Z, dx, dy, dz);
                            }
                        }
                }
            if (_ringMesh == null) _ringMesh = new Mesh { name = "Ring cubes" };
            _ringMesh.Clear();
            _ringMesh.indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            _ringMesh.SetVertices(vertices);
            _ringMesh.SetNormals(normals);
            _ringMesh.subMeshCount = subs.Length;
            for (int b = 0; b < subs.Length; b++) _ringMesh.SetTriangles(subs[b], b);
            _ringMesh.RecalculateBounds();
            _ringMeshCut = _cut;
            RingMeshBuildMs = watch.Elapsed.TotalMilliseconds;
        }

        /// One unit face of the cube at (x, y, z) facing (dx, dy, dz), wound to face outward.
        private static void AddCubeFace(List<Vector3> v, List<Vector3> n, List<int> tri, int x, int y, int z, int dx, int dy, int dz)
        {
            var normal = new Vector3(dx, dy, dz);
            Vector3 c = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) + normal * 0.5f;
            Vector3 u = dy != 0 ? Vector3.right : dx != 0 ? Vector3.forward : Vector3.right;
            Vector3 w = Vector3.Cross(normal, u);
            int i = v.Count;
            v.Add((c - 0.5f * u - 0.5f * w) * Pitch); v.Add((c + 0.5f * u - 0.5f * w) * Pitch);
            v.Add((c + 0.5f * u + 0.5f * w) * Pitch); v.Add((c - 0.5f * u + 0.5f * w) * Pitch);
            for (int k = 0; k < 4; k++) n.Add(normal);
            bool flip = Vector3.Dot(Vector3.Cross(v[i + 1] - v[i], v[i + 2] - v[i]), normal) < 0;
            if (flip) { tri.Add(i); tri.Add(i + 2); tri.Add(i + 1); tri.Add(i); tri.Add(i + 3); tri.Add(i + 2); }
            else { tri.Add(i); tri.Add(i + 1); tri.Add(i + 2); tri.Add(i); tri.Add(i + 2); tri.Add(i + 3); }
        }

        private void BuildRingCubes()
        {
            var go = new GameObject("Ring cubes");
            go.transform.SetParent(transform, worldPositionStays: false);
            go.AddComponent<MeshFilter>();
            _ringCubes = go.AddComponent<MeshRenderer>();
            _ringCubes.shadowCastingMode = ShadowCastingMode.Off;
            PaintBands(_ringCubes);
            RebuildRingMesh();
            go.GetComponent<MeshFilter>().sharedMesh = _ringMesh;
        }

        /// Round 14: the far ground at x1..x4: x32's sampled world (spacing 8, six x32 hexes either side), every triangle whose
        /// centre lies in the detail region left out (that ground is drawn in cubes or round-11 meshes). Scenery and a place to
        /// point: a click on it moves the unit there like any other ground.
        private void BuildFarGround()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var focus = SampleCentre;
            _farCx = focus.x / Pitch;
            _farCz = focus.z / Pitch;
            _farGrid = BrickOverviewTerrain.BuildFarGrid(_world, _farCx, _farCz);
            var go = new GameObject("Far ground");
            go.transform.SetParent(transform, worldPositionStays: false);
            go.AddComponent<MeshFilter>().sharedMesh = GroundMesh(_farGrid, "Far ground");
            _farGround = go.AddComponent<MeshRenderer>();
            _farGround.shadowCastingMode = ShadowCastingMode.Off;
            PaintBands(_farGround);
            _farGround.enabled = !IsOverview;
            FarGroundBuildMs = watch.Elapsed.TotalMilliseconds;
        }

        /// Round 15: the far ground's half-width (cubes): x32's spacing times the samples either side of its centre.
        public static double FarGroundHalfWidth => BrickOverviewTerrain.Spacing(BrickOverviewTerrain.FarStep) * BrickOverviewTerrain.SamplesPerHalfWidth;

        /// Round 15: the sampled ground round the focus is rebuilt once the focus has moved more than a quarter of its half-width
        /// from where it was sampled (BrickPan.NeedsResample): the far ground at x1..x4, the overview step's world from x8. The
        /// sampling lattice is snapped to the spacing, so the ground already drawn keeps its heights. Then everything drawn at
        /// heights (the marker, the routes, the hex lines, the labels) is redone. A view: the walker is never read or changed.
        private void EnsureGroundAroundFocus()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (!ResampleGroundIfNeeded()) return;
            RecomputeHeights();
            if (MarkerAnimating) ReprojectAnimation();
            PlaceMarker();
            RebuildGrid();
            RedrawOrder();
            ShowPlaceLabels();
            watch.Stop();
            LastResampleMs = watch.Elapsed.TotalMilliseconds;
        }

        /// Round 15: rebuilds the ground on screen round the focus when the focus has left the middle of what was sampled (the
        /// overview step's world from x8, the far ground at x1..x4); true when it did. The caller redraws what sits on it.
        private bool ResampleGroundIfNeeded()
        {
            var focus = SampleCentre;
            double fx = focus.x / Pitch, fz = focus.z / Pitch;
            if (IsOverview)
            {
                if (!_overview.TryGetValue(_visualStep, out var step) ||
                    !BrickPan.NeedsResample(fx, fz, step.CentreX, step.CentreZ, OverviewHalfWidth(_visualStep))) return false;
                ClearHover();
                ClearOverviewHover();
                _overview.Remove(_visualStep);
                var fresh = OverviewOf(_visualStep);
                _overviewGround.GetComponent<MeshFilter>().sharedMesh = fresh.Ground;
                SetSegments(_overviewLines, fresh.VisualSegments, OverviewLineWidth(_visualStep), caps: true);
                if (step.Ground != null) Destroy(step.Ground);
            }
            else
            {
                if (_farGrid == null || !BrickPan.NeedsResample(fx, fz, _farCx, _farCz, FarGroundHalfWidth)) return false;
                ClearHover();
                _farPoint = null;
                _farCx = fx;
                _farCz = fz;
                _farGrid = BrickOverviewTerrain.BuildFarGrid(_world, _farCx, _farCz);
                var filter = _farGround.GetComponent<MeshFilter>();
                var old = filter.sharedMesh;
                filter.sharedMesh = GroundMesh(_farGrid, "Far ground");
                if (old != null) Destroy(old);
            }
            GroundResamples++;
            return true;
        }

        /// Round 15: an overview step's sampled half-width (cubes).
        public static double OverviewHalfWidth(int k) => BrickOverviewTerrain.Spacing(k) * BrickOverviewTerrain.SamplesPerHalfWidth;

        /// Whether a point (cubes) lies in the detail region (the board and its ring).
        public bool InDetail(double x, double z) =>
            _world.IsDetail(BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(x), (int)Math.Floor(z))));

        private static Mesh GroundMesh(OverviewGrid grid, string name)
        {
            var mesh = new Mesh { name = name };
            var vertices = new Vector3[grid.PointCount];
            for (int i = 0; i < grid.PointCount; i++)
            {
                var (x, y, z) = grid.Point(i);
                vertices[i] = new Vector3((float)x, (float)y, (float)z) * Pitch;
            }
            mesh.indexFormat = vertices.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = vertices;
            mesh.subMeshCount = BrickOverviewTerrain.BandCount;
            for (int b = 0; b < BrickOverviewTerrain.BandCount; b++) mesh.SetTriangles(grid.TrianglesByBand[b], b);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void PaintBands(MeshRenderer renderer)
        {
            renderer.sharedMaterials = Enumerable.Repeat(PaperMaterials.Base, BrickOverviewTerrain.BandCount).ToArray();
            if (_kindBlock == null) _kindBlock = new MaterialPropertyBlock();
            for (int b = 0; b < BrickOverviewTerrain.BandCount; b++)
            {
                renderer.GetPropertyBlock(_kindBlock, b);
                _kindBlock.SetColor("_BaseColor", BandColor((BrickOverviewTerrain.Band)b));
                _kindBlock.SetColor("_Color", BandColor((BrickOverviewTerrain.Band)b));
                renderer.SetPropertyBlock(_kindBlock, b);
            }
        }

        /// Round 11: the terrain of the coarse scale drawn now, at the cut, as Unity meshes: one per cube (BrickScaleMesh
        /// .ByCube), a submesh per terrain kind on the shared PaperLit material, each coloured through its own property
        /// block. Flat-shaded: every triangle has its own corners. Rebuilt when the scale drawn or the cut changes.
        private void RebuildTerrainMeshes()
        {
            (BrickScale, int)? want = _terrainScale == BrickScale.Fine || IsOverview ? ((BrickScale, int)?)null : (_terrainScale, _cut);
            if (Nullable.Equals(want, _terrainMeshesFor)) return;
            foreach (var r in _terrainMeshes.Values)
            {
                r.enabled = false;
                Destroy(r.GetComponent<MeshFilter>().sharedMesh);
                Destroy(r.gameObject);
            }
            _terrainMeshes.Clear();
            _terrainMeshesFor = want;
            if (!want.HasValue) return;
            if (_terrainMeshParent == null)
            {
                _terrainMeshParent = new GameObject("Terrain meshes").transform;
                _terrainMeshParent.SetParent(transform, worldPositionStays: false);
            }
            var mesh = MeshOf(want.Value.Item1, want.Value.Item2);
            if (_kindBlock == null) _kindBlock = new MaterialPropertyBlock();
            foreach (var pair in mesh.ByCube.OrderBy(p => p.Key.Tier).ThenBy(p => p.Key.Row).ThenBy(p => p.Key.Column))
            {
                var kinds = pair.Value.Select(i => mesh.Triangles[i].Kind).Distinct().OrderBy(k => (int)k).ToList();
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var submeshes = new List<List<int>>();
                foreach (var kind in kinds)
                {
                    var indices = new List<int>();
                    foreach (int i in pair.Value)
                    {
                        var t = mesh.Triangles[i];
                        if (t.Kind != kind) continue;
                        var (nx, ny, nz) = t.Normal;
                        var n = new Vector3((float)nx, (float)ny, (float)nz).normalized;
                        foreach (var (x, y, z) in new[] { (t.AX, t.AY, t.AZ), (t.BX, t.BY, t.BZ), (t.CX, t.CY, t.CZ) })
                        {
                            indices.Add(vertices.Count);
                            vertices.Add(new Vector3((float)x, (float)y, (float)z) * Pitch);
                            normals.Add(n);
                        }
                    }
                    submeshes.Add(indices);
                }
                var unityMesh = new Mesh { name = $"Terrain {pair.Key}" };
                unityMesh.SetVertices(vertices);
                unityMesh.SetNormals(normals);
                unityMesh.subMeshCount = submeshes.Count;
                for (int k = 0; k < submeshes.Count; k++) unityMesh.SetTriangles(submeshes[k], k);
                unityMesh.RecalculateBounds();
                var go = new GameObject($"Terrain {BrickScales.NameOf(want.Value.Item1)} cube {pair.Key}");
                go.transform.SetParent(_terrainMeshParent, worldPositionStays: false);
                go.AddComponent<MeshFilter>().sharedMesh = unityMesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = Enumerable.Repeat(PaperMaterials.Base, submeshes.Count).ToArray();
                for (int k = 0; k < kinds.Count; k++)
                {
                    renderer.GetPropertyBlock(_kindBlock, k);
                    _kindBlock.SetColor("_BaseColor", TerrainTint(kinds[k]));
                    _kindBlock.SetColor("_Color", TerrainTint(kinds[k]));
                    renderer.SetPropertyBlock(_kindBlock, k);
                }
                _terrainMeshes[pair.Key] = renderer;
            }
        }

        /// The colour a terrain mesh renderer draws a submesh in (what RebuildTerrainMeshes set).
        public static Color SubmeshColor(Renderer renderer, int index)
        {
            if (_kindBlock == null) _kindBlock = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_kindBlock, index);
            return _kindBlock.GetColor("_BaseColor");
        }

        /// Where every walkable cell is drawn at the active scale and cut: its floor at Scale0, else the height of its
        /// drawn top at its column's centre (BrickScaleMesh.CentreHeightOf).
        private void RecomputeHeights()
        {
            _heights = new Dictionary<WalkCell, double>();
            var mesh = MeshOf(ActiveScale, _cut);
            foreach (var cell in _grid.Cells)
                _heights[cell] = mesh != null && IsShown(cell) ? mesh.CentreHeightOf(cell) : cell.Floor;
        }

        /// Terrain meshes (cubes' meshes) drawn now, and their triangles.
        public int TerrainMeshesDrawn => _terrainMeshes.Values.Count(r => r.enabled);
        public int TerrainTrianglesDrawn => _terrainScale == BrickScale.Fine ? 0 : ActiveMesh.Triangles.Count;

        /// PRESENTATION: the cell outlines as three meshes (level, step, ledge), then three highlight meshes, empty
        /// until something is hovered or refused.
        private void BuildHexGrid()
        {
            var parent = new GameObject("Hex grid").transform;
            parent.SetParent(transform, worldPositionStays: false);
            _gridLevel = MakeLineMesh(parent, "Grid level", GridLineColor);
            _gridStep = MakeLineMesh(parent, "Grid step", GridLineColor);
            _gridLedge = MakeLineMesh(parent, "Grid ledge", GridLineColor);
            _neighbourHexes = MakeLineMesh(parent, "Neighbour hexes", NeighbourHexColor);
            _hoverHex = MakeLineMesh(parent, "Hovered hex", HoverHexColor);
            _refusedHex = MakeLineMesh(parent, "Refused hex", RefusedColor);
            _belowLines = MakeLineMesh(parent, "Scale below", BelowLineColor);
            _cellLines = MakeLineMesh(parent, "Coarse cells", GridLineColor);
            _cubeHighlight = MakeLineMesh(parent, "Hovered cube", HoverHexColor);
            _pathLine = MakeLineMesh(parent, "Planned path", PathColor);
            _pathLineLater = MakeLineMesh(parent, "Planned path, later turns", RefusedColor);
            _orderLine = MakeLineMesh(parent, "Committed route (order)", OrderColor);
            _pathLineUnder = MakeLineMesh(parent, "Planned path, under a floor above (x8 out)", UnderColor);
            RebuildGrid();
        }

        /// Draws the outlines of the cells the cutaway shows, for the active scale. Scale0: each fine edge once, at its
        /// own cell's floor, styled (round 8). Scale1: the parents' glyphs, black, laid on the drawn floors (round 11:
        /// following the terrain mesh, BrickScaleMesh.Drape). Scale2: the grandparents' glyphs, black. Round 12: the
        /// scale below's thin teal glyphs are no longer drawn under them.
        private void RebuildGrid()
        {
            var scale = ActiveScale;
            _gridEdges.Clear();
            _belowSegments.Clear();
            _cellSegments.Clear();
            if (IsOverview) { } // round 13: at x8 and up the overview draws the step's own hexes over the board
            else if (scale == BrickScale.Fine) _gridEdges.AddRange(_grid.OutlineEdges(IsShown));
            else
            {
                // Round 12 (owner: "I don't need to see the lower hex layer as sort of a bluish imprint underneath"): only
                // this scale's own hexagons are drawn; the scale below's teal lines are gone.
                var mesh = MeshOf(scale, _cut);
                _cellSegments.AddRange(mesh.Drape(LevelOf(scale)));
            }
            var level = new List<(Vector3, Vector3)>();
            var step = new List<(Vector3, Vector3)>();
            var ledge = new List<(Vector3, Vector3)>();
            foreach (var e in _gridEdges)
            {
                if (e.Style == WalkEdgeStyle.Level) AddEdge(level, e.Edge, e.Cell.Floor, 0f, dashed: false);
                else if (e.Style == WalkEdgeStyle.Step) AddEdge(step, e.Edge, e.Cell.Floor, StepLift, dashed: true);
                else AddEdge(ledge, e.Edge, e.Cell.Floor, LedgeLift, dashed: false);
            }
            SetSegments(_gridLevel, level, GridLineWidth, caps: true);
            SetSegments(_gridStep, step, GridLineWidth, caps: false);
            SetSegments(_gridLedge, ledge, LedgeLineWidth, caps: true);
            SetRibbons(_belowLines, _belowSegments, BelowLineWidth(scale), BelowLift);
            SetRibbons(_cellLines, _cellSegments, CellLineWidth(scale), CellLift);
        }

        /// Round 11: a line laid on the terrain as drawn: lifted along the surface's normal by the outline lift plus
        /// `lift`, in world units, with that normal.
        public static (Vector3 a, Vector3 b, Vector3 n) RibbonOf(SurfaceSegment s, float lift)
        {
            var n = new Vector3((float)s.NX, (float)s.NY, (float)s.NZ);
            var off = n * (OverlayLift + lift);
            return (new Vector3((float)s.AX, (float)s.AY, (float)s.AZ) * Pitch + off, new Vector3((float)s.BX, (float)s.BY, (float)s.BZ) * Pitch + off, n);
        }

        /// One quad per segment lying in the surface it follows (its side is perpendicular to both the line and the
        /// surface's normal), facing along that normal, running half a width past both ends so joints have no notch.
        private static void SetRibbons(MeshRenderer renderer, IReadOnlyList<SurfaceSegment> segments, float width, float lift)
        {
            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            float half = width * 0.5f;
            foreach (var seg in segments)
            {
                var (a, b, n) = RibbonOf(seg, lift);
                var along = (b - a).normalized;
                var side = Vector3.Cross(n, along).normalized * half;
                var cap = along * half;
                var v = new[] { a - cap + side, b + cap + side, b + cap - side, a - cap - side };
                bool flip = Vector3.Dot(Vector3.Cross(v[1] - v[0], v[2] - v[0]), n) < 0;
                int i = vertices.Count;
                vertices.AddRange(v);
                for (int k = 0; k < 4; k++) normals.Add(n);
                if (flip) { triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 1); triangles.Add(i); triangles.Add(i + 3); triangles.Add(i + 2); }
                else { triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3); }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            renderer.enabled = vertices.Count > 0;
        }

        /// Round 11: the lit cube's twelve edges as thin square prisms (`width` thick, each running half a width past
        /// both ends so the corners close), so the cube reads as a cube from any angle, not as a flat outline.
        private static void SetPrisms(MeshRenderer renderer, IReadOnlyList<((double x, double y, double z) a, (double x, double y, double z) b)> edges, float width)
        {
            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            float half = width * 0.5f;
            foreach (var (ea, eb) in edges)
            {
                var a = new Vector3((float)ea.x, (float)ea.y, (float)ea.z) * Pitch;
                var b = new Vector3((float)eb.x, (float)eb.y, (float)eb.z) * Pitch;
                var along = (b - a).normalized;
                var u = Vector3.Cross(along, Mathf.Abs(along.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
                var w = Vector3.Cross(along, u).normalized;
                a -= along * half;
                b += along * half;
                // Four long sides, then the two ends.
                foreach (var (d, e) in new[] { (u, w), (w, -u), (-u, -w), (-w, u) })
                {
                    var corners = new[] { a + (d + e) * half, b + (d + e) * half, b + (d - e) * half, a + (d - e) * half };
                    AddFace(corners, d);
                }
                AddFace(new[] { a + (u + w) * half, a + (u - w) * half, a + (-u - w) * half, a + (-u + w) * half }, -along);
                AddFace(new[] { b + (u + w) * half, b + (-u + w) * half, b + (-u - w) * half, b + (u - w) * half }, along);
            }
            void AddFace(Vector3[] c, Vector3 n)
            {
                int i = vertices.Count;
                vertices.AddRange(c);
                for (int k = 0; k < 4; k++) normals.Add(n);
                bool flip = Vector3.Dot(Vector3.Cross(c[1] - c[0], c[2] - c[0]), n) < 0;
                if (flip) { triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 1); triangles.Add(i); triangles.Add(i + 3); triangles.Add(i + 2); }
                else { triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3); }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            renderer.enabled = vertices.Count > 0;
        }

        /// The centre of a cell's hexagon at a display height, raised by the outline lift plus `lift`.
        public static Vector3 CellCentreAt(WalkCell cell, double height, float lift = 0f)
        {
            var c = BrickHexGrid.Centre3(cell.Column);
            return new Vector3((float)BrickHexGrid.ToWorld(c.X3), (float)height * Pitch + OverlayLift + lift, (float)BrickHexGrid.ToWorld(c.Z3));
        }

        /// One edge as line segments at a floor: one segment, or DashesPerEdge dashes centred in equal parts.
        public static void AddEdge(List<(Vector3, Vector3)> segments, HexEdge3 edge, int floor, float lift, bool dashed)
        {
            var a = HexPointAt(edge.A, floor, lift);
            var b = HexPointAt(edge.B, floor, lift);
            if (!dashed)
            {
                segments.Add((a, b));
                return;
            }
            float half = 0.5f * DashFill / DashesPerEdge;
            for (int k = 0; k < DashesPerEdge; k++)
            {
                float mid = (k + 0.5f) / DashesPerEdge;
                segments.Add((Vector3.Lerp(a, b, mid - half), Vector3.Lerp(a, b, mid + half)));
            }
        }

        private static MeshRenderer MakeLineMesh(Transform parent, string name, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.AddComponent<MeshFilter>().sharedMesh = new Mesh { name = name };
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off; // flat lines floating above the cubes: no shadows
            renderer.receiveShadows = false;
            PaperMaterials.Paint(renderer, color);
            renderer.enabled = false;
            return renderer;
        }

        /// One flat quad per segment, width wide, normal up. With caps, a quad runs half a width past both ends,
        /// so continuous lines meeting at a hexagon vertex join without a notch; dashes have no caps.
        private static void SetSegments(MeshRenderer renderer, List<(Vector3 a, Vector3 b)> segments, float width, bool caps)
        {
            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            float half = width * 0.5f;
            foreach (var (a, b) in segments)
            {
                var along = (b - a).normalized;
                var cap = caps ? along * half : Vector3.zero;
                var side = new Vector3(-along.z, 0f, along.x) * half;
                int i = vertices.Count;
                vertices.Add(a - cap + side);
                vertices.Add(b + cap + side);
                vertices.Add(b + cap - side);
                vertices.Add(a - cap - side);
                for (int k = 0; k < 4; k++) normals.Add(Vector3.up);
                // Clockwise seen from above, so the face points up.
                triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
                triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3);
            }
            mesh.Clear();
            // Round 13: the overview's dashed gameplay lines run past 65,535 vertices at x32 and x64 (a measured count, in
            // the report): such a mesh needs 32-bit indices. Every earlier line mesh stays well under, with 16-bit indices.
            mesh.indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            renderer.enabled = vertices.Count > 0;
        }

        /// The movement demo's one marker: a flat purple disc standing on its cell's centre, at its floor.
        private void BuildMarker()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Marker";
            go.transform.SetParent(transform, worldPositionStays: true);
            Destroy(go.GetComponent<Collider>());
            go.transform.localScale = new Vector3(MarkerDiameter, MarkerHeight * 0.5f, MarkerDiameter); // Unity's cylinder is 2 tall
            _marker = go.GetComponent<Renderer>();
            _marker.shadowCastingMode = ShadowCastingMode.Off;
            PaperMaterials.Paint(_marker, MarkerColor);
            PlaceMarker();
        }

        /// The marker on the unit's cell (round 14: scaled for legibility from x8 out). While it is animating along the part of
        /// the route just walked, the animation places it each frame and calls this when it ends.
        private void PlaceMarker()
        {
            float scale = LegibilityScale(_visualStep);
            _marker.transform.localScale = new Vector3(MarkerDiameter, MarkerHeight * 0.5f, MarkerDiameter) * scale;
            if (!MarkerAnimating) _marker.transform.position = MarkerPoint(_walker.Position);
            ShowMarkerIfShown();
            PlaceActorMarkers(); // round 18: the other actors follow every redraw the unit's marker does
        }

        /// Round 18: the wanderer, a gold pillar standing on its cell (only with the encounter slice). It never moves. Round 21: with
        /// the resume route, the second actor too, a sky-blue pillar on its cell.
        private void BuildActorMarkers()
        {
            if (_encounters == null) return;
            _wandererMarker = BuildActorPillar(WandererId, WandererColor);
            if (_resumeRoute) _secondMarker = BuildActorPillar(BrickSliceActors.SecondId, SecondActorColor);
            PlaceActorMarkers();
        }

        private Renderer BuildActorPillar(ActorId id, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Actor " + id;
            go.transform.SetParent(transform, worldPositionStays: true);
            Destroy(go.GetComponent<Collider>());
            var pillar = go.GetComponent<Renderer>();
            pillar.shadowCastingMode = ShadowCastingMode.Off;
            PaperMaterials.Paint(pillar, color);
            return pillar;
        }

        /// Round 18: like the unit's marker: scaled for legibility from x8 out, drawn only while its floor is shown.
        private void PlaceActorMarkers()
        {
            PlaceActorPillar(_wandererMarker, WandererCell);
            PlaceActorPillar(_secondMarker, BrickSliceActors.SecondCell); // round 21: the resume route only (null otherwise)
        }

        private void PlaceActorPillar(Renderer pillar, WalkCell cell)
        {
            if (pillar == null) return;
            pillar.transform.localScale = new Vector3(ActorDiameter, ActorHeight * 0.5f, ActorDiameter) * LegibilityScale(_visualStep);
            pillar.transform.position = ActorPoint(cell);
            pillar.enabled = IsOverview || IsShown(cell);
        }

        /// Where the marker stands on a cell at the step on screen: the cell's centre at its drawn height, lifted.
        public Vector3 MarkerPoint(WalkCell cell) =>
            CellCentreAt(cell, DisplayHeightOf(cell), (MarkerLift + MarkerHeight * 0.5f) * LegibilityScale(_visualStep));

        /// VIEW: the marker is drawn only while its floor is shown; above the cutaway it would float over
        /// whatever lies below, looking like it stands there. (From x8 out there are no cubes to cut: always drawn.)
        private void ShowMarkerIfShown()
        {
            _marker.enabled = IsOverview || IsShown(_walker.Position);
            if (!RefusalFlashActive) PaperMaterials.SetColor(_marker, IsOverview && IsBeneath(_walker.Position) ? UnderMarkerColor : MarkerColor);
        }

        /// Round 14 review (Codex 4): the marker from x8 out while the unit stands under another floor: a darker purple.
        public static readonly Color UnderMarkerColor = new Color(0.22f, 0.05f, 0.28f);

        private void ConfigureCamera()
        {
            _cam = Camera.main;
            if (_cam == null) return;
            _cam.fieldOfView = 60f;
            // Round 10: frame the round-8 scene, the landmark, exactly as rounds 8 and 9 framed their whole board (the
            // middle of its lowest chunk tier); the bigger board spreads round it.
            LandmarkFrame(out var centre, out float depth);
            _zoom = gameObject.AddComponent<ScaleZoomController>();
            // Round 12 (owner: "when I scroll in, I'm scrolling up ... When I'm scrolling back, I'm scrolling out to a larger
            // scale"): this scene reads the wheel itself, inverted (HandleWheel), and drives the controller's SetScale. The
            // controller's own wheel reading is switched off here; its code, and the food game that uses it, are unchanged.
            _zoom.enabled = false;
            _pivot = centre;
            _zoom.OnScaleChanged += level =>
            {
                CaptureZoomPose(); // the zoom controller has just put the camera at its pose for this scale
                KeepFocus();       // round 15: a moved view keeps its focus in the middle
                if (level == ScaleLevel.Scale2)
                {
                    _scale2BasePos = _basePos;   // round 13: the overview's poses are this one's offset, doubled per step
                    _scale2BaseRot = _baseRot;
                    _haveScale2Pose = true;
                }
                if (IsOverview) HideOverview();  // a scale set straight on the controller leaves the overview too
                _visualStep = StepOf(level);
                ApplyOrbit();
                AfterScaleChange(level);
            };
            // Scale0 sits at 1.5 x span above and 0.85 x span back, which frames a board this deep.
            _zoom.Configure(_cam, centre, depth / 1.5f);
            CaptureZoomPose();
            _defaultNear = _cam.nearClipPlane;
            _defaultFar = _cam.farClipPlane;
        }

        private static int StepOf(ScaleLevel level) => level == ScaleLevel.Scale0 ? 0 : level == ScaleLevel.Scale1 ? 1 : 2;
        private static ScaleLevel LevelOfStep(int k) => k <= 0 ? ScaleLevel.Scale0 : k == 1 ? ScaleLevel.Scale1 : ScaleLevel.Scale2;

        /// What a scale change redraws (rounds 10-12, unchanged): the old scale's highlights and flash go, the terrain,
        /// heights, marker, grid and HUD are redone for the new one.
        private void AfterScaleChange(ScaleLevel level)
        {
            _viewOverride = null;
            // A running refusal flash ends here, as it does on a cut: its red fine outline must not ride into a coarse
            // scale, where the one lit cube is the only highlight (round 11 review, both reviewers).
            if (RefusalFlashActive) EndRefusalFlash();
            ClearHover();      // the highlights belong to the old scale's cells; Update hovers again this frame
            SetTerrainScale(ScaleFor(level));
            ApplyTerrainVisibility(); // round 14: back from x8, the detail and the far ground are drawn again
            ResampleGroundIfNeeded(); // round 15: the far ground round the focus, wherever the pan has left it
            RecomputeHeights();
            if (MarkerAnimating) ReprojectAnimation();
            PlaceMarker();
            RebuildGrid();
            RedrawOrder();
            ShowPlaceLabels();
            RefreshHud();
        }

        /// Round 13, VIEW: one wheel notch is one visual step, x2 out or /2 in (owner: "1, then 2, then 4, 8, 16, 32, 64, 128").
        /// Steps 0, 1, 2 go through the zoom controller exactly as in round 12 (its poses, its event); from x4 the next notch
        /// out enters the overview at x8, then x16 .. x128 (ShowOverviewStep); in again, back step by step to x4
        /// (LeaveOverview), returning to exactly the x4 pose. A view: the walker is never read or changed.
        private void StepVisual(int delta)
        {
            if (_planet != null && _haveScale2Pose)
            {
                // Round 24: with the planet on, a notch out at x128 (or any notch while beyond it) steps the planet zoom instead.
                if (_planetStep > 0 || (delta > 0 && _visualStep == BrickScaleLadder.TopVisualStep && _pendingInward == 0))
                {
                    StepPlanet(delta);
                    return;
                }
                // Round 24 review (Codex 1): while the camera is still gliding down to x128, or notches in already wait, a notch in waits
                // too (and a notch out takes one back): the glide is never cut short and the view never jumps from orbit to the board.
                if (_planetZoom > BrickScaleLadder.TopVisualStep || _pendingInward > 0)
                {
                    _pendingInward = Mathf.Clamp(_pendingInward - delta, 0, _visualStep);
                    return;
                }
            }
            StepVisualLadder(delta);
        }

        /// One step of the board's own ladder (round 13's rule, unchanged; split out in round 24 so the queued notches take it too).
        private void StepVisualLadder(int delta)
        {
            int k = Mathf.Clamp(_visualStep + delta, 0, BrickScaleLadder.TopVisualStep);
            if (k == _visualStep) return;
            int was = _visualStep;
            // Round 15: zooming over a moved view keeps its focus where it is (home, unmoved, zooms as round 14 did).
            _keepFocus = ViewAtHome ? (Vector3?)null : OrbitPivot;
            try { StepVisualTo(k, was); }
            finally { _keepFocus = null; }
        }

        private void StepVisualTo(int k, int was)
        {
            if (k < BrickScaleLadder.InteractiveVisualSteps && was < BrickScaleLadder.InteractiveVisualSteps)
                _zoom.SetScale(LevelOfStep(k));
            else if (k >= BrickScaleLadder.InteractiveVisualSteps && _haveScale2Pose)
                ShowOverviewStep(k);
            else if (k < BrickScaleLadder.InteractiveVisualSteps)
                LeaveOverview();
        }

        /// The camera pose of an overview step: the x4 pose's offset from the pivot times 2^(k - 2), same aim.
        public Vector3 OverviewPosePosition(int k) => _pivot + (_scale2BasePos - _pivot) * (1 << (k - 2));

        /// Round 24: the same rule at a continuous zoom exponent z (the planet glide): x4's offset from the pivot times 2^(z - 2), same aim.
        public Vector3 PlanetPosePosition(double z) => _pivot + (_scale2BasePos - _pivot) * (float)Math.Pow(2.0, z - 2.0);

        /// Round 24: one wheel notch beyond x128 (planet on): the planet step asked for moves by one (8..TopPlanetStep; back to x128
        /// below 8). The camera then glides there (AdvancePlanetZoom). A view: the walker is never read or changed.
        private void StepPlanet(int delta)
        {
            int current = _planetStep > 0 ? _planetStep : BrickScaleLadder.TopVisualStep;
            int target = Mathf.Clamp(current + delta, BrickScaleLadder.TopVisualStep, TopPlanetStep);
            if (target == current) return;
            if (_planetStep == 0)
            {
                // Leaving x128 for the planet: nothing is hovered beyond it.
                if (RefusalFlashActive) EndRefusalFlash();
                ClearHover();
                ClearOverviewHover();
            }
            _planetStep = target > BrickScaleLadder.TopVisualStep ? target : 0;
            RefreshHud();
        }

        /// Round 24 review (Codex 1): once the glide has brought the camera down to x128, the notches in that waited are taken one a
        /// frame, each exactly one board step, as the wheel would take them.
        private void DrainPendingInward()
        {
            if (_pendingInward <= 0 || _planetStep > 0 || _planetZoom != BrickScaleLadder.TopVisualStep) return;
            _pendingInward--;
            StepVisualLadder(-1);
        }

        /// Round 24: the glide. Every frame the zoom exponent moves towards the step asked for at PlanetZoomRate doublings a second and
        /// the camera is placed at that exponent's pose, so the picture crosses every scale in between. Back at exactly x128 the pose
        /// is x128's own (OverviewPosePosition), bit for bit.
        private void AdvancePlanetZoom(float dt)
        {
            double goal = _planetStep > 0 ? _planetStep : BrickScaleLadder.TopVisualStep;
            if (_planetZoom == goal) return;
            double move = PlanetZoomRate * Math.Max(dt, 1e-3);
            _planetZoom = Math.Abs(goal - _planetZoom) <= move ? goal : _planetZoom + Math.Sign(goal - _planetZoom) * move;
            PlanetGlideFrames++;
            _basePos = _planetZoom == BrickScaleLadder.TopVisualStep ? OverviewPosePosition(BrickScaleLadder.TopVisualStep) : PlanetPosePosition(_planetZoom);
            _baseRot = _scale2BaseRot;
            ApplyOrbit();
            if (_planetZoom == goal) RefreshHud();
        }
        public Quaternion OverviewPoseRotation => _scale2BaseRot;

        /// Round 13 review (Codex): one Stopwatch over the whole step change (build on a first visit, line meshes, redraw):
        /// a spot measurement of the work the wheel notch triggers on this side of the renderer, not a frame time.
        public double LastStepChangeMs { get; private set; }

        private void ShowOverviewStep(int k)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ShowOverviewStepTimed(k);
            watch.Stop();
            LastStepChangeMs = watch.Elapsed.TotalMilliseconds;
        }

        private void ShowOverviewStepTimed(int k)
        {
            var step = OverviewOf(k); // built on the first visit (and timed once)
            _visualStep = k;
            _viewOverride = null;
            if (RefusalFlashActive) EndRefusalFlash();
            ClearHover();
            ClearOverviewHover();
            _basePos = OverviewPosePosition(k);
            _baseRot = _scale2BaseRot;
            KeepFocus(); // round 15: a moved view keeps its focus in the middle
            ApplyOrbit();
            // The far plane grows with the distance (x128 sits about 1,000 cubes out); the near plane stays as it is, so the
            // HUD a capture draws one unit in front of the camera is never clipped (pass 1 of round 13 clipped it).
            float distance = (_basePos - _pivot).magnitude;
            _cam.farClipPlane = Mathf.Max(_defaultFar, 8f * distance);
            _overviewGround.GetComponent<MeshFilter>().sharedMesh = step.Ground;
            _overviewGround.enabled = true;
            SetSegments(_overviewLines, step.VisualSegments, OverviewLineWidth(k), caps: true);
            ApplyTerrainVisibility(); // round 14: no cubes, no round-11 meshes, no far ground: the sampled world is the picture
            RecomputeHeights();
            if (MarkerAnimating) ReprojectAnimation();
            PlaceMarker();
            RebuildGrid();
            RedrawOrder();
            ShowPlaceLabels();
            RefreshHud();
        }

        private void LeaveOverview()
        {
            HideOverview();
            _visualStep = 2;
            _basePos = _scale2BasePos;
            _baseRot = _scale2BaseRot;
            KeepFocus(); // round 15: a moved view keeps its focus in the middle
            ApplyOrbit();
            AfterScaleChange(ScaleLevel.Scale2);
        }

        private void HideOverview()
        {
            ClearOverviewHover();
            if (_overviewGround != null) _overviewGround.enabled = false;
            if (_overviewLines != null) SetSegments(_overviewLines, new List<(Vector3, Vector3)>(), 0f, caps: true);
            if (_cubeHighlight != null)
            {
                _cubeEdges.Clear();
                SetPrisms(_cubeHighlight, _cubeEdges, 0f);
            }
            if (_cam != null)
            {
                _cam.nearClipPlane = _defaultNear;
                _cam.farClipPlane = _defaultFar;
            }
        }

        /// Line widths from x8 out, doubling with the step so they keep their size on screen (as at x4: 0.30).
        public static float OverviewLineWidth(int k) => 0.30f * (1 << (k - 2));
        public static float OverviewCubeWidth(int k) => 0.24f * (1 << (k - 2));
        public static float OverviewHoverHexWidth(int k) => 0.36f * (1 << (k - 2));
        /// Round 14: the drawn size of things that must stay legible as the view widens (the marker, the route): x1 at steps 0..2,
        /// doubling per step from x8 (a marker of 0.8 cubes is 25.6 cubes across at x128, a tenth of that step's hex).
        public static float LegibilityScale(int k) => k <= 2 ? 1f : (float)(1 << (k - 2));
        /// The colour bands of the sampled world and of the ring's cubes (BrickOverviewTerrain.Band): low open ground is the board's
        /// own sand, so the board and the ground round it are one colour; rubble, road and deck keep the board's tints.
        public static Color BandColor(BrickOverviewTerrain.Band band)
        {
            switch (band)
            {
                case BrickOverviewTerrain.Band.Ground: return TerrainTint(BrickTerrainKind.Ground);
                case BrickOverviewTerrain.Band.Upland: return new Color(0.62f, 0.66f, 0.44f);
                case BrickOverviewTerrain.Band.Rock: return TerrainTint(BrickTerrainKind.Rock);
                case BrickOverviewTerrain.Band.Snow: return new Color(0.90f, 0.91f, 0.94f);
                case BrickOverviewTerrain.Band.Rubble: return TerrainTint(BrickTerrainKind.Rubble);
                case BrickOverviewTerrain.Band.Tunnel: return TerrainTint(BrickTerrainKind.Tunnel);
                default: return TerrainTint(BrickTerrainKind.Timber);
            }
        }

        /// Round 13, as round 14 has it: a step's drawing from x8 out, built once: the world sampled at the step's spacing
        /// (BrickOverviewTerrain.BuildGrid: one rule for the board and the world) as one mesh, a submesh per band, and the step's
        /// actionable hexes (ActionableCorners: the level-(k+1) chunk columns), each edge once, draped on the ground in pieces no
        /// longer than a sample. Timed once with a Stopwatch: a spot measurement.
        public OverviewStep OverviewOf(int k)
        {
            // Round 15: sampled round the focus; a step sampled round a focus since left far behind is sampled afresh.
            var focus = SampleCentre;
            double fx = focus.x / Pitch, fz = focus.z / Pitch;
            if (_overview.TryGetValue(k, out var built))
            {
                if (!BrickPan.NeedsResample(fx, fz, built.CentreX, built.CentreZ, OverviewHalfWidth(k))) return built;
                _overview.Remove(k);
                if (built.Ground != null && (_overviewGround == null || _overviewGround.GetComponent<MeshFilter>().sharedMesh != built.Ground)) Destroy(built.Ground);
                GroundResamples++;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var grid = BrickOverviewTerrain.BuildGrid(_world, k, fx, fz);
            var step = new OverviewStep { Step = k, Grid = grid, Ground = GroundMesh(grid, $"World {BrickScaleLadder.VisualName(k)}"), CentreX = fx, CentreZ = fz };
            step.VisualSegments = HexLines(grid, k, out step.VisualHexes);
            watch.Stop();
            step.BuildMs = watch.Elapsed.TotalMilliseconds;
            _overview[k] = step;
            if (_overviewParent == null) BuildOverviewRenderers();
            return step;
        }

        private void BuildOverviewRenderers()
        {
            _overviewParent = new GameObject("Overview").transform;
            _overviewParent.SetParent(transform, worldPositionStays: false);
            var go = new GameObject("Overview ground");
            go.transform.SetParent(_overviewParent, worldPositionStays: false);
            go.AddComponent<MeshFilter>();
            _overviewGround = go.AddComponent<MeshRenderer>();
            _overviewGround.shadowCastingMode = ShadowCastingMode.Off;
            PaintBands(_overviewGround);
            _overviewGround.enabled = false;
            _overviewLines = MakeLineMesh(_overviewParent, "Overview actionable hexes", GridLineColor);
            _overviewHoverHex = MakeLineMesh(_overviewParent, "Overview hovered hex", HoverHexColor);
        }

        /// The drawn ground's height at a point at the step on screen (cubes): from x8 out the step's sampled world; at x1..x4 the
        /// far ground beyond the detail region. NaN where neither is drawn.
        public double DrawnGroundAt(double x, double z)
        {
            if (IsOverview) return ActiveOverview.Grid.HeightAt(x, z);
            return _farGrid != null ? _farGrid.HeightAt(x, z) : double.NaN;
        }

        /// Every actionable hex of step k lying wholly inside the grid, each edge drawn once, in pieces no longer than a sample,
        /// lifted above the ground.
        private List<(Vector3 a, Vector3 b)> HexLines(OverviewGrid grid, int k, out int hexes)
        {
            double x0 = grid.X0, x1 = grid.X1, z0 = grid.Z0, z1 = grid.Z1;
            var lo = BrickScaleLadder.ActionableCellAt(k, x0, z0);
            var hi = BrickScaleLadder.ActionableCellAt(k, x1, z1);
            var seen = new HashSet<(long, long, long, long)>();
            var segments = new List<(Vector3, Vector3)>();
            double lift = 0.15 * grid.Spacing + 0.02;
            hexes = 0;
            for (int row = lo.row - 1; row <= hi.row + 1; row++)
                for (int column = lo.column - 2; column <= hi.column + 2; column++)
                {
                    var corners = BrickScaleLadder.VisualCorners(k, column, row);
                    if (corners.Any(c => c.x < x0 || c.x > x1 || c.z < z0 || c.z > z1)) continue;
                    hexes++;
                    for (int i = 0; i < 6; i++)
                    {
                        var a = corners[i];
                        var b = corners[(i + 1) % 6];
                        long ax = (long)Math.Round(a.x * 24), az = (long)Math.Round(a.z * 24), bx = (long)Math.Round(b.x * 24), bz = (long)Math.Round(b.z * 24);
                        var key = ax < bx || (ax == bx && az <= bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);
                        if (!seen.Add(key)) continue;
                        Drape(grid, a, b, lift, segments);
                    }
                }
            return segments;
        }

        private static void Drape(OverviewGrid grid, (double x, double z) a, (double x, double z) b, double lift, List<(Vector3, Vector3)> segments)
        {
            double length = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
            int pieces = Math.Max(1, (int)Math.Ceiling(length / grid.Spacing));
            Vector3 At(double t)
            {
                double x = a.x + t * (b.x - a.x), z = a.z + t * (b.z - a.z);
                double h = grid.HeightAt(x, z);
                if (double.IsNaN(h)) h = BrickWorld.BaseFloor;
                return new Vector3((float)x, (float)(h + lift), (float)z) * Pitch;
            }
            for (int i = 0; i < pieces; i++) segments.Add((At((double)i / pieces), At((double)(i + 1) / pieces)));
        }

        /// Round 14, PICKING from x8 out: the pointer's ray against the drawn ground (the board is part of it). Then the ONE
        /// actionable cell (BrickScaleLadder.ActionableCellAt) holding the hit, its cube's tier, and where a click would send the unit.
        private OverviewPoint? OverviewPick(Vector2 screen)
        {
            var step = ActiveOverview;
            if (step == null) return null;
            var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            double ox = ray.origin.x / Pitch, oy = ray.origin.y / Pitch, oz = ray.origin.z / Pitch;
            if (!step.Grid.Raycast(ox, oy, oz, ray.direction.x, ray.direction.y, ray.direction.z, 4.0 * _cam.farClipPlane / Pitch,
                                   out double gx, out double gy, out double gz)) return null;
            int k = _visualStep;
            var hit = new Vector3((float)gx, (float)gy, (float)gz);
            var cell = BrickScaleLadder.ActionableCellAt(k, gx, gz);
            var onBoard = _world.IsBoard(BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(gx), (int)Math.Floor(gz))));
            return new OverviewPoint(hit, onBoard, k, cell, BrickScaleLadder.TierAt(k, gy), CentreDestination(k, cell));
        }

        /// Where a click on an actionable cell sends the unit from x8 out (and on the far ground at x1..x4): the walkable top of the
        /// fine column at the cell's centre (BrickScaleLadder.CentreColumn: round 12's centre landing, every step); none outside the world.
        public WalkCell? CentreDestination(int k, (int column, int row) cell)
        {
            var column = BrickScaleLadder.CentreColumn(k, cell.column, cell.row);
            var cells = _world.CellsIn(column);
            return cells.Count > 0 ? cells[cells.Count - 1] : (WalkCell?)null;
        }

        /// Round 14, HOVER from x8 out: the actionable hex under the pointer, ONE chunk: its cube (in the tier holding the point)
        /// and its own outline, orange, nothing finer; with the unit selected, the route to its centre (UpdatePreview).
        private void OverviewHover(Vector2? screen)
        {
            var point = screen.HasValue ? OverviewPick(screen.Value) : null;
            bool same = Nullable.Equals(point, OverviewHovered);
            OverviewHovered = point;
            if (same)
            {
                UpdatePreview();
                return;
            }
            _cubeEdges.Clear();
            var outline = new List<(Vector3, Vector3)>();
            if (point.HasValue)
            {
                var pt = point.Value;
                _cubeEdges.AddRange(BrickScaleLadder.VisualCubeEdges(pt.Step, pt.Visual.column, pt.Visual.row, pt.Tier));
                var corners = BrickScaleLadder.VisualCorners(pt.Step, pt.Visual.column, pt.Visual.row);
                var grid = ActiveOverview.Grid;
                for (int i = 0; i < 6; i++) Drape(grid, corners[i], corners[(i + 1) % 6], 0.2 * grid.Spacing + 0.03, outline);
            }
            SetPrisms(_cubeHighlight, _cubeEdges, OverviewCubeWidth(_visualStep));
            SetSegments(_overviewHoverHex, outline, OverviewHoverHexWidth(_visualStep), caps: true);
            UpdatePreview(redraw: true);
            RefreshHud();
        }

        private void ClearOverviewHover()
        {
            OverviewHovered = null;
            if (_overviewHoverHex != null) SetSegments(_overviewHoverHex, new List<(Vector3, Vector3)>(), 0f, caps: true);
        }

        /// The round-8 scene's footprint: its centre at the lowest tier's middle height, and its depth along z. Rounds 8
        /// and 9 framed exactly this (it was the whole board): (3.5, 1, 4) and 8.
        public static void LandmarkFrame(out Vector3 centre, out float depth)
        {
            int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
            foreach (var column in BrickTerrain.DemoColumnsList())
                foreach (var cell in BrickChunkLayout.CellsOf(column))
                {
                    minX = Math.Min(minX, cell.X); maxX = Math.Max(maxX, cell.X);
                    minZ = Math.Min(minZ, cell.Z); maxZ = Math.Max(maxZ, cell.Z);
                }
            centre = new Vector3((minX + maxX + 1) * 0.5f * Pitch, ChunkMidY, (minZ + maxZ + 1) * 0.5f * Pitch);
            depth = (maxZ - minZ + 1) * Pitch;
        }

        /// VIEW (round 9): remembers the zoom controller's pose for the current scale; the turn is applied to it.
        private void CaptureZoomPose()
        {
            _basePos = _cam.transform.position;
            _baseRot = _cam.transform.rotation;
        }

        public double ZoomPoseElevationDeg()
        {
            var offset = _basePos - HomeAim(); // round 15: the zoom pose over its own aim (the camera keeps this offset from the focus)
            return BrickOrbit.ElevationDeg(offset.x, offset.y, offset.z);
        }

        /// How far down the zoom pose looks, in degrees (60 at Scale0 and Scale1, 80 at Scale2).
        public double ZoomPoseLookPitchDeg()
        {
            float x = _baseRot.eulerAngles.x;
            return x > 180f ? x - 360f : x;
        }

        /// Places the camera: the zoom pose turned round the pivot by the orbit. With no turn and no tilt it is
        /// exactly the zoom pose, the round-8 fixed view at Scale0.
        private void ApplyOrbit()
        {
            if (_orbit.IsReset)
            {
                _cam.transform.SetPositionAndRotation(_basePos + _pan, _baseRot);
                return;
            }
            var q = Quaternion.AngleAxis((float)_orbit.YawDeg, Vector3.up) * Quaternion.AngleAxis((float)OrbitTiltDeg, Vector3.right);
            var aim = HomeAim(); // round 15: the view turns round its middle, the focus (aim + pan)
            _cam.transform.SetPositionAndRotation(aim + q * (_basePos - aim) + _pan, q * _baseRot);
        }

        /// VIEW input. Round 9's turn, kept: a middle-drag turns (left/right) and tilts (up/down), Q/E turn, Page Up/Page Down tilt
        /// (up: towards straight down), round the focus. Round 15 (owner: "we need to be able to re-center ourselves"; Amendment 1:
        /// "WASD for panning the camera makes more sense, with the middle mouse to turn/tilt as we have it now"): W/A/S/D pan the
        /// view (the focus) along the camera's own forward and right, R resets the turn and tilt AND brings the view home, F
        /// centres it on the unit. The left and right buttons do nothing here (they select, commit and cancel). A2: this moves
        /// the camera and nothing else; it never reads or changes the walker. Returns whether the view changed.
        private bool HandleTurnInput(Keyboard keyboard, Mouse mouse)
        {
            double dYaw = 0, dTilt = 0;
            bool reset = false, toUnit = false;
            double keyRight = 0, keyForward = 0;
            if (keyboard != null)
            {
                if (keyboard.qKey.wasPressedThisFrame) dYaw -= BrickOrbit.KeyTurnDeg;
                if (keyboard.eKey.wasPressedThisFrame) dYaw += BrickOrbit.KeyTurnDeg;
                if (keyboard.pageUpKey.wasPressedThisFrame) dTilt += BrickOrbit.KeyTiltDeg;
                if (keyboard.pageDownKey.wasPressedThisFrame) dTilt -= BrickOrbit.KeyTiltDeg;
                if (keyboard.rKey.wasPressedThisFrame) reset = true;
                if (keyboard.fKey.wasPressedThisFrame) toUnit = true;
                if (keyboard.dKey.isPressed) keyRight += 1;
                if (keyboard.aKey.isPressed) keyRight -= 1;
                if (keyboard.wKey.isPressed) keyForward += 1;
                if (keyboard.sKey.isPressed) keyForward -= 1;
            }
            HandleTurnDrag(mouse, ref dYaw, ref dTilt); // round 9's middle-drag turn and tilt (Amendment 1: kept)
            bool panned = false;
            if (keyRight != 0 || keyForward != 0) panned |= KeyPan(keyRight, keyForward, Time.unscaledDeltaTime);
            if (toUnit) panned |= FocusOn(_marker.transform.position); // the marker as drawn (review fix, Codex 2: mid-walk too)
            if (!reset && dYaw == 0 && dTilt == 0)
            {
                if (panned) EnsureGroundAroundFocus();
                return panned;
            }
            if (reset)
            {
                _orbit.Reset();
                _pan = Vector3.zero; // round 15: R also brings the view home
                _focusGoalY = null;
            }
            _orbit.Turn(dYaw, dTilt, ZoomPoseElevationDeg(), ZoomPoseLookPitchDeg());
            ApplyOrbit();
            EnsureGroundAroundFocus();
            return true;
        }

        /// Round 9's middle-drag, kept (owner, Amendment 1: "with the middle mouse to turn/tilt as we have it now"): left/right
        /// turns, up/down tilts, round the focus. Round 15: when a drag that turned ends, a left press for the next quarter second is
        /// not a click (Update), nor is one while the middle button is held.
        private void HandleTurnDrag(Mouse mouse, ref double dYaw, ref double dTilt)
        {
            if (mouse == null) return;
            var at = mouse.position.ReadValue();
            if (!mouse.middleButton.isPressed)
            {
                if (_dragFrom.HasValue && _dragMoved) _dragGuardUntil = Time.unscaledTime + DragClickGuardSeconds;
                _dragFrom = null;
                _dragMoved = false;
                return;
            }
            if (_dragFrom.HasValue)
            {
                var moved = at - _dragFrom.Value;
                if (moved.sqrMagnitude > 0f)
                {
                    dYaw += moved.x * BrickOrbit.DragDegPerPixel;
                    dTilt -= moved.y * BrickOrbit.DragDegPerPixel;
                    _dragMoved = true;
                }
            }
            _dragFrom = at;
        }

        /// Round 15: the height (world units) of the drawn ground a ray meets first, as the step on screen draws it: the cubes or
        /// round-11 meshes at x1..x4 (any face the ray meets first), else the far ground; from x8 the sampled world; the focus's
        /// height where nothing is drawn. No side effects (ReanchorFocus casts the line of sight).
        public float GroundHeightAlong(Ray ray)
        {
            double ox = ray.origin.x / Pitch, oy = ray.origin.y / Pitch, oz = ray.origin.z / Pitch;
            double dx = ray.direction.x, dy = ray.direction.y, dz = ray.direction.z, reach = 4.0 * _cam.farClipPlane / Pitch;
            double gx, gy, gz;
            if (IsOverview)
            {
                var step = ActiveOverview;
                if (step != null && step.Grid.Raycast(ox, oy, oz, dx, dy, dz, reach, out gx, out gy, out gz)) return (float)gy * Pitch;
                return OrbitPivot.y;
            }
            bool any;
            double py;
            if (ActiveScale == BrickScale.Fine)
            {
                BrickWalkPicking.Pick(_grid, ox, oy, oz, dx, dy, dz, _cut, out var hit, out any);
                py = hit.PointY;
            }
            else MeshOf(ActiveScale, _cut).Pick(ox, oy, oz, dx, dy, dz, out _, out py, out _, out any);
            if (any) return (float)py * Pitch;
            if (_farGrid != null && _farGrid.Raycast(ox, oy, oz, dx, dy, dz, reach, out gx, out gy, out gz) && !InDetail(gx, gz)) return (float)gy * Pitch;
            return OrbitPivot.y;
        }

        /// Round 15: a left press within this long after a middle-drag that turned ends is not a click.
        public const float DragClickGuardSeconds = 0.25f;

        /// Round 15: W/A/S/D: the focus moves along the camera's right and forward, flattened onto the ground, at a pace
        /// proportional to the camera's distance from the focus (BrickPan.KeyDelta).
        private bool KeyPan(double right, double forward, float seconds)
        {
            KeyPanSeconds += seconds; // the frame time the keys were applied for (what the pace is measured against)
            var t = _cam.transform;
            var fwd = Mathf.Abs(t.forward.y) > 0.999f ? t.up : t.forward;
            var focus = OrbitPivot;
            var (dx, dz) = BrickPan.KeyDelta(t.right.x, t.right.z, fwd.x, fwd.z, right, forward, (t.position - focus).magnitude, seconds);
            if (!MoveFocus(dx, dz)) return false;
            ReanchorFocus(); // the focus eases onto the ground now in the middle of the view (EaseFocus, each frame)
            return true;
        }

        /// Round 15: F: the focus to a point (the unit's marker as drawn, mid-walk too: review fix, Codex 2), its height too: the
        /// point is then drawn in the middle of the view, the camera at the zoom pose's own offset from it, and the view turns and
        /// zooms round it.
        private bool FocusOn(Vector3 point)
        {
            var (x, z) = BrickPan.Clamp(point.x, point.z, FocusMinX, FocusMaxX, FocusMinZ, FocusMaxZ);
            var pan = new Vector3((float)x, point.y, (float)z) - HomeAim();
            _focusGoalY = null;
            if (pan == _pan) return false;
            _pan = pan;
            ApplyOrbit();
            return true;
        }

        /// Round 15: the seconds of frame time W/A/S/D have been applied for since the start (the pan's own clock).
        public double KeyPanSeconds { get; private set; }

        /// Round 15: the height the focus is easing to (the ground drawn in the middle of the view after a pan), or none.
        private float? _focusGoalY;
        /// Round 15: the ease's time constant: the focus follows the ground under the middle of the view this smoothly, so a cliff
        /// crossed by a pan is a short glide, not a jump.
        public const float FocusEaseSeconds = 0.12f;
        /// Round 15: the focus is still easing onto the ground (a view settling after a pan).
        public bool FocusSettling => _focusGoalY.HasValue;

        /// Round 15: after a W/A/S/D frame, the focus is to settle on the ground drawn in the middle of the view, so what is there
        /// (a mesa top, a peak) is what the view turns and zooms round. Sets the goal height; EaseFocus moves there. Whether a goal
        /// was set.
        private bool ReanchorFocus()
        {
            var t = _cam.transform;
            var sight = new Ray(t.position, t.forward);
            if (sight.direction.y > -1e-3f) return false;
            float h = GroundHeightAlong(sight);
            if (Math.Abs(h - OrbitPivot.y) < 1e-4f) { _focusGoalY = null; return false; }
            _focusGoalY = h;
            return true;
        }

        /// Round 15: one frame of the focus easing to its goal height. The focus moves along the camera's line of sight and the camera
        /// with it (it keeps the zoom pose's offset): the ground in the middle of the view stays in the middle, and the view glides
        /// in or out to that pose's distance from it (a pan over a mountain rises with it, as a strategy camera does). The last
        /// step lands exactly on the goal. Whether anything moved.
        private bool EaseFocus(float seconds)
        {
            if (!_focusGoalY.HasValue) return false;
            var focus = OrbitPivot;
            float goal = _focusGoalY.Value;
            float y = Math.Abs(goal - focus.y) < 1e-3f ? goal : focus.y + (goal - focus.y) * (1f - Mathf.Exp(-Mathf.Max(0f, seconds) / FocusEaseSeconds));
            var dir = _cam.transform.forward;
            var step = dir.y < -1e-3f ? dir * ((y - focus.y) / dir.y) : new Vector3(0f, y - focus.y, 0f);
            var next = focus + step;
            var (x, z) = BrickPan.Clamp(next.x, next.z, FocusMinX, FocusMaxX, FocusMinZ, FocusMaxZ);
            _pan = new Vector3((float)x, y, (float)z) - HomeAim();
            if (y == goal) _focusGoalY = null;
            ApplyOrbit();
            EnsureGroundAroundFocus();
            return true;
        }

        /// Round 15: the focus moved by (dx, dz) world units, kept inside the world's square, its height kept; the camera follows.
        /// Whether it moved.
        private bool MoveFocus(double dx, double dz)
        {
            var focus = OrbitPivot;
            var (x, z) = BrickPan.Clamp(focus.x + dx, focus.z + dz, FocusMinX, FocusMaxX, FocusMinZ, FocusMaxZ);
            var pan = new Vector3((float)x, focus.y, (float)z) - HomeAim();
            if (pan == _pan) return false;
            _pan = pan;
            ApplyOrbit();
            return true;
        }

        /// Round 15: a left press is not a click while the middle button is held, in the frame it is let go, or for
        /// DragClickGuardSeconds after a middle-drag that turned ends.
        public bool DragBlocksClick(Mouse mouse) =>
            mouse != null && (mouse.middleButton.isPressed || mouse.middleButton.wasReleasedThisFrame || _dragFrom.HasValue ||
                              Time.unscaledTime < _dragGuardUntil);

        private void Update()
        {
            if (_cam == null) return;
            if (RefusalFlashActive && Time.unscaledTime >= _flashUntil) EndRefusalFlash();
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            HandleWheel(mouse); // first, so a click in the same frame picks with the new camera (round 9's rule)
            if (_planet != null)
            {
                AdvancePlanetZoom(Time.unscaledDeltaTime); // round 24: the planet glide, a view
                DrainPendingInward();                      // round 24 review (Codex 1): queued notches in, once back at x128
            }
            // Round 18 review: Esc and a right-click are ONE intent (drop the route; with an encounter open, withdraw). Pressed in the
            // same frame they act once, so a withdrawal is never followed in that frame by a cancel of the route it handed back.
            bool escPressed = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
            bool rightPressed = mouse != null && mouse.rightButton.wasPressedThisFrame;
            if (keyboard != null)
            {
                if (keyboard.cKey.wasPressedThisFrame) SetCutaway(NextCutDown(_cut));
                if (keyboard.vKey.wasPressedThisFrame) SetCutaway(BrickWalkPicking.NoCut);
                if (EndTurnPressed(keyboard)) { _liveStalled = false; EndTurn(); } // round 19: Enter; Space is reserved (not read)
                if (escPressed) CancelOrder(rightPressed ? "Esc and right-click" : "Esc");
                if (_resumeRoute && ResumePressed(keyboard)) ResumeOrderByKey(); // round 21: G, read only with the resume route
                if (keyboard.hKey.wasPressedThisFrame) ToggleHud(); // round 14: a view key: the panels off and on
                if (keyboard.lKey.wasPressedThisFrame) ToggleMode(); // round 15 (Amendment 2): turn-based / live
            }
            if (rightPressed && !escPressed) CancelOrder("right-click");
            if (HandleTurnInput(keyboard, mouse)) RefreshHud();
            if (EaseFocus(Time.unscaledDeltaTime)) RefreshHud(); // round 15: the focus settling on the ground after a pan
            // Round 14: a pointer outside the view (off the window) points at nothing.
            Vector2? pointer = mouse != null ? mouse.position.ReadValue() : (Vector2?)null;
            if (pointer.HasValue && !_cam.pixelRect.Contains(pointer.Value)) pointer = null;
            if (BeyondBoard) pointer = null; // round 24: beyond x128 is a view: the pointer points at nothing
            if (IsOverview) OverviewHover(pointer);
            else
            {
                if (!pointer.HasValue) { _farPoint = null; PointerHit = null; }
                Hover(pointer.HasValue ? PickAt(pointer.Value) : null);
            }
            // Round 15: a left press during a middle-drag that turns the view, or straight after one, never commits a route.
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && !DragBlocksClick(mouse) && !BeyondBoard) Click();
            TickAnimation();
            // Round 15 (Amendment 2): live mode walks an order on through its turn stops: in the frame the unit's walk ends with an
            // order left, the next turn starts by itself (EndTurn(live: true)), so the walk does not pause at the stop.
            // Round 18: and never while an encounter is open (the map is held until it closes).
            if (BrickLive.ShouldAdvance(_mode, _walker.HasOrder, MarkerAnimating, _liveStalled) && !EncounterPaused) LiveAdvance();
            PositionLabels();
            if (_planet != null) _planet.Tick(BeyondBoard); // round 24: after the camera has moved this frame
        }

        /// Round 12, VIEW: the wheel, inverted from the shared controller's mapping: up (away from you) zooms in to the
        /// next finer scale, down (towards you) zooms out to the next coarser one. Same threshold as the controller (0.1).
        private void HandleWheel(Mouse mouse)
        {
            if (mouse == null || _zoom == null) return;
            float y = mouse.scroll.ReadValue().y;
            if (Mathf.Approximately(y, 0f))
            {
                _wheelAccumulator = 0f;
                return;
            }
            _wheelAccumulator += y;
            if (_wheelAccumulator >= 0.1f)
            {
                _wheelAccumulator = 0f;
                StepVisual(-1);
            }
            else if (_wheelAccumulator <= -0.1f)
            {
                _wheelAccumulator = 0f;
                StepVisual(+1); // round 13: past x4 into the overview, up to x128
            }
        }

        /// Round 14, the player's explicit end of turn (the end-turn key: Enter since round 19): a new turn, latched at the time tier
        /// of the zoom on screen (its movement is that tier's), then the committed route's next part is walked, animated, and the
        /// unit waits again. The only refresh of movement. live: live mode's own move-on (LiveAdvance).
        private void EndTurn(bool live = false)
        {
            if (RefusalFlashActive) EndRefusalFlash();
            int tier = NextTurnTier;
            if (EncounterPaused)
            {
                // Round 18: an open encounter holds the map: the director refuses the end of turn (no new turn, nothing walks).
                var held = _encounters.AdvanceTurn(tier, _mode);
                LastMove = $"Held ({(live ? "live mode" : BrickControls.EndTurnKey)}): {_encounters.Open.RequestId} is open. {held.Note}. Nothing changed.";
                RefreshHud();
                return;
            }
            int raisedBefore = _encounters?.RequestsRaised ?? 0;
            int turnBefore = _walker.Turn, leftBefore = _walker.RemainingTenths;
            // Round 19 (D10 revisited): the player's end-turn key always ends the turn (AdvanceTurn): movement an encounter left in
            // this turn is NOT spent first (it does not carry over either: a new turn's movement replaces it, as at any end of turn).
            // Live mode's own move-on keeps round 18's WalkOn: that movement pays first, a new turn only when the next step does not
            // fit. BrickControls.EndTurnSpendsMovementLeft = true puts the key back on WalkOn (round 18's feel).
            bool walkOn = live || BrickControls.EndTurnSpendsMovementLeft;
            var step = _encounters == null ? _walker.AdvanceTurn(tier)
                     : walkOn ? _encounters.WalkOn(tier, _mode) : _encounters.AdvanceTurn(tier, _mode);
            LastOrderStep = step;
            LastPlan = null;
            string turn = _walker.Turn == turnBefore
                ? $"Turn {_walker.Turn} goes on ({BrickTerrainCosts.Format(leftBefore)} was left)." + (live ? " Live mode walked on." : "")
                : $"Turn {_walker.Turn} ({BrickScaleLadder.TimeTierText(tier)})." + (live ? " Live mode started it." : "");
            if (!step.Accepted) LastMove = $"{turn} No order: the unit stays on {_walker.Position}.";
            else
            {
                StartAnimation(step.Walked);
                LastMove = $"{turn} Order: walked {step.StepsWalked} step{(step.StepsWalked == 1 ? "" : "s")} for {BrickTerrainCosts.Format(step.SpentTenths)}, " +
                           (step.Arrived ? $"arrived on {_walker.Position}." : $"stopped on {_walker.Position} ({step.Note}). {WalksOn()}");
            }
            LastMove += EncounterRaisedNote(raisedBefore);
            if (_returnFrame == Time.frameCount && _returnNote.Length > 0) LastMove = _returnNote + " " + LastMove; // round 18 review
            UpdatePreview(redraw: true); // re-planned with this turn's movement, path redrawn
            RedrawOrder();
            RefreshHud();
        }

        /// Round 21, the resume route's key (BrickControls.ResumeKey, G): resumes the kept order through the encounter director
        /// (BrickEncounters.ResumeOrder). The route walks on in THIS turn with the movement left, and a contact it stops at is raised
        /// exactly once. Never a new turn (the end-turn key does that) and never a new order (a click on the destination re-issues).
        /// While an encounter is open the director refuses it, Held, like every map command. With nothing to resume, or when the next
        /// step needs a new turn, the director refuses it and nothing changes.
        private void ResumeOrderByKey()
        {
            if (RefusalFlashActive) EndRefusalFlash();
            string key = BrickControls.ResumeKey;
            if (EncounterPaused)
            {
                var held = _encounters.ResumeOrder(_mode);
                LastMove = $"Held ({key}): {_encounters.Open.RequestId} is open. {held.Note}. Nothing changed.";
                RefreshHud();
                return;
            }
            int raisedBefore = _encounters.RequestsRaised;
            var step = _encounters.ResumeOrder(_mode);
            if (!step.Accepted)
            {
                LastMove = $"Resume ({key}) refused: {(step.Refusal != null ? step.Refusal.Reason : step.Note)}. Nothing changed." +
                           (_walker.HasOrder ? $" {BrickControls.EndTurnKey} starts the next turn and walks on." : "");
                RefreshHud();
                return;
            }
            _liveStalled = false;
            LastOrderStep = step;
            LastPlan = null;
            StartAnimation(step.Walked);
            LastMove = $"Resumed the order ({key}) in turn {_walker.Turn}: walked {step.StepsWalked} step{(step.StepsWalked == 1 ? "" : "s")} " +
                       $"for {BrickTerrainCosts.Format(step.SpentTenths)}, " +
                       (step.Arrived ? $"arrived on {_walker.Position}." : $"stopped on {_walker.Position} ({step.Note}). {WalksOn()}") +
                       EncounterRaisedNote(raisedBefore);
            UpdatePreview(redraw: true);
            RedrawOrder();
            RefreshHud();
        }

        /// Round 18: a line for the HUD when the commit just made met an actor (empty otherwise).
        private string EncounterRaisedNote(int raisedBefore)
        {
            if (_encounters == null || _encounters.RequestsRaised == raisedBefore || _encounters.Open == null) return "";
            var open = _encounters.Open;
            return $" {open.RequestId}: met the {_encounters.ActorById(open.Target)?.Name ?? open.Target.Value} - the map is held (see the banner).";
        }

        /// Round 18: Esc or a right-click while an encounter is open: the RPG's own way out. Nothing is won or lost; the map comes
        /// back exactly as it was frozen (the unit's cell, the movement left this turn, the order).
        private void WithdrawFromEncounter(string how)
        {
            var open = _encounters.Open;
            var status = _encounters.Withdraw(_mode); // round 18 review: the return records the mode active now
            _liveStalled = false;
            LastMove = status == EncounterApplyStatus.Applied
                ? $"Withdrew from {open.RequestId} ({how}): nothing won or lost. Back on the map as it was: {_encounters.LastReturn}." + ReturnHint()
                : $"Withdraw ({how}) refused: {status}. Nothing changed.";
            NoteReturn();
            UpdatePreview(redraw: true);
            RedrawOrder();
            RefreshHud();
        }

        /// Round 18 review, round 19: what moves the handed-back route on, and with what movement. Turn-based, with movement left
        /// that pays the next step: a click on the destination again walks on with it in this turn; the end-turn key ends the turn
        /// instead (that movement is not spent).
        private string ReturnHint()
        {
            if (!_walker.HasOrder) return "";
            string left = BrickTerrainCosts.Format(_walker.RemainingTenths);
            string key = BrickControls.EndTurnKey;
            if (_walker.NextStepPayable)
                return _mode == MoveMode.Live ? $" Live mode walks on now with the {left} left this turn."
                     : BrickControls.EndTurnSpendsMovementLeft ? $" {key} walks on now with the {left} left this turn."
                     : _resumeRoute // round 21: the resume route's key
                         ? $" {BrickControls.ResumeKey} resumes the kept order with the {left} left this turn; {key} ends the turn instead (the {left} is not spent). A click on the destination re-issues it."
                     : $" Click the destination again to walk on with the {left} left this turn; {key} ends the turn instead (the {left} is not spent).";
            return _mode == MoveMode.Live ? " Live mode walks on from the next turn." : $" {key} starts the next turn and walks on.";
        }

        /// Round 18 review: a return's words are kept for the frame, so live mode walking on in that same frame adds to them.
        private string _returnNote = "";
        private int _returnFrame = -1;

        private void NoteReturn()
        {
            _returnNote = LastMove;
            _returnFrame = Time.frameCount;
        }

        /// Round 18: the way a result comes back to the map from an encounter port (none ships: no card-game entry can be called
        /// yet). Applied exactly once to the open encounter; anything else (a duplicate, a late result, another request's) is
        /// refused and changes nothing. No key or button calls it.
        public EncounterApplyStatus DeliverEncounterResult(EncounterResult result)
        {
            if (_encounters == null || result == null) return EncounterApplyStatus.NothingOpen;
            var status = _encounters.Apply(result, _mode); // round 18 review: the return records the mode active now
            if (status == EncounterApplyStatus.Applied)
            {
                _liveStalled = false;
                LastMove = $"Result for {result.RequestId} applied ({result.Kind}, {result.Outcome}). Back on the map as it was: {_encounters.LastReturn}." +
                           ReturnHint();
                NoteReturn();
                UpdatePreview(redraw: true);
                RedrawOrder();
            }
            else LastMove = $"Result for {result.RequestId} refused ({status}): nothing changed.";
            RefreshHud();
            return status;
        }

        /// Round 15: what moves a waiting order on, in the mode the player is in.
        private string WalksOn() => _mode == MoveMode.Live ? "Live mode walks on." : $"{BrickControls.EndTurnKey} ends the turn and walks on.";

        /// Round 15 (Amendment 2): live mode's end of turn, started by itself; a turn that walked nothing stops it. Round 18 review:
        /// WalkOn (movement an encounter left in this turn pays first); otherwise exactly the end-turn key's new turn.
        private void LiveAdvance()
        {
            // Round 18 review: with movement an encounter left in this turn, live mode walks on in the same turn (no new turn).
            if (_encounters != null && _walker.NextStepPayable) LiveResumes++;
            else LiveTurns++;
            EndTurn(live: true);
            _liveStalled = BrickLive.Stalled(LastOrderStep, _walker.HasOrder);
        }

        /// Round 15 (Amendment 2): L switches turn-based and live. The switch itself changes nothing of the game: no step, no turn,
        /// no movement, the order and the walk under way untouched. In live mode a unit standing at a turn stop with an order left
        /// walks on from the next frame; back in turn-based mode a walk under way finishes its leg and then waits for the end-turn key.
        private void ToggleMode()
        {
            _mode = BrickLive.Toggle(_mode);
            _liveStalled = false;
            ModeSwitches++;
            LastMove = $"Mode: {(_mode == MoveMode.Live ? "live" : "turn-based")}. The unit is on {_walker.Position}, " +
                       $"{BrickTerrainCosts.Format(_walker.RemainingTenths)} left this turn" +
                       (_walker.HasOrder ? $"; the order {(_mode == MoveMode.Live ? "walks on by itself" : $"waits for {BrickControls.EndTurnKey} at each stop")}." : ".");
            RefreshHud();
        }

        /// Round 14: Esc or a right-click drops what is left of the committed route. Nothing is refunded or spent; the unit stays.
        private void CancelOrder(string how)
        {
            if (EncounterPaused) { WithdrawFromEncounter(how); return; } // round 18: while an encounter is open, Esc withdraws
            _liveStalled = false;
            if (!(_encounters != null ? _encounters.CancelOrder() : _walker.CancelOrder())) return;
            LastOrderStep = null; // a walk under way still finishes: the unit has already stopped where it ends
            LastMove = $"Order cancelled ({how}): the unit stays on {_walker.Position}, {BrickTerrainCosts.Format(_walker.RemainingTenths)} left this turn.";
            RedrawOrder();
            RefreshHud();
        }

        /// PICKING. Scale0 (round 8): the pointer's camera ray against the real cubes, honouring the cutaway
        /// (BrickWalkPicking). Scales 1 and 2: against the triangles that scale draws, its terrain meshes at this cut
        /// (round 11, BrickScaleMesh.Pick; round 10's review fix kept: the pointer means the surface it is seen on, mapped
        /// back to its fine cell), front faces only; only a floor's top is a place. Round 14: over the board AND the ring (the
        /// detail grid); a ray that meets nothing there is tried against the far ground (FarPoint).
        private WalkCell? PickAt(Vector2 screen)
        {
            var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            double ox = ray.origin.x / Pitch, oy = ray.origin.y / Pitch, oz = ray.origin.z / Pitch;
            WalkCell? cell;
            bool any;
            double px, py, pz;
            if (ActiveScale == BrickScale.Fine)
            {
                cell = BrickWalkPicking.Pick(_grid, ox, oy, oz, ray.direction.x, ray.direction.y, ray.direction.z, _cut, out var hit, out any);
                px = hit.PointX; py = hit.PointY; pz = hit.PointZ;
            }
            else
                cell = MeshOf(ActiveScale, _cut).Pick(ox, oy, oz, ray.direction.x, ray.direction.y, ray.direction.z,
                                                      out px, out py, out pz, out any);
            PointerHit = any ? new Vector3((float)px, (float)py, (float)pz) * Pitch : (Vector3?)null;
            _farPoint = any ? null : FarPoint(ray);
            return cell;
        }

        private OverviewPoint? _farPoint;

        /// Round 14: at x1..x4, a ray that misses the detail region against the far ground (its drawn triangles only): the same
        /// actionable cell and destination as from x8 out, so the ground beyond the ring is a place to point and go, not a fence.
        private OverviewPoint? FarPoint(Ray ray)
        {
            if (_farGrid == null) return null;
            double ox = ray.origin.x / Pitch, oy = ray.origin.y / Pitch, oz = ray.origin.z / Pitch;
            if (!_farGrid.Raycast(ox, oy, oz, ray.direction.x, ray.direction.y, ray.direction.z, 4.0 * _cam.farClipPlane / Pitch,
                                  out double gx, out double gy, out double gz) || InDetail(gx, gz)) return null;
            int k = _visualStep;
            var cell = BrickScaleLadder.ActionableCellAt(k, gx, gz);
            return new OverviewPoint(new Vector3((float)gx, (float)gy, (float)gz), false, k, cell, BrickScaleLadder.TierAt(k, gy), CentreDestination(k, cell));
        }

        /// VIEW: the next cutaway, one floor deeper. The cut hides every cube layer from a floor up, so that
        /// floor's cells are the highest shown; it steps down through the floors below the top one, then back
        /// to showing everything. Round 14: through the BOARD's floors (the cut is for seeing under the bridge), so the
        /// world's higher ground round it does not add presses that change nothing near the board.
        public int NextCutDown(int cut)
        {
            var floors = _world.BoardGrid.Floors;
            for (int i = floors.Count - 2; i >= 0; i--)
                if (floors[i] < cut) return floors[i];
            return BrickWalkPicking.NoCut;
        }

        /// VIEW only. A2, binding ("switching between map and 3D view moves you zero metres and leaves your
        /// allowance untouched", HANDOFF...:294, :298-305): this changes what is drawn and pickable, and never the
        /// walker. It reads the marker's cell only to decide whether the marker is drawn and to write the HUD.
        /// A running refusal flash ends here: its red outline could sit on a floor this cut hides (round 8 review,
        /// both reviewers). The HUD keeps the refusal line.
        private void SetCutaway(int cut)
        {
            if (cut == _cut) return;
            if (RefusalFlashActive) EndRefusalFlash();
            ClearHover(); // the highlights are redone for what is now shown, this same frame (Update hovers next)
            _cut = cut;
            ApplyTerrainVisibility();
            RecomputeHeights();
            PlaceMarker();
            RebuildGrid();
            RedrawOrder();
            RefreshHud();
        }

        private void ClearHover()
        {
            HoveredCell = null;
            HoveredCoarseCell = null;
            HoveredSurface = null;
            HoveredCube = null;
            HoverPlan = null;
            HoverDestination = null;
            _farPoint = null;
            DrawPath(null);
            _litNeighbours.Clear();
            ShowHexHighlight(null);
            // Round 13 review (Codex B2, AGY): the lit cube's edges are gone, so the overview's cached hover must go too, or
            // the next frame's same point would skip the redraw (a cut at x16 left the cube unlit while the HUD named it).
            ClearOverviewHover();
        }

        /// The cell under the pointer. Scale0: its outline orange (round 8), nothing painted (round 13: the yellow floor and the
        /// blue neighbours are gone). Scales 1 and 2 (round 11): the one cube of the hexagon's cell lit, nothing else. Round
        /// 12: with the unit selected, the move a click would make is previewed (UpdatePreview); round 13 numbers its turns.
        /// Round 14: the coarse cell comes from THE actionable-cell function (BrickScaleLadder.ActionableCellAt, equal to round
        /// 10's BrickScales.PickCell), and over the far ground the far point is hovered like a point from x8 out.
        private void Hover(WalkCell? cell)
        {
            if (!cell.HasValue && _farPoint.HasValue)
            {
                FarHover(_farPoint.Value);
                return;
            }
            if (OverviewHovered.HasValue)
            {
                // Leaving the far ground for the detail region: its highlight and route go before the cell's are drawn.
                var keep = _farPoint;
                ClearHover();
                _farPoint = keep;
            }
            // Round 10: at a coarse scale the cell is the one whose hexagon (at that scale's pitch) holds the point the
            // pointer's ray met, which may not own the fine hex there (the hexagon and the owned volume disagree near
            // its corners). Round 11: that cell's one cube is lit, in the tier holding the point.
            CoarseCell? coarse = null;
            (CoarseCell cell, int tier)? cube = null;
            if (cell.HasValue)
            {
                var at = PointerHit ?? CellCentreAt(cell.Value, cell.Value.Floor);
                if (ActiveScale == BrickScale.Fine) coarse = new CoarseCell(BrickScale.Fine, cell.Value.Column.Column, cell.Value.Column.Row);
                else
                {
                    var (c, r) = BrickScaleLadder.ActionableCellAt((int)ActiveScale, at.x / Pitch, at.z / Pitch);
                    coarse = new CoarseCell(ActiveScale, c, r);
                }
                if (ActiveScale != BrickScale.Fine && ActiveLevel.IsOnBoard(coarse.Value))
                {
                    // Round 11: one cube, the one holding the point the pointer is on (review: on a slope that rises past
                    // its floor's cube, the cube above). A cell with no chunk column in the detail grid lights nothing: its
                    // hexagon can reach over an edge hex, but its cube would hold no ground (review, Codex).
                    var top = PointerHit ?? CellCentreAt(cell.Value, DisplayHeightOf(cell.Value));
                    cube = (coarse.Value, BrickScaleMesh.TierAt(ActiveScale, top.y / Pitch));
                }
            }
            // Round 12 review (Codex): the lit cube is part of what is hovered. On a slope the pointer can cross into the
            // cube above (or below) without leaving the fine hex or the hexagon; the lit cube, and the destination inside
            // it, follow the point now under the pointer, not the way the pointer came.
            if (Nullable.Equals(cell, HoveredCell) && Nullable.Equals(coarse, HoveredCoarseCell) && Nullable.Equals(cube, HoveredCube))
            {
                UpdatePreview();
                return;
            }
            ClearHover();
            HoveredCell = cell;
            HoveredCoarseCell = coarse;
            if (cell.HasValue)
            {
                ActiveLevel.TryGetSurface(cell.Value, out var surface);
                HoveredSurface = surface != null && surface.Cell == coarse ? surface : null;
                // Round 13 (owner: "we have still the blue and yellow selection that follows the cursor at the lowest scale ...
                // remove that and use the line as the single indicator of length"): at Scale0 the hovered cell's floor cubes are
                // no longer painted yellow, and its walkable neighbours' floor cubes and outlines no longer blue. What stays: the
                // thin orange outline of the hex under the pointer (ShowHexHighlight), and the route line with its turn numbers.
                if (ActiveScale != BrickScale.Fine) HoveredCube = cube; // round 11: the one lit cube (none off the detail grid)
            }
            ShowHexHighlight(cell);
            UpdatePreview();
            RefreshHud();
        }

        /// Round 14: the pointer on the far ground at x1..x4: the actionable cell there, drawn as at its own step (at x1 its hex
        /// outline; at x2 and x4 its one cube), and the route to its centre.
        private void FarHover(OverviewPoint point)
        {
            if (Nullable.Equals(point, OverviewHovered))
            {
                UpdatePreview();
                return;
            }
            ClearHover();
            _farPoint = point;
            OverviewHovered = point;
            int k = point.Step;
            _cubeEdges.Clear();
            if (k >= 1) _cubeEdges.AddRange(BrickScaleLadder.VisualCubeEdges(k, point.Visual.column, point.Visual.row, point.Tier));
            SetPrisms(_cubeHighlight, _cubeEdges, HighlightWidth(ActiveScale));
            var outline = new List<(Vector3, Vector3)>();
            var corners = BrickScaleLadder.VisualCorners(k, point.Visual.column, point.Visual.row);
            if (k == 0) for (int i = 0; i < 6; i++) Drape(_farGrid, corners[i], corners[(i + 1) % 6], 0.15, outline);
            if (_overviewHoverHex == null) BuildOverviewRenderers();
            SetSegments(_overviewHoverHex, outline, HighlightLineWidth, caps: true);
            UpdatePreview(redraw: true);
            RefreshHud();
        }

        /// Round 12: the move a click would make, planned from where the unit stands (A2: from its actual position, nothing
        /// snapped) to the hovered cell, or at a coarse scale to the hovered hex's centre: the walkable fine cell of the
        /// surface pointed at, inside the lit cube, nearest the hexagon's centre (BrickCoarseMove; design triage §2.1).
        /// Round 12 review (Codex, AGY): on the unit's own cell a click selects or deselects it and never moves it, at any
        /// scale, so nothing is planned or drawn there (the HUD says what that click does, OwnCellText). `redraw` redraws
        /// the path even when the plan looks the same, after a click or an end of turn (a deselect leaves no plan, and the
        /// path drawn before it must go). Round 14: from x8 out (and on the far ground) the destination is the actionable hex's
        /// centre (CentreDestination); the forecast's later turns are the tier the next turn would latch at this zoom.
        private void UpdatePreview(bool redraw = false)
        {
            WalkCell? destination = null;
            if (UnitSelected && !OnUnit())
            {
                if (OverviewHovered.HasValue) destination = OverviewHovered.Value.Destination;
                else if (HoveredCell.HasValue && HoveredCell.Value != _walker.Position)
                {
                    if (ActiveScale == BrickScale.Fine) destination = HoveredCell;
                    else if (HoveredCube.HasValue) destination = CoarseDestination(HoveredCube.Value, HoveredCell.Value);
                }
            }
            if (destination.HasValue && destination.Value == _walker.Position) destination = null;
            bool same = !redraw && Nullable.Equals(destination, HoverDestination) && HoverPlan != null &&
                        HoverPlan.From == _walker.Position && HoverPlan.RemainingTenths == _walker.RemainingTenths && _drawnForTier == NextTurnTier;
            if (same) return;
            var plan = destination.HasValue ? PlanTimed(destination.Value) : null;
            bool changed = redraw || !SamePlan(plan, HoverPlan) || _drawnForTier != NextTurnTier;
            HoverDestination = destination;
            HoverPlan = plan;
            if (changed)
            {
                DrawPath(plan);
                RefreshHud();
            }
        }

        private int _drawnForTier = -1;

        /// The walker's plan, timed (a spot measurement of the search behind a hover, for the report; not a frame time).
        private WalkPlan PlanTimed(WalkCell destination)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var plan = _walker.Plan(destination);
            LastPlanMs = watch.Elapsed.TotalMilliseconds;
            LastPlanExpanded = _walker.Paths.LastExpanded;
            LastPlanComponentProbe = _walker.Paths.LastComponentProbe;
            return plan;
        }

        public int LastPlanComponentProbe { get; private set; }

        /// Round 14 review (Codex 4), for the self-test: draws the preview route to a given cell, as a hover whose destination it is
        /// would (the walker is only asked to plan). Cleared by the next hover.
        public void PreviewRouteTo(WalkCell destination)
        {
            HoverDestination = destination;
            HoverPlan = PlanTimed(destination);
            DrawPath(HoverPlan);
            RefreshHud();
        }

        public double LastPlanMs { get; private set; }
        public int LastPlanExpanded { get; private set; }

        /// Whether the pointer is on the unit itself: its own cell at x1..x4 (round 12); from x8 out, within the marker as drawn
        /// (the unit's own fine cell is a speck there), so a click there selects or deselects it and never moves it.
        public bool OnUnit()
        {
            if (!OverviewHovered.HasValue) return HoveredCell.HasValue && HoveredCell.Value == _walker.Position;
            // Round 14 review (Codex 6): on the sampled ground (from x8 out, and the far ground at x1..x4) the unit is pointed at when
            // the hit lies in the unit's own fine hex or within the marker as drawn.
            var hit = OverviewHovered.Value.Hit;
            if (BrickHexGrid.Pick(hit.x, hit.z) == _walker.Position.Column) return true;
            var c = BrickHexGrid.Centre3(_walker.Position.Column);
            double dx = hit.x - c.X3 / 3.0, dz = hit.z - c.Z3 / 3.0;
            return Math.Sqrt(dx * dx + dz * dz) <= 0.5 * MarkerDiameter * LegibilityScale(_visualStep);
        }

        /// The coarse destination for the lit cube: the surface pointed at, then its cell nearest the hexagon's centre.
        private WalkCell? CoarseDestination((CoarseCell cell, int tier) cube, WalkCell pointed)
        {
            var hit = PointerHit ?? CellCentreAt(pointed, DisplayHeightOf(pointed));
            var surface = BrickCoarseMove.SurfaceFor(ActiveLevel, cube.cell, pointed, hit.x / Pitch, hit.y / Pitch, hit.z / Pitch);
            return surface != null ? BrickCoarseMove.Destination(surface, cube.tier) : (WalkCell?)null;
        }

        private static bool SamePlan(WalkPlan a, WalkPlan b) =>
            a == null ? b == null : b != null && a.From == b.From && a.To == b.To && a.Kind == b.Kind && a.CostTenths == b.CostTenths &&
                                     a.RemainingTenths == b.RemainingTenths;

        /// The movement a later turn of a route forecast gives: the tier the next turn would latch at this zoom.
        public int ForecastAllowanceTenths => BrickScaleLadder.TurnAllowanceTenths(NextTurnTier);

        /// Round 13, THE ROUTE (owner: "now that we have this line ... use the line as the single indicator of length ... the
        /// line shows the number of turns it would take"): the planned path as a line over the floors it walks, cell centre
        /// to cell centre at the height each is drawn at, split by its turn forecast (TurnForecast, from the path's own step
        /// costs): white for the part this turn's movement pays for, red for every later turn's part, and a numbered label
        /// where each turn's movement runs out: 1, 2, 3 ..., the last on the destination (1 there when it is reached this
        /// turn). Round 14: a PREVIEW; a click commits it (RedrawOrder draws the commitment, dashed teal). The later turns are
        /// priced at the tier the next turn would latch at this zoom; from x8 out the line is thicker and keeps one point every
        /// few cells (always every stop), so hundreds of steps stay one readable line.
        private void DrawPath(WalkPlan plan)
        {
            _pathCells.Clear();
            _pathTurnOne.Clear();
            _pathLater.Clear();
            _pathUnder.Clear();
            RouteForecast = null;
            _drawnForTier = NextTurnTier;
            var first = new List<(Vector3, Vector3)>();
            var later = new List<(Vector3, Vector3)>();
            var under = new List<(Vector3, Vector3)>();
            if (_pathLine == null) return;
            if (plan != null && plan.Path.Count >= 2 && (plan.Kind == WalkPlanKind.Move || plan.Kind == WalkPlanKind.TooFar))
            {
                _pathCells.AddRange(plan.Path);
                var forecast = TurnForecast.For(_world, plan, ForecastAllowanceTenths);
                RouteForecast = forecast;
                int split = forecast.HasForecast ? forecast.Stops[0].PathIndex : 0; // where turn 1's movement runs out
                var keep = Decimated(plan.Path, forecast);
                for (int i = 0; i + 1 < keep.Count; i++)
                {
                    var a = plan.Path[keep[i]];
                    var b = plan.Path[keep[i + 1]];
                    // From x8 out, a piece touching a floor under another is drawn as an underpass, dashed, not on the roof.
                    if (IsOverview && (IsBeneath(a) || IsBeneath(b)))
                    {
                        var pa = PathPoint(a); var pb = PathPoint(b);
                        for (int d = 0; d < 3; d++) under.Add((Vector3.Lerp(pa, pb, (d + 0.15f) / 3f), Vector3.Lerp(pa, pb, (d + 0.85f) / 3f)));
                        if (IsBeneath(a) && !_pathUnder.Contains(a)) _pathUnder.Add(a);
                        if (IsBeneath(b) && !_pathUnder.Contains(b)) _pathUnder.Add(b);
                        continue;
                    }
                    (keep[i] < split ? first : later).Add((PathPoint(a), PathPoint(b)));
                }
                if (split > 0) for (int i = 0; i <= split; i++) _pathTurnOne.Add(plan.Path[i]);
                if (split < plan.Path.Count - 1) for (int i = split; i < plan.Path.Count; i++) _pathLater.Add(plan.Path[i]);
            }
            float width = RouteWidth();
            SetSegments(_pathLine, first, width, caps: true);
            SetSegments(_pathLineLater, later, width, caps: true);
            if (_pathLineUnder != null) SetSegments(_pathLineUnder, under, width, caps: false);
            ShowRouteLabels();
        }

        /// The route's line width at the step on screen: round 12's widths at x1..x4, wider from x8 out.
        public float RouteWidth() => IsOverview ? 0.45f * LegibilityScale(_visualStep) : PathLineWidth(ActiveScale);

        /// The path indices the drawn line passes through: every one at x1..x4; from x8 out one every 2^(k-3) cells, plus every
        /// turn stop and both ends (so the white/red split and the numbers sit exactly where they belong).
        public List<int> Decimated(IReadOnlyList<WalkCell> path, TurnForecast forecast)
        {
            var keep = new List<int>();
            int every = IsOverview ? Math.Max(1, 1 << (_visualStep - 3)) : 1;
            var stops = new HashSet<int>();
            if (forecast != null && forecast.HasForecast) foreach (var st in forecast.Stops) stops.Add(st.PathIndex);
            for (int i = 0; i < path.Count; i++)
                if (i == 0 || i == path.Count - 1 || i % every == 0 || stops.Contains(i)) keep.Add(i);
            return keep;
        }

        /// Where the route passes over a cell: its centre at its drawn height, lifted (more from x8 out, with the drawn size).
        public Vector3 PathPoint(WalkCell cell) => CellCentreAt(cell, DisplayHeightOf(cell), PathLift * LegibilityScale(_visualStep));

        /// One numbered label per turn stop, placed over the stop's cell (PositionLabels keeps them on screen as the camera moves).
        private void ShowRouteLabels()
        {
            var stops = RouteForecast != null && RouteForecast.HasForecast ? RouteForecast.Stops : (IReadOnlyList<TurnStop>)Array.Empty<TurnStop>();
            while (_routeLabels.Count < stops.Count) _routeLabels.Add(MakeLabel($"Turn label {_routeLabels.Count + 1}", 20, new Vector2(30f, 30f)));
            for (int i = 0; i < _routeLabels.Count; i++)
            {
                var label = _routeLabels[i];
                label.Wanted = i < stops.Count;
                if (!label.Wanted) continue;
                var stop = stops[i];
                label.Text.text = stop.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture);
                label.Back.color = stop.Turn == 1 ? RouteLabelFirstColor : RouteLabelLaterColor;
                label.World = PathPoint(stop.Cell);
                label.Turn = stop.Turn;
                label.Cell = stop.Cell;
            }
            PositionLabels();
        }

        /// Round 14: the committed route, drawn apart from the preview: a dashed teal line over what is left of it, and a teal box
        /// per turn stop counted from now (1: where this turn leaves the unit; 2: the next turn's stop ...). Redrawn after every
        /// order change and every view change.
        public static readonly Color OrderColor = new Color(0.00f, 0.62f, 0.66f);
        /// Round 14 review (Codex 4): a route step on a floor with another walkable floor above it (the road under the deck), from x8
        /// out where one surface is drawn: dark slate and dashed, so the route is seen to pass underneath, never over the roof.
        public static readonly Color UnderColor = new Color(0.20f, 0.22f, 0.30f);
        public MeshRenderer PathUnderRenderer => _pathLineUnder;
        public IReadOnlyList<WalkCell> PathUnderCells => _pathUnder;
        private readonly List<WalkCell> _pathUnder = new List<WalkCell>();

        /// Whether a cell lies under another walkable floor of its own column (the only such place is the road under the deck).
        public bool IsBeneath(WalkCell cell)
        {
            var cells = _world.CellsIn(cell.Column);
            return cells.Count > 1 && cells[cells.Count - 1].Floor > cell.Floor;
        }
        public static readonly Color OrderLabelColor = new Color(0.00f, 0.40f, 0.44f, 0.92f);

        private void RedrawOrder()
        {
            _orderCellsDrawn.Clear();
            OrderForecast = null;
            var dashes = new List<(Vector3, Vector3)>();
            if (_orderLine != null && _walker.HasOrder)
            {
                var path = _walker.OrderPath;
                _orderCellsDrawn.AddRange(path);
                var costs = TurnForecast.StepCostsOf(_world, path);
                OrderForecast = TurnForecast.Split(path, costs, _walker.RemainingTenths, ForecastAllowanceTenths);
                var keep = Decimated(path, OrderForecast);
                float up = 0.04f * LegibilityScale(_visualStep);
                for (int i = 0; i + 1 < keep.Count; i++)
                {
                    var a = PathPoint(path[keep[i]]) + Vector3.up * up;
                    var b = PathPoint(path[keep[i + 1]]) + Vector3.up * up;
                    // Dashed: the middle 55 % of each drawn piece.
                    dashes.Add((Vector3.Lerp(a, b, 0.225f), Vector3.Lerp(a, b, 0.775f)));
                }
            }
            if (_orderLine != null) SetSegments(_orderLine, dashes, RouteWidth() * 0.9f, caps: false);
            var stops = OrderForecast != null && OrderForecast.HasForecast ? OrderForecast.Stops : (IReadOnlyList<TurnStop>)Array.Empty<TurnStop>();
            while (_orderLabels.Count < stops.Count) _orderLabels.Add(MakeLabel($"Order label {_orderLabels.Count + 1}", 18, new Vector2(28f, 28f)));
            for (int i = 0; i < _orderLabels.Count; i++)
            {
                var label = _orderLabels[i];
                label.Wanted = i < stops.Count;
                if (!label.Wanted) continue;
                var stop = stops[i];
                label.Text.text = stop.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture);
                label.Back.color = OrderLabelColor;
                label.World = PathPoint(stop.Cell);
                label.Turn = stop.Turn;
                label.Cell = stop.Cell;
                label.Rise = LabelRise + 34f; // above the preview's numbers where both sit on one cell
            }
            PositionLabels();
        }

        private void ShowHexHighlight(WalkCell? cell)
        {
            _hoverEdges.Clear();
            _neighbourEdges.Clear();
            var seen = new HashSet<(HexEdge3, int)>();
            if (cell.HasValue && ActiveScale == BrickScale.Fine)
            {
                foreach (var edge in BrickHexGrid.Edges3(cell.Value.Column))
                    if (seen.Add((edge, cell.Value.Floor))) _hoverEdges.Add((edge, cell.Value.Floor));
                // Round 13: no blue neighbour outlines any more (owner); _neighbourEdges stays empty.
            }
            float width = HighlightWidth(ActiveScale);
            _cubeEdges.Clear();
            if (ActiveScale != BrickScale.Fine && HoveredCube.HasValue)
                _cubeEdges.AddRange(BrickScaleMesh.CubeEdges(ActiveScale, HoveredCube.Value.cell, HoveredCube.Value.tier));
            SetPrisms(_cubeHighlight, _cubeEdges, width);
            // Round 11 (owner: "it should look like a single large cube at that scale"): at a coarse scale the hover lights
            // one cube and nothing else: no outline of the hexes under it, no lit blocks.
            SetSegments(_hoverHex, Segments(_hoverEdges, HoverLift), width, caps: true);
            SetSegments(_neighbourHexes, Segments(_neighbourEdges, NeighbourLift), width, caps: true);
        }

        private static List<(Vector3, Vector3)> Segments(List<(HexEdge3 edge, int floor)> edges, float lift)
        {
            var segments = new List<(Vector3, Vector3)>();
            foreach (var (edge, floor) in edges) AddEdge(segments, edge, floor, lift, dashed: false);
            return segments;
        }

        /// MOVEMENT (round 12): a click on the unit's own cell selects or deselects it. Round 14 (owner: "if you click on a path
        /// that's three away ... it should move to the one by the end of this turn, and then the next turn it should move to the
        /// two"): with the unit selected, a click COMMITS the whole route to the destination the preview shows, at any step
        /// (x1..x128), over budget or not: the unit walks this turn's part at once (animated) and waits; each end of turn (the
        /// end-turn key) walks the next part. It replaces any earlier order, from where the unit stands, with what is left this turn. Only a destination
        /// with no path (or none at all) is refused, and that changes nothing. Any click ends a running refusal flash first.
        private void Click()
        {
            if (RefusalFlashActive) EndRefusalFlash();
            if (ActiveScale != BrickScale.Fine || IsOverview) CoarseClicks++;
            if (IsOverview) OverviewClicks++;
            if (OnUnit())
            {
                if (EncounterPaused)
                {
                    // Round 19 review (Codex #2): while an encounter is open a click on the unit is held like any map click, so the
                    // selection the hand-back relies on ("click the destination again" resumes) is not toggled away.
                    LastPlan = null;
                    var held = _encounters.Issue(_walker.Position, _mode);
                    LastMove = $"Held (click on the unit): {_encounters.Open.RequestId} is open. {held.Note}. Nothing changed.";
                    RefreshHud();
                    return;
                }
                UnitSelected = !UnitSelected;
                LastPlan = null;
                LastMove = UnitSelected ? $"Unit selected on {_walker.Position}: click a hex to send it there."
                                        : $"Unit deselected: clicks only point. Click it again to select it.";
                UpdatePreview(redraw: true);
                RefreshHud();
                return;
            }
            if (!HoveredCell.HasValue && !OverviewHovered.HasValue)
            {
                LastPlan = null;
                LastMove = "No hex there: no order.";
            }
            else if (!UnitSelected)
            {
                LastPlan = null;
                LastMove = "No order: the unit is not selected (click it to select it).";
            }
            else if (EncounterPaused)
            {
                // Round 18: an open encounter holds the map: the director refuses the order and nothing changes.
                LastPlan = null;
                var held = _encounters.Issue(HoverDestination ?? _walker.Position, _mode);
                LastMove = $"Held (click): {_encounters.Open.RequestId} is open. {held.Note}. Nothing changed.";
            }
            else if (!HoverDestination.HasValue)
            {
                LastPlan = null;
                LastMove = OverviewHovered.HasValue && OverviewHovered.Value.Destination.HasValue ? $"No order: the unit already stands on this hex's centre ({_walker.Position})."
                         : OverviewHovered.HasValue ? "No order: outside the world." : "No order: this hex holds no ground here.";
            }
            else
            {
                int raisedBefore = _encounters?.RequestsRaised ?? 0;
                var step = _encounters != null ? _encounters.Issue(HoverDestination.Value, _mode) : _walker.Issue(HoverDestination.Value);
                var plan = step.Plan;
                LastPlan = plan;
                LastOrderStep = step;
                if (step.Accepted)
                {
                    _liveStalled = false;
                    StartAnimation(step.Walked);
                    int turns = TurnForecast.For(_world, plan, ForecastAllowanceTenths).Turns;
                    LastMove = $"Order to {plan.To}: {plan.StepCount} step{(plan.StepCount == 1 ? "" : "s")}, {BrickTerrainCosts.Format(plan.CostTenths)} in all, " +
                               $"{turns} turn{(turns == 1 ? "" : "s")}. This turn: walked {step.StepsWalked} for {BrickTerrainCosts.Format(step.SpentTenths)}" +
                               (step.Arrived ? ", arrived." : $", {step.Note}. {WalksOn()}") + EncounterRaisedNote(raisedBefore);
                }
                else
                {
                    Refusals++;
                    LastMove = $"Refused {plan.From} -> {plan.To}: {plan.Reason}. Nothing changed.";
                    StartRefusalFlash(plan.To);
                }
            }
            UpdatePreview(redraw: true); // re-planned from the unit's new place (or the same place), path redrawn
            RedrawOrder();
            RefreshHud();
        }

        // ------------------------------------------------------------------ round 14: the marker's animation

        /// Seconds the marker takes over one part of a route (any length): long enough to see it walk, short enough not to wait on.
        public const float WalkAnimationSeconds = 0.9f;

        /// Animates the marker along the cells just walked (the walker has already moved: this is the picture catching up). One
        /// polyline through the cells' drawn centres, walked at even speed over WalkAnimationSeconds; every frame's position is
        /// kept (AnimationTrace). Round 14 review (Codex 1): a walk that starts while another is under way waits for it (queued);
        /// no view or selection input ends a walk early, and a zoom re-draws the walk's points at the new step's heights, its
        /// progress kept.
        private readonly Queue<List<WalkCell>> _animQueue = new Queue<List<WalkCell>>();

        private void StartAnimation(IReadOnlyList<WalkCell> walked)
        {
            if (walked == null || walked.Count < 2) { if (!MarkerAnimating) PlaceMarker(); return; }
            if (MarkerAnimating) { _animQueue.Enqueue(new List<WalkCell>(walked)); return; }
            BeginWalk(walked);
        }

        private void BeginWalk(IReadOnlyList<WalkCell> walked)
        {
            _animTrace.Clear();
            _animCells.Clear();
            _animCells.AddRange(walked);
            ReprojectAnimation();
            _animDuration = WalkAnimationSeconds;
            _animStart = Time.unscaledTime;
            _marker.transform.position = _animPoints[0];
            _animTrace.Add((0f, _animPoints[0]));
        }

        /// The walk's points at the step on screen (cell centres at their drawn heights, the marker's lift).
        private void ReprojectAnimation()
        {
            _animPoints.Clear();
            foreach (var c in _animCells) _animPoints.Add(MarkerPoint(c));
        }

        private void TickAnimation()
        {
            if (!MarkerAnimating) return;
            float t = Mathf.Clamp01((Time.unscaledTime - _animStart) / _animDuration);
            _marker.transform.position = PointAlong(_animPoints, t);
            _animTrace.Add((Time.unscaledTime - _animStart, _marker.transform.position));
            if (t >= 1f) EndWalk();
        }

        /// A walk reached its end: the marker on the unit's cell, or the next queued walk begins.
        private void EndWalk()
        {
            _animStart = -1f;
            if (_animTrace.Count > 0) _animTrace.Add((_animDuration, _animPoints.Count > 0 ? _animPoints[_animPoints.Count - 1] : _marker.transform.position));
            if (_animQueue.Count > 0) { BeginWalk(_animQueue.Dequeue()); return; }
            PlaceMarker();
        }

        /// The point a fraction t of the way along a polyline, by length.
        public static Vector3 PointAlong(IReadOnlyList<Vector3> points, float t)
        {
            if (points.Count == 0) return Vector3.zero;
            if (points.Count == 1 || t <= 0f) return points[0];
            float total = 0f;
            for (int i = 0; i + 1 < points.Count; i++) total += (points[i + 1] - points[i]).magnitude;
            float want = t * total;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                float len = (points[i + 1] - points[i]).magnitude;
                if (want <= len || i + 2 == points.Count) return len > 0f ? Vector3.Lerp(points[i], points[i + 1], Mathf.Clamp01(want / len)) : points[i + 1];
                want -= len;
            }
            return points[points.Count - 1];
        }

        /// A refusal flashes the marker and the refused cell's outline red for RefusalFlashSeconds.
        /// At a coarse scale (round 12) the refusal flashes the lit cube red instead: no fine outline is drawn there, so the
        /// one cube stays the only highlight (round 11).
        private void StartRefusalFlash(WalkCell refused)
        {
            RefusedCell = refused;
            _refusedEdges.Clear();
            _refusedCube = ActiveScale != BrickScale.Fine;
            if (_refusedCube) PaperMaterials.SetColor(_cubeHighlight, RefusedColor);
            else foreach (var edge in BrickHexGrid.Edges3(refused.Column)) _refusedEdges.Add((edge, refused.Floor));
            SetSegments(_refusedHex, Segments(_refusedEdges, RefusedLift), HighlightLineWidth, caps: true);
            PaperMaterials.SetColor(_marker, RefusedColor);
            _flashUntil = Time.unscaledTime + RefusalFlashSeconds;
        }

        private void EndRefusalFlash()
        {
            _flashUntil = -1f;
            RefusedCell = null;
            _refusedEdges.Clear();
            if (_refusedCube) PaperMaterials.SetColor(_cubeHighlight, HoverHexColor);
            _refusedCube = false;
            SetSegments(_refusedHex, new List<(Vector3, Vector3)>(), HighlightLineWidth, caps: true);
            PaperMaterials.SetColor(_marker, MarkerColor);
        }

        /// Round 12: whether a running refusal flash shows on the lit cube (a coarse scale) rather than a fine outline.
        public bool RefusedCubeFlash => RefusalFlashActive && _refusedCube;

        /// Both HUD blocks sit on a translucent dark panel, so white text stays readable over lit cubes (round 8
        /// review). Each panel is drawn before (behind) its text and resized to the laid-out text on every refresh.
        private void BuildHud()
        {
            var canvasGo = new GameObject("Canvas");
            canvasGo.transform.SetParent(transform, worldPositionStays: false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGo.AddComponent<CanvasScaler>();

            // Round 13: map labels go on a full-screen layer made first, so the HUD panels draw over them.
            var layer = new GameObject("Map labels", typeof(RectTransform));
            layer.transform.SetParent(canvasGo.transform, worldPositionStays: false);
            _labelLayer = layer.GetComponent<RectTransform>();
            _labelLayer.anchorMin = Vector2.zero;
            _labelLayer.anchorMax = Vector2.one;
            _labelLayer.offsetMin = _labelLayer.offsetMax = Vector2.zero;

            var topLeft = new Vector2(0, 1);
            var topRight = new Vector2(1, 1);
            _statusPanel = MakePanel(canvasGo.transform, "BrickStatusPanel", topLeft, new Vector2(16 - HudPanelPadding, -16 + HudPanelPadding));
            _helpPanel = MakePanel(canvasGo.transform, "BrickHelpPanel", topRight, new Vector2(-16 + HudPanelPadding, -16 + HudPanelPadding));
            _status = MakeText(canvasGo.transform, "BrickStatus", topLeft, new Vector2(16, -16),
                               new Vector2(360, 340), TextAnchor.UpperLeft, HorizontalWrapMode.Overflow);
            _help = MakeText(canvasGo.transform, "BrickHelp", topRight, new Vector2(-16, -16),
                             new Vector2(330, 360), TextAnchor.UpperRight, HorizontalWrapMode.Wrap); // round 14: narrower, so the map shows

            // Round 16 (playtest request: "a button that disables the debug info"): H has hidden both panels since round 14,
            // but only one line in the middle of a panel said so, and nothing said how to bring them back. This hint stays on
            // screen either way and names the key. Text only: nothing reads clicks from the HUD, and H stays the only key for it.
            var bottomLeft = Vector2.zero;
            _hudHintPanel = MakePanel(canvasGo.transform, "BrickHudHintPanel", bottomLeft, new Vector2(16 - HudPanelPadding, 16 - HudPanelPadding));
            _hudHint = MakeText(canvasGo.transform, "BrickHudHint", bottomLeft, new Vector2(16, 16),
                                new Vector2(200, 20), TextAnchor.LowerLeft, HorizontalWrapMode.Overflow);
            ShowHudHint();
        }

        /// Round 16: the hint's words for the panels shown or hidden.
        public static string HudHintText(bool panelsShown) => panelsShown ? "H: hide info" : "H: show info";

        private void ShowHudHint()
        {
            _hudHint.text = HudHintText(HudShown);
            FitPanel(_hudHintPanel, _hudHint);
        }

        /// Round 18: the encounter banner, bottom centre, on its own panel (only with the encounter slice). H does not hide it: an
        /// open encounter and its way out must stay on screen with the info panels off.
        public const float EncounterBannerWidth = 600f;
        public const float EncounterBannerLeft = 232f; // pixels from the left: right of the H hint's box (16 + 200 + 16)

        private void BuildEncounterBanner()
        {
            if (_encounters == null || _labelLayer == null) return;
            var canvas = _labelLayer.parent;
            // Round 18 review: bottom left, just right of the H hint, EncounterBannerWidth wide: at 1280 x 720 it clears the help panel
            // (top right, down the right edge) and the hint.
            var corner = Vector2.zero;
            _encounterPanel = MakePanel(canvas, "BrickEncounterPanel", corner, new Vector2(EncounterBannerLeft - HudPanelPadding, 16f - HudPanelPadding));
            _encounterText = MakeText(canvas, "BrickEncounterText", corner, new Vector2(EncounterBannerLeft, 16f),
                                      new Vector2(EncounterBannerWidth, 20f), TextAnchor.LowerLeft, HorizontalWrapMode.Wrap);
            RefreshEncounterBanner();
        }

        private void RefreshEncounterBanner()
        {
            if (_encounterText == null) return;
            _encounterText.text = BrickEncounterText.Banner(_encounters);
            var image = _encounterPanel.GetComponent<Image>();
            if (image != null) image.color = EncounterPaused ? EncounterOpenPanelColor : HudPanelColor;
            FitPanel(_encounterPanel, _encounterText);
        }

        /// Round 18: the encounter banner's rectangle on screen (pixels from the bottom left); empty without the slice.
        public Rect EncounterBannerScreenRect()
        {
            if (_encounterPanel == null) return Rect.zero;
            var canvas = _encounterPanel.GetComponentInParent<Canvas>();
            var cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var corners = new Vector3[4];
            _encounterPanel.GetWorldCorners(corners);
            var a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            var b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        private static RectTransform MakePanel(Transform parent, string name, Vector2 corner, Vector2 offset)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = corner;
            rt.anchorMax = corner;
            rt.pivot = corner;
            rt.anchoredPosition = offset;
            var image = go.AddComponent<Image>();
            image.color = HudPanelColor;
            image.raycastTarget = false;
            return rt;
        }

        /// Round 13: a map label: a small dark box with bold white text, its bottom centre just above its world point.
        private MapLabel MakeLabel(string name, int fontSize, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(_labelLayer, worldPositionStays: false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = size;
            var back = go.AddComponent<Image>();
            back.raycastTarget = false;
            var textGo = new GameObject("Text", typeof(RectTransform));
            textGo.transform.SetParent(go.transform, worldPositionStays: false);
            var trt = textGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = trt.offsetMax = Vector2.zero;
            var text = textGo.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            go.SetActive(false);
            return new MapLabel { Rect = rt, Back = back, Text = text };
        }

        public const float LabelRise = 8f; // pixels between a label's world point and its box

        /// Keeps every wanted label by its world point (hidden when that point is behind the camera or off the screen), its box
        /// wholly on screen and clear of the labels placed before it (PlaceLabel). Called after each redraw and every frame, so
        /// labels follow turns and zooms.
        private void PositionLabels()
        {
            if (_cam == null) return;
            float width = _cam.pixelWidth, height = _cam.pixelHeight;
            // Round 14: the HUD panels count as taken, so a number or a place name is put beside them rather than under them.
            var taken = new List<Rect>(HudPanelScreenRects());
            if (_hudHintPanel != null) taken.Add(HudHintScreenRect()); // round 16: and the H hint
            if (_encounterPanel != null) taken.Add(EncounterBannerScreenRect()); // round 18: and the encounter banner
            // Round 14 review (Codex 5, AGY 1): the unit's place label rides on the marker as drawn (walking or standing).
            if (_placeLabels.Count > 1 && _placeLabels[1].Wanted && _marker != null)
                _placeLabels[1].World = _marker.transform.position + Vector3.up * (MarkerHeight * 0.5f * LegibilityScale(_visualStep));
            foreach (var list in new[] { _routeLabels, _orderLabels, _placeLabels })
                foreach (var label in list)
                {
                    bool show = false;
                    if (label.Wanted)
                    {
                        var sp = _cam.WorldToScreenPoint(label.World);
                        label.Screen = new Vector2(sp.x, sp.y);
                        show = sp.z > 0f && sp.x >= 0f && sp.y >= 0f && sp.x <= width && sp.y <= height;
                        if (show)
                        {
                            label.Box = PlaceLabel(label.Screen, label.Rect.sizeDelta, label.Rise, taken, width, height);
                            taken.Add(label.Box);
                            label.Rect.anchoredPosition = new Vector2(Mathf.Round(label.Box.center.x), Mathf.Round(label.Box.yMin));
                        }
                    }
                    label.OnScreen = show;
                    if (label.Rect.gameObject.activeSelf != show) label.Rect.gameObject.SetActive(show);
                }
        }

        /// Round 14: H hides or shows both HUD panels (a view: it changes nothing else), so a unit walked far from the board, its
        /// route and its numbers can be seen where the panels would cover them.
        public bool HudShown { get; private set; } = true;

        private void ToggleHud()
        {
            HudShown = !HudShown;
            foreach (var go in new[] { _statusPanel.gameObject, _helpPanel.gameObject, _status.gameObject, _help.gameObject }) go.SetActive(HudShown);
            ShowHudHint(); // round 16: the hint stays, and now names the other way
            PositionLabels();
        }

        /// Round 16: the H hint's rectangle on screen (pixels from the bottom left), panels shown or not, so map labels keep
        /// clear of it as they do of the panels.
        public Rect HudHintScreenRect()
        {
            if (_hudHintPanel == null) return Rect.zero;
            var canvas = _hudHintPanel.GetComponentInParent<Canvas>();
            var cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var corners = new Vector3[4];
            _hudHintPanel.GetWorldCorners(corners);
            var a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            var b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        /// The two HUD panels' rectangles on screen (pixels from the bottom left), whichever way the canvas is rendered; none while
        /// the panels are hidden (H).
        public List<Rect> HudPanelScreenRects()
        {
            var rects = new List<Rect>();
            if (_statusPanel == null || _cam == null || !HudShown) return rects;
            var canvas = _statusPanel.GetComponentInParent<Canvas>();
            var cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var corners = new Vector3[4];
            foreach (var panel in new[] { _statusPanel, _helpPanel })
            {
                panel.GetWorldCorners(corners);
                var a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
                var b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
                rects.Add(Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y)));
            }
            return rects;
        }

        /// Round 13 review (Codex B1: a "1" at y = 697 of 720 was drawn half off the top; AGY: route numbers can crowd): a label's
        /// box near its point, wholly on screen and clear of the boxes already placed. Tried in order: above the point by its
        /// rise, below it, then one box further up, one further down, and so on; the first position on screen and clear wins
        /// (if none is clear, the first on screen). Pixels from the bottom left.
        public static Rect PlaceLabel(Vector2 point, Vector2 size, float rise, IReadOnlyList<Rect> taken, float width, float height)
        {
            // Round 14: candidates above and below the point, a box apart, over the whole screen height, and one or two boxes to
            // either side; the nearest to the preferred box (above the point by its rise) that is on screen and clear wins. With the
            // HUD panels among the taken boxes and many stops close together (a long route at x64), up-and-down alone ran out.
            float preferredX = point.x - size.x * 0.5f, preferredY = point.y + rise;
            int rows = Mathf.CeilToInt(height / (size.y + 2f)) + 1;
            Rect? best = null, first = null;
            float bestD = float.MaxValue;
            foreach (float dx in new[] { 0f, -(size.x + 2f), size.x + 2f, -2f * (size.x + 2f), 2f * (size.x + 2f) })
            {
                float x = Mathf.Clamp(preferredX + dx, 0f, Mathf.Max(0f, width - size.x));
                for (int k = 0; k <= 2 * rows; k++)
                {
                    float step = (k / 2) * (size.y + 2f);
                    float y = k % 2 == 0 ? point.y + rise + step : point.y - rise - size.y - step;
                    if (y < 0f || y + size.y > height) continue;
                    var box = new Rect(x, y, size.x, size.y);
                    if (!first.HasValue) first = box;
                    float d = Mathf.Abs(x - preferredX) + Mathf.Abs(y - preferredY);
                    if (d >= bestD) continue;
                    bool clear = true;
                    foreach (var t in taken)
                        if (t.Overlaps(box)) { clear = false; break; }
                    if (clear) { best = box; bestD = d; }
                }
            }
            return best ?? first ?? new Rect(Mathf.Clamp(preferredX, 0f, Mathf.Max(0f, width - size.x)), Mathf.Clamp(preferredY, 0f, Mathf.Max(0f, height - size.y)), size.x, size.y);
        }

        /// Round 13: at the overview steps, where the playable board and the unit are, named on the map.
        private void ShowPlaceLabels()
        {
            if (_labelLayer == null) return;
            while (_placeLabels.Count < 2) _placeLabels.Add(MakeLabel($"Place label {_placeLabels.Count + 1}", 15, new Vector2(120f, 22f)));
            bool show = IsOverview;
            var board = _placeLabels[0];
            board.Wanted = show;
            board.Text.text = "home board";
            board.Back.color = PlaceLabelColor;
            board.Rect.sizeDelta = new Vector2(104f, 22f);
            double bx = 7.5, bz = 4.0; // the board's footprint centre (cubes x -8..23, z -8..16)
            double bh = DrawnGroundAt(bx, bz);
            board.World = new Vector3((float)bx, (float)(double.IsNaN(bh) ? BrickWorld.BaseFloor : bh), (float)bz) * Pitch;
            var unit = _placeLabels[1];
            unit.Wanted = show;
            unit.Text.text = "unit";
            unit.Back.color = PlaceLabelColor;
            unit.Rect.sizeDelta = new Vector2(48f, 22f);
            unit.Rise = LabelRise + 26f; // a box higher than the board's label: at x128 the two points are a few pixels apart
            unit.World = CellCentreAt(_walker.Position, DisplayHeightOf(_walker.Position), (MarkerLift + MarkerHeight) * LegibilityScale(_visualStep));
            PositionLabels();
        }

        /// The laid-out size of a HUD text: its longest line (or its box width, if it wraps) by its height.
        public static Vector2 LaidOutSize(Text text) =>
            new Vector2(text.horizontalOverflow == HorizontalWrapMode.Overflow ? text.preferredWidth : text.rectTransform.sizeDelta.x,
                        text.preferredHeight);

        private static void FitPanel(RectTransform panel, Text text)
            => panel.sizeDelta = LaidOutSize(text) + 2f * HudPanelPadding * Vector2.one;

        /// Round 14: 14 px (was 16): both panels take about a quarter less of the 1280 x 720 view, so a unit walked far from the
        /// board, its route and its numbers are less often under them.
        public const int HudFontSize = 14;

        // Same look as HudView's texts: legacy font, white with a dark shadow.
        private static Text MakeText(Transform parent, string name, Vector2 corner, Vector2 offset,
                                     Vector2 size, TextAnchor alignment, HorizontalWrapMode wrap)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = corner;
            rt.anchorMax = corner;
            rt.pivot = corner;
            rt.anchoredPosition = offset;
            rt.sizeDelta = size;

            var text = go.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = HudFontSize;
            text.color = Color.white;
            text.alignment = alignment;
            text.horizontalOverflow = wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;

            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(1, -1);
            return text;
        }

        public static string CellName(WalkCell cell, BrickWalkGrid grid) =>
            $"{cell} {BrickTerrainCosts.NameOf(grid.TerrainOf(cell))}";

        /// The cost table as the HUD shows it, straight from BrickTerrainCosts, two kinds to a line.
        private static string CostLines()
        {
            var entries = BrickTerrainCosts.Table.Select(p => $"{BrickTerrainCosts.NameOf(p.Key)} {BrickTerrainCosts.Format(p.Value)}").ToList();
            var lines = new List<string>();
            for (int i = 0; i < entries.Count; i += 2)
                lines.Add("  " + string.Join(", ", entries.Skip(i).Take(2)));
            return string.Join(",\n", lines);
        }

        private string CutawayText() =>
            _cut == BrickWalkPicking.NoCut ? "Cutaway: off. C: deeper. V: show all." : $"Cutaway: above f{_cut} hidden. C: deeper. V: all.";

        /// The terrain as drawn now, by size: the cubes below the cut, or the scale's meshes at this cut (round 9 review: so
        /// the cutaway lowers the count). Round 11 review (Codex): not called "drawn", since some may be out of view. Round 14:
        /// the board's cubes and the ring's apart, and from x8 out the sampled world with the board's share of its triangles.
        private string ZoomText()
        {
            if (IsOverview)
            {
                var o = ActiveOverview;
                return $"Terrain: the world sampled every {BrickScaleLadder.Exact((decimal)o.Grid.Spacing)} cubes, board and world alike:\n" +
                       $"  {o.Grid.PointCount} points, {o.Grid.DrawnTriangles} triangles ({o.Grid.BoardTriangles} over the board).";
            }
            switch (_terrainScale)
            {
                case BrickScale.Fine: return $"Terrain: {FineCubesDrawn} board cubes + the ring's cubes (one mesh),\n  far ground {(_farGrid != null ? _farGrid.DrawnTriangles : 0)} triangles.";
                default: return $"Terrain: {TerrainMeshesDrawn} meshes (one per cube), {TerrainTrianglesDrawn} triangles,\n  board and ring alike; far ground {(_farGrid != null ? _farGrid.DrawnTriangles : 0)} triangles.";
            }
        }

        /// The fine cubes drawn now: the board's below the cut, when the terrain is drawn in cubes; none otherwise.
        public int FineCubesDrawn => _terrainScale == BrickScale.Fine && !IsOverview ? _cubes.Keys.Count(c => c.Y < _cut) : 0;

        /// Round 13 (C.3): which decimal gameplay scale is shown, which binary visual step is drawing, and the exact ratio. Round 14:
        /// the decimal scale is now the TIME TIER (it sets the turn's length), named as such.
        public string LadderText()
        {
            int k = _visualStep, g = GameplayScale;
            return $"SCALES: visual step {k} of 0-{BrickScaleLadder.TopVisualStep} = {BrickScaleLadder.VisualName(k)} (binary LOD)\n" +
                   $"  gameplay scale {g} = {BrickScaleLadder.GameplayName(g)} (decimal) = the time tier:\n    {BrickScaleLadder.TimeTierText(g)}\n" +
                   $"  hex / space = {BrickScaleLadder.RatioText(k, g)} (exact)";
        }

        private string ScaleText()
        {
            int k = _visualStep;
            long across = BrickScaleLadder.VisualFactor(k);
            if (IsOverview)
                return $"Hexes: {BrickScaleLadder.VisualName(k)}: one hex = one chunk column of {BrickScaleLadder.VisualCubeSize(k)} cubes\n" +
                       $"  ({across} base hexes across); {ActiveOverview.VisualHexes} drawn.";
            var level = ActiveLevel;
            int whole = level.Cells.Count(level.IsComplete);
            switch (ActiveScale)
            {
                case BrickScale.Fine: return $"Hexes: FINE (chunk columns), pitch 2:\n  {_world.BoardGrid.Cells.Count} cells on the board, {_grid.Cells.Count} with the ring.";
                case BrickScale.Parent: return $"Hexes: PARENTS (2x2x2 chunks), pitch 4:\n  {level.Cells.Count} here ({whole} whole), {level.Surfaces.Count} surfaces.";
                default: return $"Hexes: GRANDPARENTS (2x2x2 parents), pitch 8:\n  {level.Cells.Count} here ({whole} whole), {level.Surfaces.Count} surfaces.";
            }
        }

        private static string Hexes(int n) => n == 1 ? "1 hex" : $"{n} hexes";

        /// "whole: 4 chunk columns", "cut by the board's edge: 2 of its 4 chunk columns", or "off the board: none of its
        /// 4 chunk columns" (round 10 review, Gemini: the hexagon of a cell that owns no column on the board can still
        /// reach over an edge hex; pre-review that read "cut by the board's edge: 0 of its 4"). Round 14: of the detail grid.
        public static string ExtentText(int onBoard, int size) =>
            onBoard == size ? $"whole: {size} chunk columns"
            : onBoard == 0 ? $"off the detail grid: none of its {size} chunk columns"
            : $"cut by the detail grid's edge: {onBoard} of its {size} chunk columns";

        private string Extent(CoarseCell cell) =>
            ExtentText(LevelOf(cell.Scale).MembersOnBoard(cell).Count, BrickScales.ColumnsPerCell(cell.Scale));

        /// Round 14 (packet C.5): the four quantities, always apart. TIME: which turn, its tier and what a turn of it is (and the
        /// tier the end-turn key would latch at this zoom). THIS TURN: the movement left now. The route's DISTANCE is on the route's line
        /// (PlanText). ZOOM: which binary step draws, and that drawing moves and spends nothing.
        public string TimeText() =>
            $"TIME: turn {_walker.Turn}, {TierText(_walker.TurnTier)}.\n" +
            $"  {BrickControls.EndTurnKey} starts turn {_walker.Turn + 1} at {TierText(NextTurnTier)} (this zoom's)." +
            // Round 15 (owner: the jump in a turn's length "wasn't immediately clear"): said in so many words when it is coming.
            (NextTurnTier != _walker.TurnTier
                ? $"\n  NOTE: this zoom is time tier {NextTurnTier}: from the next turn, a turn lasts " +
                  $"{BaseTurns(NextTurnTier)} base turn{(BaseTurns(NextTurnTier) == 1 ? "" : "s")}, not {BaseTurns(_walker.TurnTier)}."
                : "");

        private static int BaseTurns(int tier) => (int)Math.Round(BrickScaleLadder.TurnLengthInBaseTurns(tier));

        /// Round 15: a time tier in words with the zooms that show it ("time tier 1 (zooms x16-x64): a turn = 2 base turns ...").
        public static string TierText(int tier) =>
            BrickScaleLadder.TimeTierText(tier).Replace($"time tier {tier}:", $"time tier {tier} (zooms {TierZooms(tier)}):");

        /// Round 15: the zooms whose time tier is this one, first to last ("x1-x8", "x16-x64", "x128").
        public static string TierZooms(int tier)
        {
            int first = -1, last = -1;
            for (int k = 0; k <= BrickScaleLadder.TopVisualStep; k++)
                if (BrickScaleLadder.TimeTierAt(k) == tier)
                {
                    if (first < 0) first = k;
                    last = k;
                }
            if (first < 0) return "none";
            return first == last ? BrickScaleLadder.VisualName(first) : $"{BrickScaleLadder.VisualName(first)}-{BrickScaleLadder.VisualName(last)}";
        }

        /// Round 15: where the view is, once it has been moved from home ("" at home).
        public string ViewLine()
        {
            if (ViewAtHome) return "";
            var focus = OrbitPivot;
            var column = BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(focus.x / Pitch), (int)Math.Floor(focus.z / Pitch)));
            var home = HomeFocus;
            float away = new Vector2(focus.x - home.x, focus.z - home.z).magnitude / Pitch;
            return $"VIEW: centred near [{column.Column},{column.Row}], {away:0} cubes from home (R: home, F: the unit).";
        }

        public string ThisTurnText() =>
            $"THIS TURN: {BrickTerrainCosts.Format(_walker.RemainingTenths)} of {BrickTerrainCosts.Format(_walker.TurnAllowanceTenths)} movement left.";

        public string ZoomLine() =>
            $"ZOOM: visual step {_visualStep} = {BrickScaleLadder.VisualName(_visualStep)}: drawing only (moves nothing, spends nothing).";

        /// Round 12's line, kept for the fine scale's readers: this turn's movement, in steps and at a coarse scale its moves.
        public string MovementText(BrickScale scale)
        {
            string left = BrickTerrainCosts.Format(_walker.RemainingTenths), all = BrickTerrainCosts.Format(_walker.TurnAllowanceTenths);
            return $"Turn {_walker.Turn}: {left} of {all} steps left" +
                   (scale == BrickScale.Fine ? "." : $" = {BrickMovementUnits.Format(_walker.RemainingTenths, scale)} {BrickMovementUnits.Noun(scale)}.");
        }

        /// Round 12: the move a click would make, as the HUD shows it.
        /// Round 12 review: the HUD's line while the pointer is on the unit's own cell, where a click never moves.
        public static string OwnCellText(bool selected) =>
            selected ? "Click here: deselect the unit (no move)." : "Click here: select the unit.";

        /// Round 14: a route's DISTANCE: its fine steps and its movement cost, and how many hexes of the step on screen it spans
        /// end to end (hex distance between the two ends' cells at this step), exact.
        public string DistanceText(WalkPlan plan)
        {
            int k = _visualStep;
            var a = BrickHexGrid.Centre3(plan.From.Column);
            var b = BrickHexGrid.Centre3(plan.To.Column);
            var ca = BrickScaleLadder.ActionableCellAt(k, a.X3 / 3.0, a.Z3 / 3.0);
            var cb = BrickScaleLadder.ActionableCellAt(k, b.X3 / 3.0, b.Z3 / 3.0);
            int hexes = BrickTerrain.HexDistance(new BrickChunk(ca.column, ca.row), new BrickChunk(cb.column, cb.row));
            return $"DISTANCE: {plan.StepCount} fine step{(plan.StepCount == 1 ? "" : "s")} = {BrickTerrainCosts.Format(plan.CostTenths)} movement; " +
                   $"{hexes} {BrickScaleLadder.VisualName(k)} hex{(hexes == 1 ? "" : "es")} end to end.";
        }

        /// The preview's line for a plan. Round 14: the route a click would COMMIT; its distance; its turns (the forecast).
        public string PlanText(WalkPlan plan, bool destinationHidden = false)
        {
            string where = "Route to " + plan.To + (destinationHidden ? " " + HiddenDestinationNote : "");
            switch (plan.Kind)
            {
                case WalkPlanKind.Move:
                case WalkPlanKind.TooFar:
                    return $"{where} (a click commits it):\n{DistanceText(plan)}";
                default:
                    return $"{where}: {plan.Reason}. A click is refused.";
            }
        }

        /// What a click at the pointer would do: on the unit, select or deselect it; elsewhere, with the unit selected, the route.
        private string PointerClickText() =>
            OnUnit() ? "\n" + OwnCellText(UnitSelected)
            : HoverPlan != null ? "\n" + PlanText(HoverPlan, !IsOverview && !OverviewHovered.HasValue && !IsShown(HoverPlan.To)) + RouteLine(HoverPlan, RouteForecast) : "";

        private static string RouteLine(WalkPlan plan, TurnForecast forecast)
        {
            string text = ForecastText(plan, forecast);
            return text.Length == 0 ? "" : "\n" + text;
        }

        /// Round 13: the route's turn forecast in words. Round 14: a click commits the whole route and the unit walks it a turn at a
        /// time, so this is the schedule a click would start.
        public static string ForecastText(WalkPlan plan, TurnForecast forecast)
        {
            if (plan == null || (plan.Kind != WalkPlanKind.Move && plan.Kind != WalkPlanKind.TooFar)) return "";
            if (forecast == null) return "";
            if (!forecast.HasForecast) return $"Route: {forecast.NoForecastReason}. No turn numbers.";
            if (forecast.Turns == 1) return "Route: 1 turn (label 1): reached this turn.";
            var parts = new List<string>();
            foreach (var stop in forecast.Stops)
                parts.Add(stop.PathIndex == plan.Path.Count - 1
                    ? $"{stop.Turn} reaches it ({BrickTerrainCosts.Format(stop.SpentTenths)} of {BrickTerrainCosts.Format(stop.BudgetTenths)})"
                    : $"{stop.Turn} ends at {stop.Cell} ({BrickTerrainCosts.Format(stop.SpentTenths)} of {BrickTerrainCosts.Format(stop.BudgetTenths)})");
            // Round 15 review (AGY 2): a far route (a pan makes them easy) lists its first three stops and the last, as the order does.
            if (parts.Count > 5) parts = parts.Take(3).Concat(new[] { $"... {parts.Count - 4} more" }).Concat(parts.Skip(parts.Count - 1)).ToList();
            return $"Route, {forecast.Turns} turns: " + string.Join("; ", parts) + ".";
        }

        /// Round 14: the committed route in words (dashed teal on the map).
        public string OrderText()
        {
            if (!_walker.HasOrder) return "ORDER: none.";
            var f = OrderForecast;
            // Round 15: a far order (a pan makes them easy) can take dozens of turns; the panel lists the first three and the last.
            var words = f != null && f.HasForecast
                ? f.Stops.Select(st => st.PathIndex == _walker.OrderPath.Count - 1 ? $"{st.Turn} arrives" : $"{st.Turn} ends at {st.Cell}").ToList()
                : new List<string>();
            if (words.Count > 5) words = words.Take(3).Concat(new[] { $"... {words.Count - 4} more" }).Concat(words.Skip(words.Count - 1)).ToList();
            string sched = f != null && f.HasForecast ? string.Join("; ", words) : (f != null ? f.NoForecastReason : "");
            return $"ORDER (dashed teal): to {_walker.OrderDestination}, {_walker.OrderPath.Count - 1} steps left; turns from now: {sched}.\n" +
                   (_mode == MoveMode.Live
                       ? "  Live: it walks on by itself; Esc or right-click cancels it." // round 15 (Amendment 2)
                       : _walker.NextStepPayable // round 18 review: an encounter stopped it with movement left this turn
                           ? (BrickControls.EndTurnSpendsMovementLeft
                               ? $"  {BrickControls.EndTurnKey} walks on now ({BrickTerrainCosts.Format(_walker.RemainingTenths)} left this turn); Esc or right-click cancels it."
                               : _resumeRoute // round 21: the resume route's key
                                   ? $"  {BrickControls.ResumeKey} resumes it now ({BrickTerrainCosts.Format(_walker.RemainingTenths)} left this turn; a click on the destination re-issues it); {BrickControls.EndTurnKey} ends the turn; Esc or right-click cancels it."
                                   : $"  Click the destination to walk on now ({BrickTerrainCosts.Format(_walker.RemainingTenths)} left this turn); {BrickControls.EndTurnKey} ends the turn; Esc or right-click cancels it.")
                           : $"  {BrickControls.EndTurnKey} walks the next part; Esc or right-click cancels it.");
        }

        private void RefreshHud()
        {
            if (_status == null) return;
            var deck = _world.BoardGrid.CellsIn(new BrickChunk(1, 2));
            // Short lines: the block stays in the sky beside the board at 1280 x 720 (round 8 review: contrast).
            _status.text =
                "BRICK TERRAIN: hexes on walkable surfaces\n" +
                $"Board {Columns} x {Rows} chunk columns, {_cubes.Count} cubes, {_world.BoardGrid.Cells.Count} cells,\n" +
                $"  inside one world: ring of {_world.RingWidth} columns, ground beyond.\n" +
                $"[1,2] has {deck.Count} cells: " + string.Join(" and ", deck.Select(c => "f" + c.Floor)) + " (f = floor).\n" +
                "Rules (3D): walk = same floor or a\n" +
                $"  {BrickWalkGrid.MaxStep}-cube step, with {BrickWalkGrid.Headroom} cubes of headroom.\n" +
                "  Anything else is blocked.\n" +
                "Step costs (by the hex you step onto):\n" +
                CostLines() + "\n" +
                BrickTerrainCosts.Provenance + "\n" +
                "  (the step, headroom and costs above).\n" +
                CutawayText() + "\n" +
                "Pan: W/A/S/D. Turn/tilt: middle-drag, Q/E, PgUp/PgDn.\n" +
                "R: view home. F: to the unit. L: live/turn-based.\n" +
                "Wheel: up zooms in, down zooms out. H: panels off/on.\n" +
                ScaleText() + "\n" +
                ZoomText() + "\n" +
                LadderText() + "\n" +
                $"Movement a turn: tier 0 {BrickTerrainCosts.Format(BrickScaleLadder.TurnAllowanceTenths(0))}, tier 1 {BrickTerrainCosts.Format(BrickScaleLadder.TurnAllowanceTenths(1))}, " +
                $"tier 2 {BrickTerrainCosts.Format(BrickScaleLadder.TurnAllowanceTenths(2))}\n" +
                $"  (provisional). {BrickControls.EndTurnKey}: end the turn.\n" +
                (_resumeRoute ? $"{BrickControls.ResumeKey}: resume the kept order with the movement left this turn.\n" : "") + // round 21
                (_planet != null ? _planet.HudText(_planetZoom) + "\n" : "") + // round 24
                "Views (cut, pan, turn, zoom) cost nothing.";

            var scale = ActiveScale;
            string pointer;
            if (OverviewHovered.HasValue)
            {
                var pt = OverviewHovered.Value;
                int k = pt.Step;
                pointer = $"Pointer: hex {BrickScaleLadder.VisualCellName(k, pt.Visual.column, pt.Visual.row)} (one chunk column, " +
                          $"{BrickScaleLadder.VisualCubeSize(k)} cubes across) on {(pt.OnBoard ? "the board" : "the world")}, height {pt.Hit.y / Pitch:0.0}." +
                          (k >= 1 ? $"\nLit: its cube, layers {pt.Tier * BrickScaleLadder.VisualCubeSize(k)}-{(pt.Tier + 1) * BrickScaleLadder.VisualCubeSize(k)}." : "") +
                          (pt.Destination.HasValue ? $"\nIts centre: {CellName(pt.Destination.Value)}." : "\nOutside the world: no ground to go to.") +
                          PointerClickText();
            }
            else if (scale != BrickScale.Fine && HoveredCell.HasValue && HoveredCoarseCell.HasValue)
            {
                var k = HoveredCoarseCell.Value;
                pointer = $"Pointer: {BrickScales.NameOf(scale)} {k} ({Extent(k)})";
                var s = HoveredSurface;
                if (s != null)
                {
                    var all = ActiveLevel.SurfacesOf(k);
                    pointer += $", surface {s.Index} of {all.Count}: {s.FloorText}, {Hexes(s.Members.Count)} ({s.MixText}).";
                    var others = all.Where(o => o != s).ToList();
                    if (others.Count > 0)
                        pointer += (others.Count == 1 ? " Other surface: " : " Other surfaces: ") +
                                   string.Join("; ", others.Take(3).Select(o => $"{o.FloorText}, {Hexes(o.Members.Count)}" +
                                       (o.Members.All(m => !IsShown(m)) ? " (hidden by the cutaway)" : ""))) +
                                   (others.Count > 3 ? "; ..." : "") + ".";
                }
                else if (ActiveLevel.TryGetSurface(HoveredCell.Value, out var owned))
                    pointer += $". The ground here is owned by {owned.Cell} (its surface {owned.Index}): at this spot the drawn " +
                               "hexagon and the owned volume disagree.";
                pointer += $"\nFine hex under the pointer: {CellName(HoveredCell.Value, _grid)}.";
                if (HoveredCube.HasValue)
                {
                    int cs = BrickScaleMesh.CubeSizeOf(scale), t = HoveredCube.Value.tier;
                    pointer += $"\nLit: the cube of {k}, layers {t * cs}-{(t + 1) * cs} ({cs} x {cs} x {cs} cubes).";
                }
                pointer += PointerClickText();
            }
            else if (HoveredCell.HasValue)
            {
                var cell = HoveredCell.Value;
                var here = _grid.CellsIn(cell.Column);
                pointer = $"Pointer: {CellName(cell, _grid)}.";
                if (here.Count > 1)
                    pointer += $" This column has {here.Count} floors: " + string.Join(", ", here.Select(c => CellName(c, _grid))) + ".";
                pointer += PointerClickText();
            }
            else pointer = "Pointer: no hex here (off the world, a wall or a hidden floor).";

            string intro;
            if (IsOverview)
                intro = $"{BrickScaleLadder.VisualName(_visualStep)}: one hex = one chunk column ({BrickScaleLadder.VisualCubeSize(_visualStep)} cubes across); " +
                        "the board is sampled with the world round it, one surface. Point: its cube and outline light up. " +
                        "Selected, a click commits the route to its centre.";
            else if (scale == BrickScale.Fine)
                intro = "Point at a hex: its outline turns orange. " +
                        "Lines: thin = same floor, dashed = 1-cube step, heavy = no walking across.\n" +
                        "Click the purple unit to select it. Selected, the route to the hex you point at is drawn: white as " +
                        "far as this turn's movement goes, red beyond, numbered 1, 2, 3 where each turn's movement runs out. " +
                        $"A click commits it: the unit walks this turn's part and waits; {BrickControls.EndTurnKey} ends the turn and walks the next." +
                        (BrickControls.ReservedKey.Length > 0 ? $" {BrickControls.ReservedKey} does nothing (kept free)." : "");
            else
                intro = (scale == BrickScale.Parent
                            ? "PARENT SCALE: a hex stands for a cube of 2 x 2 x 2 chunks (4 cubes on a side). Black: its " +
                              "hexagon, twice the fine size, laid on the floors."
                            : "GRANDPARENT SCALE: a hex stands for a cube of 2 x 2 x 2 parents (8 cubes on a side). Black: its " +
                              "hexagon, four times the fine size.") +
                        "\nTerrain: a mesh in each cube, made from the fine cubes: walkable steps become slopes, cliffs stay " +
                        "walls, the bridge keeps its deck, underside and open road." +
                        (scale == BrickScale.Grandparent ? " Linked floors of each parent's footprint share one coarser top." : "") +
                        "\nPoint at a hex: its cube lights up. Selected, a click commits the route to that hex's centre.";
            string markerAt = "";
            if (!IsOverview && scale != BrickScale.Fine && ActiveLevel.TryGetSurface(_walker.Position, out var markerSurface))
                markerAt = $" Owned by {markerSurface.Cell}, surface {markerSurface.Index}.";
            _help.text =
                intro + "\n\n" +
                pointer + "\n\n" +
                $"Unit: {CellName(_walker.Position)}{(IsOverview || IsShown(_walker.Position) ? "" : MarkerHiddenNote)}" +
                $"{(IsOverview && IsBeneath(_walker.Position) ? " (under the bridge deck: drawn darker)" : "")}.{markerAt} " +
                (UnitSelected ? "Selected." : "Not selected.") + "\n" +
                TimeText() + "\n" +
                BrickLive.Describe(_mode) + "\n" +
                ThisTurnText() + $" Spent {_walker.Spent} in {_walker.Steps} steps since the start.\n" +
                OrderText() + "\n" +
                ZoomLine() +
                (ViewLine().Length > 0 ? "\n" + ViewLine() : "") +
                (LastMove.Length > 0 ? "\n" + LastMove : "");
            FitPanel(_statusPanel, _status);
            FitPanel(_helpPanel, _help);
            FitPanel(_hudHintPanel, _hudHint); // round 16
            RefreshEncounterBanner();          // round 18 (nothing without the slice)
        }

        /// A cell's name with its terrain, on the board, the ring or beyond.
        public string CellName(WalkCell cell) => $"{cell} {BrickTerrainCosts.NameOf(_world.TerrainOf(cell))}";
    }
}
