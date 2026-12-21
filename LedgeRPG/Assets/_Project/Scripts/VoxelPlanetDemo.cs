using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Round 29 (owner: "let's go with your proposal and continue to the next testable demo"): the CUBE PLANET, playable. OPT-IN:
    /// BrickChunkBootstrap adds this component, and builds nothing of its own, only when the player is launched with FlagArg;
    /// without it nothing here exists and every other path is exactly as before (round 24's board, --planet, the encounters).
    ///   - TERRAIN: VoxelPlanet's real cubes, the same lattice at every zoom. Zoom level k draws level-k cubes (2^k m), each the
    ///     merge of its 8 children: near the focus at x1 and x2 a window of level-k cubes and, beyond it, the level-(k+2) cubes of
    ///     the rest of the planet; from x4 out the whole planet in level-k cubes. Every drawn face is a flat square of its cube
    ///     (VoxelMesh.AppendFace, the geometry the .NET tests check). Nothing is smoothed or sampled at any zoom.
    ///   - HEXES (selection and orders only, never terrain): one per chunk of the zoom's level on the faces its view sees; at x1 the
    ///     walk cells (on the board round 24's own); seam hexes blue-outlined. Pointing lights the hex and its chunk's 8 cubes.
    ///   - THE LOOP (round 24's controls): hovering previews the route with its turn numbers (white this turn, red later, a
    ///     numbered box at each turn's stop); a left click commits it and the unit walks this turn's part; Enter ends the turn and
    ///     walks on; L switches turn-based and live; Esc or a right-click drops the order; C lowers the cutaway on the board, V lifts
    ///     it. A turn lasts 6 x 10^n s at the tier of the zoom it was ended at (1 m/s: 6 x 10^n m); the view never changes it.
    ///   - ORBIT (x32 and out, the whole planet on screen): point and select only. Orders, Enter, Esc and live walking wait there,
    ///     with the reason on screen, so coming back in finds the unit, its route, the turn and the movement exactly as they were.
    ///   - THE VIEW: wheel (up in, down out, one level a notch, gliding), middle-drag / Q / E / Page Up / Page Down turn and tilt,
    ///     W / A / S / D pan along the ground, F centres on the unit, R returns to the start view, H hides the panels.
    [DefaultExecutionOrder(100)]
    public sealed class VoxelPlanetDemo : MonoBehaviour
    {
        public const string FlagArg = "--cube-planet";
        /// Round 30: with --cube-planet, this flag loads the SCALED body (VoxelPlanet.Scaled: provisional, camera levels 0..30; round
        /// 33: the Astronomical Model's lens, sized by the astronomy data) instead of round 29's 480 m pilot ball.
        public const string ScaledArg = "--scaled";
        /// Round 30, the scaled body's drawn ground: the finest ring (the drawn level's cubes) reaches this many of its cubes from
        /// the focus; each further ring is one level coarser and twice as far, out to the horizon or the whole body.
        public const int RingCubes = 48;
        /// The camera's framing only: from x32 the pilot ball is wholly on screen and the view turns about its centre.
        public const int OrbitLevel = 5;
        /// Round 30 (owner: "at least at times 32 ... maybe even at times 64 anything higher than that though i think we can
        /// ignore"): orders, Enter, Esc and live walking work at every zoom up to x64 (level 6); above it, point and select only.
        public const int MaxOrderLevel = 6;
        /// Round 31 (the owner: "you still can't navigate at level 7 or above ... we can move all the way up to like level 23 or
        /// level 24"): on the scaled body orders work at every camera level up to 24; 25..30 stay view-only headroom.
        public const int ScaledMaxOrderLevel = 24;
        /// Round 31, the pace (the owner: "the speed should remain consistent ... relative to the power of 10"): the walk picture
        /// plays a whole turn's metres (6 x 10^n m at tier n) in about this many real seconds at every tier. Game time stays 1 m/s.
        /// Round 34 B: the presentation's own constant, kept with the picture's tier in VoxelPace (k, n and wall-clock time apart).
        public const double TurnPlaySeconds = VoxelPace.TurnPlaySeconds;
        /// Round 31, the hex is the highlight: the chunk's cube wires and the white hit-face square are diagnostics, off by default.
        public static bool DebugPickWires;
        /// Round 32, the A/B switch. `--r31-terrain` draws round 31's terrain exactly (the b3 build): rings of 48 cubes round the focus,
        /// no view culling, no seam rule, no skirts, box faces only. Without it: ring 0 sized to the camera's distance and the rings
        /// culled to the view, the seam rule and skirts (VoxelPlanet.RingOptions), and cube-local meshes (CubeLocal) on the far rings
        /// and on the whole-body view.
        public const string R31TerrainArg = "--r31-terrain";
        public static bool LegacyR31Terrain;
        /// Round 37, the A/B switch for the Wheel-driven geography (PlanetGeography): `--r36-planet` draws round 36's body (the trial
        /// lens alone, the diagnostic colours by view, no clouds). `--r31-terrain` implies it. Without either: the geography, its natural
        /// materials and its clouds.
        public const string R36PlanetArg = "--r36-planet";
        public static bool Round36Planet;
        /// Round 37: screen controls drawn over the view (the Wheel overlay's button and panel) claim the pointer: over one, nothing
        /// under it is picked or lit, and a left click is theirs - never a pick, a pin or an order.
        public static Func<Vector2, bool> PointerOverControls;
        /// Round 37: the pointer was over a control this frame (for the self-test).
        public bool PointerOnControls { get; private set; }
        /// The self-test's switches for the two parts separately (both on in play).
        public static bool FrustumRings = true, CubeLocalMeshes = true;
        public bool UseFrustumRings => Planet != null && Planet.Procedural && !LegacyR31Terrain && FrustumRings;
        public bool UseCubeLocal => Planet != null && Planet.Procedural && !LegacyR31Terrain && CubeLocalMeshes;
        /// Ring 0 reaches at least RingScale times the camera's distance from the focus (never less than RingCubes cubes), so at the
        /// focus's depth it covers the view's sides; each ring out is twice as far. Rings bigger than RingCubes cubes are culled to the
        /// view (CullMarginDeg beyond the field of view) and rebuilt when the view turns by CullRebuildDeg.
        public const double CullMarginDeg = 20, CullRebuildDeg = 12;
        /// (A field, not a constant, only so the self-test can show its measurement fail with a deliberately small value.)
        public static double RingScale = 1.6;
        /// How far (cubes of the hex's level, plus 0.01 m) the lit hex and the grid's outlines are drawn above the ground under them.
        public const float LitLiftCubes = 0.06f, GridLiftCubes = 0.02f;
        /// Round 32 adjudication, EVIDENCE ONLY (never set by the player): draw cube-local outlines by b3's rule (three samples a
        /// piece joined by straight lines) so the self-test can show its outline audit fails on the defect it was written for.
        public static bool LegacyThreeSampleOutline;
        /// Outline parts not drawn because no triangle of their column lies under them (the bevelled rim): the grid's last build,
        /// and the lit hex's last draw.
        public int OutlinePartsOverAir { get; private set; }
        public int LitPartsOverAir { get; private set; }
        private int _partsOverAir;
        public double RingR0 { get; private set; }
        public bool RingsCulled { get; private set; }
        public int RingColumnsCulled { get; private set; }
        public int DeformedFaces { get; private set; }
        public int CornersShifted { get; private set; }
        private Dictionary<(int, int, int, int), CubeLocal.Corner> _corners = new Dictionary<(int, int, int, int), CubeLocal.Corner>();
        private readonly Dictionary<int, Func<int, int, int, bool>> _solidOf = new Dictionary<int, Func<int, int, int, bool>>();
        private readonly Dictionary<int, Func<int, int, int, bool>> _pinOf = new Dictionary<int, Func<int, int, int, bool>>();
        private readonly List<(int level, double rIn, double rOut)> _ringRadii = new List<(int, double, double)>();
        private HashSet<(int, int, int)> _fineDrawn = new HashSet<(int, int, int)>();
        private HashSet<(int, int, int, int)> _drawnCubes;
        // Round 32 adjudication (a reviewer: the mesh check must hold each EMITTED vertex to the cube that supplied it): the faces each
        // terrain renderer's mesh was built from, in emission order (face i owns vertices 4i to 4i + 3), and whether it was built
        // shaped (cube-local). Recorded as the meshes are filled; nothing reads them but the self-test.
        private readonly Dictionary<MeshRenderer, List<VoxelFace>> _faceOwners = new Dictionary<MeshRenderer, List<VoxelFace>>();
        private readonly Dictionary<MeshRenderer, bool> _rendererShaped = new Dictionary<MeshRenderer, bool>();
        // Round 32 adjudication (a reviewer's blocker: the lit hex ran 20 km above and 25 km into the shaped ground at k = 24): the
        // triangles one column's cube-local mesh emits, cached per rebuild (see ColumnTris), and the grid outline's first vertex per hex.
        private readonly Dictionary<(int, int, int, int, int), double[]> _columnTris = new Dictionary<(int, int, int, int, int), double[]>();
        private readonly List<int> _outlineHexStarts = new List<int>();
        private readonly List<double> _pieceCuts = new List<double>();
        private double _drawnHeading, _drawnTilt;
        private OVec _drawnEye;
        private string _drawnMode = "";
        /// From x64 out the camera holds where the whole planet fills the view; each further notch shows the next coarser cubes.
        public const int CameraMaxLevel = 6;
        public const double BaseDistance = 18.0;
        public const double StartTiltDeg = 55.0;
        // round 34 B: StepSeconds (0.22 s a step) removed - unused since round 31's pace, and it read as if a step had a fixed time
        public const float ZoomRate = 4f;
        public const int WindowCubes = 64;
        public const int OutlineColumns = 22;
        public const float DragClickGuardSeconds = 0.25f;
        public static readonly WalkCell BoardStart = BrickChunkBootstrap.MarkerStart;

        public static readonly Color[] FamilyColors =
        {
            BrickChunkBootstrap.TerrainTint(BrickTerrainKind.Ground), BrickChunkBootstrap.TerrainTint(BrickTerrainKind.Rock),
            BrickChunkBootstrap.TerrainTint(BrickTerrainKind.Timber), BrickChunkBootstrap.TerrainTint(BrickTerrainKind.Tunnel),
            BrickChunkBootstrap.TerrainTint(BrickTerrainKind.Rubble),
            new Color(0.50f, 0.70f, 0.38f), // top: green
            new Color(0.55f, 0.62f, 0.74f), // bottom: blue-grey
            new Color(0.82f, 0.68f, 0.42f), // X sides: ochre
            new Color(0.80f, 0.56f, 0.40f), // Z sides: terracotta
            new Color(0.58f, 0.74f, 0.94f), // seam: light blue
            // round 37, the natural families (VoxelPlanet.NaturalFamily0 + PlanetGeography.Biome, then cliff and deep sea)
            new Color(0.16f, 0.36f, 0.66f), // 10 ocean
            new Color(0.27f, 0.53f, 0.80f), // 11 lake
            new Color(0.84f, 0.78f, 0.57f), // 12 beach
            new Color(0.40f, 0.62f, 0.30f), // 13 grass
            new Color(0.21f, 0.45f, 0.23f), // 14 forest
            new Color(0.63f, 0.51f, 0.33f), // 15 dry (brown)
            new Color(0.52f, 0.51f, 0.50f), // 16 rock (grey)
            new Color(0.93f, 0.94f, 0.97f), // 17 snow
            new Color(0.47f, 0.39f, 0.31f), // 18 cliff: the earth below the land's surface
            new Color(0.10f, 0.24f, 0.48f), // 19 deep sea
        };
        private static readonly float[] Shades = { 1.00f, 0.90f, 0.81f };
        public static readonly Color OutlineColor = new Color(0.10f, 0.11f, 0.14f);
        public static readonly Color SeamOutlineColor = new Color(0.15f, 0.45f, 0.95f);
        public static readonly Color HoverColor = BrickChunkBootstrap.HoverHexColor;
        public static readonly Color ChunkColor = new Color(1.00f, 0.92f, 0.20f);
        /// Round 30: the exact cube face under the pointer (what the ray hit): a white square on that face.
        public static readonly Color HitFaceColor = new Color(0.97f, 0.97f, 0.97f);
        public static readonly Color RouteNowColor = BrickChunkBootstrap.PathColor;
        public static readonly Color RouteLaterColor = new Color(0.85f, 0.12f, 0.12f);
        public static readonly Color OrderColor = new Color(0.00f, 0.62f, 0.66f);
        public static readonly Color UnitColor = BrickChunkBootstrap.MarkerColor;
        public static readonly Color NoseColor = new Color(0.98f, 0.80f, 0.15f);

        private Camera _cam;
        private Light _light;
        private Transform _root;
        private Canvas _canvas;
        private RectTransform _canvasRect;
        private Text _status, _help, _hint;
        private RectTransform _statusPanel, _helpPanel, _hintPanel;
        private bool _hudShown = true;
        private Transform _unit;
        private MeshRenderer _outlines, _seamOutlines, _hoverLine, _chunkBoxes, _routeNow, _routeLater, _orderLine, _hitFace;
        private readonly Dictionary<int, MeshRenderer> _terrainFine = new Dictionary<int, MeshRenderer>();
        private readonly Dictionary<int, MeshRenderer> _terrainCoarse = new Dictionary<int, MeshRenderer>();
        private readonly List<TurnLabel> _labels = new List<TurnLabel>();

        private sealed class TurnLabel
        {
            public GameObject Go; public Text Text; public Image Back; public OVec World; public bool Wanted;
        }

        // view state (never the walker's)
        private OVec _focus;
        private double _heading, _tilt = StartTiltDeg, _zoomExp;
        private int _zoom;
        private int _forecastTier;
        private Vector2? _dragFrom;
        private bool _dragMoved;
        private float _dragGuardUntil = -1f;
        private float _wheelAcc;
        // drawing state
        private int _drawnLevel = -1, _drawnCut = int.MinValue;
        private bool _drawnGlobal, _forceTerrain;
        private OVec _windowCentre;
        private OVec _unitForward = new OVec(0, 0, 1);
        private string _outlineKey = "";
        private int _cut = BrickWalkPicking.NoCut; // world y from which the board's cubes are hidden
        // the walk animation (the walker has already moved: this is the picture catching up)
        private readonly List<VoxelCellId> _walkCells = new List<VoxelCellId>();
        private int _walkIndex;
        private float _walkStepStart = -1f;
        private bool _liveStalled;
        /// Round 34 B: a turn has already ended in this frame (the player's Enter or live mode's own): live mode ends no second one
        /// (VoxelTurns.AutoAdvance). Cleared at the start of every frame.
        private bool _turnEndedThisFrame;
        private VoxelPlan _hoverPlan;
        private long _hoverPlanStamp = -1;
        private VoxelCellId? _hoverPlanTarget;
        private string _shownStatus = "";

        // ---- what the self-test and the HUD read
        public VoxelPlanet Planet { get; private set; }
        public VoxelWalker Walker { get; private set; }
        public List<VoxelLedger.Row> Ledger { get; private set; }
        public List<string> LedgerMismatches { get; private set; }
        public string LedgerSource { get; private set; } = "";
        /// Round 33: the astronomy data the scaled body and its sky were built from (Resources/LedgeRPG/round33-*.csv) and its cross-check.
        public VoxelAstronomy.Data AstronomyData { get; private set; }
        public List<string> AstronomyMismatches { get; private set; } = new List<string>();
        public string AstronomySource { get; private set; } = "";
        public Camera ViewCamera => _cam;
        public Canvas HudCanvas => _canvas;
        public bool Ready { get; private set; }
        public double PlanetBuildMs { get; private set; }
        public double LastTerrainMs { get; private set; }
        public int ZoomLevel => _zoom;
        public double ZoomExp => _zoomExp;
        // ---- round 38 B: the wheel moves a continuous zoom (VoxelDollyBand); the drawn level follows it with hysteresis
        private double _zoomTarget;
        private int _drawnK;
        /// The continuous zoom the camera glides to (log2 of its ladder distance; the integer camera level k is the scale).
        public double ZoomTarget => _zoomTarget;
        public int WheelDetents { get; private set; }
        /// Detents per level on the wheel now: 4 in play; 1 (round 37's) in the older self-tests' runs (SyncTerrain).
        public int DetentsPerLevel => Planet != null && Planet.Procedural && !SyncTerrain ? VoxelDollyBand.DetentsPerLevel : 1;
        // ---- round 38 C: the free camera (T): its pivot is not put back on the ground; it is only kept above it
        public bool FreeCamera { get; private set; }
        public const double FreeMinTiltDeg = 2.0, FreeMarginCubes = 0.5;
        /// Round 38 review: the free pivot's ceiling - at most this many ladder distances above the ground, so zooming in brings a pivot
        /// raised far up back toward the ground (the drawn level and its rings are sized for ground near the camera: at the start tilt
        /// the view's centre stays on the finest ring under it); and Z/X's rate, in ladder distances a second (b4's 0.9, the pan's
        /// rate, crossed that height too fast to place the pivot).
        public const double FreeMaxHeightDistances = 2.0, FreeVerticalRate = 0.35;
        public int FreeCameraRaises { get; private set; }
        public int FreeCameraLowers { get; private set; }
        /// The highest the free pivot may be above the ground under it now (metres).
        public double FreeCeiling => FreeMaxHeightDistances * Distance;
        // round 38 review: the pose's centre blend glides over FreeBlendSeconds when T changes it (no jump of the view)
        private double _blendFrom = double.NaN;
        private float _blendStart;
        public const float FreeBlendSeconds = 0.35f;
        /// The camera's framing: the pilot from x32; the scaled body from the level before the whole-world view (k = 23).
        public bool IsOrbit => Planet != null && Planet.Procedural ? _zoom >= VoxelZoom.WholeWorldLevel - 1 : _zoom >= OrbitLevel;
        /// The highest camera level at which orders work: x64 on the pilot (round 30), k = 24 on the scaled body (round 31).
        public int OrderCap => Planet != null && Planet.Procedural ? ScaledMaxOrderLevel : MaxOrderLevel;
        /// Round 31, round 30's BLK-1: the scaled body draws (and picks) for where the camera IS on its glide. While that drawn
        /// level is not yet the one of the zoom asked for, nothing may be ordered, ended or highlighted ("settling").
        public bool Settling => Planet != null && Planet.Procedural && (DrawnLevel != VoxelZoom.DrawnLevel(Planet, _zoom) || (!SyncTerrain && _drawnLevel != DrawnLevel)); // round 38: and the level's ground committed
        public bool OrdersAllowed => _zoom <= OrderCap && !Settling;
        public int RefusedSettling { get; private set; }
        public string SettlingMessage => $"The view is still settling (drawing level {DrawnLevel} cubes, level {VoxelZoom.DrawnLevel(Planet, _zoom)} at this zoom): nothing is selected, ordered or ended until it stops.";
        /// Round 31: the level the next order would route over at this zoom (0: 1 m walk cells; L: coarse cells of level L).
        public int RouteLevelNow => VoxelRoute.RouteLevel(Planet, _zoom);
        /// Lane 3, opt-in (VoxelScaleBar): true while its TIME scale follows the view, so the travel texts do not say "whatever the zoom".
        public bool TravelTimeFollowsView { get; set; }
        /// Lane 3, opt-in (VoxelScaleBar): a walk's picture is paced from its own turn's length (VoxelPace.MetresPerWallSecondOfTurn: the
        /// camera is not an input) instead of the picture's tier. False (always, without that switch): the tier's pace, as before.
        public bool PlaybackFromTurnLength { get; set; }
        /// The level the current hover target routes over (0: 1 m cells), or -1 with no target.
        public int HoverRouteLevel => HoverTarget.HasValue ? HoverTarget.Value.Level : -1;
        public bool Gliding => Math.Abs(_zoomExp - _zoomTarget) > 1e-6;
        public int ForecastTier => _forecastTier;
        public int Cut => _cut;
        public MoveMode Mode { get; private set; } = MoveMode.TurnBased;
        public OVec Focus => _focus;
        /// Round 34: whether the info panels are shown (H toggles them).
        public bool HudShown => _hudShown;
        /// Round 34 B: live mode is waiting (its last turn walked nothing with the order still there).
        public bool LiveStalled => _liveStalled;
        /// Round 34 B: the always-visible hint panel's text (the two readouts and the H hint).
        public string HintText => _hint != null ? _hint.text : "";
        public double HeadingDeg => _heading;
        public double TiltDeg => _tilt;
        public VoxelCellId StartCell { get; private set; }
        public VoxelCellId? HoverHex { get; private set; }
        public (int x, int y, int z, int level)? HoverCube { get; private set; }
        /// Round 33 adjudication: the pointer's ray meets the Ring (the torus stand-in) before any ground: nothing is picked behind it.
        public bool HoverOnRing { get; private set; }
        public string HoverFace { get; private set; } = "";
        /// Round 36 review: the face the pointer's ray entered on the drawn finest ring, as VoxelFace.Dir (0 +X, 1 -X, 2 +Y, 3 -Y,
        /// 4 +Z, 5 -Z); -1 with no such face (nothing under the pointer, the Ring, or only a coarser ring's far ground). The Wheel
        /// overlay reads its value at this face's centre, as it paints it.
        public int HoverDir { get; private set; } = -1;
        public List<(int x, int y, int z)> HoverChunk { get; } = new List<(int, int, int)>();
        public VoxelCellId? HoverTarget { get; private set; }
        public VoxelPlan HoverPlan => _hoverPlan;
        public List<VoxelTurnStop> HoverStops { get; private set; } = new List<VoxelTurnStop>();
        public List<VoxelTurnStop> OrderStops { get; private set; } = new List<VoxelTurnStop>();
        public VoxelCellId? PinnedHex { get; private set; }
        /// Round 30: the pin is drawn only at its own level (a view change never alters it; it is hidden elsewhere).
        public bool PinnedHexDrawn { get; private set; }
        /// Round 30: the whole pick of the pointer this frame (the struck cube and face, the chunk, the decorative hex guide).
        public VoxelPickResult HoverPick { get; private set; } = VoxelPickResult.Miss;
        public bool HitFaceDrawn { get; private set; }
        public int HoverMeshVertices { get; private set; }
        public int ChunkMeshVertices { get; private set; }
        public bool Animating => _walkStepStart >= 0f;
        public VoxelCellId MarkerCell { get; private set; }
        public OVec UnitPoint { get; private set; }
        public OVec UnitUp { get; private set; }
        public string LastMessage { get; private set; } = "";
        public int LiveTurns { get; private set; }
        /// Clicks, Enter, Esc and live turns refused above x64 (orders not built there).
        public int RefusedNoOrders { get; private set; }
        public int DrawnFineFaces { get; private set; }
        public int DrawnCoarseFaces { get; private set; }
        public int DrawnCoarseLevel { get; private set; } = -1;
        public int OutlinedHexes { get; private set; }
        public int OrderLineVertices { get; private set; }
        public int OutlinedSeamHexes { get; private set; }
        public string StatusText => _status != null ? _status.text : "";
        public IEnumerable<MeshRenderer> TerrainRenderers
        {
            get { foreach (var r in _terrainFine.Values) yield return r; foreach (var r in _terrainCoarse.Values) yield return r; }
        }
        /// Every wanted turn label: its text, screen point, whether it is active (in front of the camera), and (round 30) whether
        /// its whole box is ON the screen (the label's pivot is its bottom centre; the box is 24 x 22 px).
        public List<(string text, Vector2 screen, bool shown, bool onScreen)> LabelsShown()
        {
            var list = new List<(string, Vector2, bool, bool)>();
            var rect = _cam.pixelRect;
            foreach (var l in _labels)
            {
                if (!l.Wanted) continue;
                var s = _cam.WorldToScreenPoint(V(l.World));
                bool onScreen = s.z > 0 && s.x >= rect.xMin + 12 && s.x <= rect.xMax - 12 && s.y >= rect.yMin && s.y <= rect.yMax - 22;
                list.Add((l.Text.text, new Vector2(s.x, s.y), l.Go.activeSelf, onScreen));
            }
            return list;
        }

        private void Start()
        {
            _cam = Camera.main;
            if (_cam == null) { Debug.LogError("[VoxelPlanetDemo] no main camera"); return; }
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Exclude))
                if (l.type == LightType.Directional) { _light = l; break; }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool scaled = Array.IndexOf(Environment.GetCommandLineArgs(), ScaledArg) >= 0;
            if (scaled)
            {
                AstronomyData = LoadAstronomy();
                if (AstronomyData == null) { Debug.LogError("[VoxelPlanetDemo] no astronomy data: " + AstronomySource); return; }
            }
            LegacyR31Terrain = Array.IndexOf(Environment.GetCommandLineArgs(), R31TerrainArg) >= 0;
            Round36Planet = LegacyR31Terrain || Array.IndexOf(Environment.GetCommandLineArgs(), R36PlanetArg) >= 0;
            Planet = scaled ? VoxelPlanet.Scaled(AstronomyData, !Round36Planet) : new VoxelPlanet();
            // round 37: the shaped meshes follow the true surface (the lens and its geography); round 36's body keeps round 32's gains
            var body = Planet;
            CubeLocal.TrueDepth = body.Geo != null ? (k, x, y, z) => body.Depth(x, y, z, out double _, out double _, out double _) + body.GeoLift(k, x, y, z) : (Func<int, double, double, double, double>)null;
            // the sharp rim as round 36 drew it: within a cube of the rim's radius, round 32's fixed gains rather than the guided rule
            double rimR = body.Lens != null ? body.Lens.RimRadius : double.MaxValue;
            CubeLocal.LegacyBand = body.Geo != null ? (k, x, y, z) => Math.Sqrt(x * x + z * z) > rimR - VoxelPlanet.CubeEdge(k) : (Func<int, double, double, double, bool>)null;
            s_origin = new OVec(0, 0, 0);
            PlanetBuildMs = watch.Elapsed.TotalMilliseconds;
            // round 38: the terrain is built on a worker thread against its own planet (see VoxelTerrainWorker), unless the run asks for
            // the main-thread build (--sync-terrain, and the earlier self-tests, which read the ground in the frame they asked for it)
            {
                var cl = Environment.GetCommandLineArgs();
                bool anySelfTest = false; foreach (var a in SyncSelfTestArgs) if (Array.IndexOf(cl, a) >= 0) anySelfTest = true;
                SyncTerrain = Array.IndexOf(cl, SyncTerrainArg) >= 0 || (anySelfTest && Array.IndexOf(cl, AsyncTerrainArg) < 0);
                if (scaled && !SyncTerrain)
                {
                    var astro = AstronomyData; bool geo = !Round36Planet;
                    _planner = new VoxelPlanWorker(() => VoxelPlanet.Scaled(astro, geo));
                    _worker = new VoxelTerrainWorker(() => VoxelPlanet.Scaled(astro, geo),
                        wp => wp.Geo != null ? (k, x, y, z) => wp.Depth(x, y, z, out double _, out double _, out double _) + wp.GeoLift(k, x, y, z) : (Func<int, double, double, double, double>)null,
                        wp =>
                        {
                            double rr = wp.Lens != null ? wp.Lens.RimRadius : double.MaxValue;
                            return wp.Geo != null ? (k, x, y, z) => Math.Sqrt(x * x + z * z) > rr - VoxelPlanet.CubeEdge(k) : (Func<int, double, double, double, bool>)null;
                        });
                }
            }
            LoadLedger();
            StartCell = Planet.FromBoardCell(BoardStart);
            Walker = new VoxelWalker(Planet, StartCell, 0);
            MarkerCell = StartCell;
            _root = new GameObject("CubePlanet").transform;
            _root.SetParent(transform, false);
            _outlines = MakeRenderer("Hex outlines", OutlineColor);
            _seamOutlines = MakeRenderer("Seam hex outlines", SeamOutlineColor);
            _hoverLine = MakeRenderer("Lit hex: the movement indicator", HoverColor);
            _chunkBoxes = MakeRenderer("Selected chunk: its cubes", ChunkColor);
            _hitFace = MakeRenderer("Picked cube face", HitFaceColor);
            _routeNow = MakeRenderer("Route this turn", RouteNowColor);
            _routeLater = MakeRenderer("Route later turns", RouteLaterColor);
            _orderLine = MakeRenderer("Committed route", OrderColor);
            BuildUnit();
            BuildSky();
            _cam.fieldOfView = (float)VoxelZoom.FovDeg; // round 33: the one field of view the drawn level and the framing read too
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
            // Round 31 adjudication: no script here has OnMouse* handlers; Unity's legacy mouse-event pass still un-projects the
            // pointer through this camera, which at camera level 25 (22,000 km out) logged "Screen position out of view frustum".
            if (Planet.Procedural) _cam.eventMask = 0;
            ResetView();
            MaybeShiftOrigin();
            PlaceUnitAt(StartCell, new OVec(0, 0, 1));
            BuildHud();
            ApplyView();
            PlaceSky();
            RedrawTerrain(true);
            Ready = true;
            Redraw();
            RefreshHud();
            Debug.Log($"[VoxelPlanetDemo] built: {(Planet.Procedural ? "procedural body (nothing stored)" : Planet.SolidCount(0) + " level-0 cubes")}, digest {Planet.Digest()}, planet {PlanetBuildMs:0} ms, ledger {Ledger?.Count ?? 0} rows ({LedgerSource}), mismatches {LedgerMismatches?.Count ?? -1}");
        }

        // round 38 review: the worker threads end with the demo (b4 left them waiting until the process itself was torn down)
        private void OnDestroy() { _worker?.Stop(); _planner?.Stop(); }
        private void OnApplicationQuit() { _worker?.Stop(); _planner?.Stop(); }

        /// Round 33 r2: the three astronomy files from Resources (as the scale ledger) - Track B's rows, the constants file (the card's
        /// numbers, read by name) and the profile - parsed and cross-checked; null when one is missing, or when the data disagrees with
        /// the source it records (logged as an error with every mismatch, and the scaled body is not built; the self-test asserts none).
        private VoxelAstronomy.Data LoadAstronomy()
        {
            var a = Resources.Load<TextAsset>(VoxelAstronomy.ResourcePath);
            var c = Resources.Load<TextAsset>(VoxelAstronomy.ConstantsResourcePath);
            var p = Resources.Load<TextAsset>(VoxelAstronomy.ProfileResourcePath);
            if (a == null || c == null || p == null)
            {
                AstronomySource = "MISSING Resources/" + (a == null ? VoxelAstronomy.ResourcePath : c == null ? VoxelAstronomy.ConstantsResourcePath : VoxelAstronomy.ProfileResourcePath);
                AstronomyMismatches = new List<string> { "missing" };
                return null;
            }
            var d = VoxelAstronomy.Parse(a.text, c.text, p.text);
            AstronomyMismatches = VoxelAstronomy.CrossCheck(d);
            AstronomySource = $"Resources/{VoxelAstronomy.ResourcePath}.csv, Resources/{VoxelAstronomy.ConstantsResourcePath}.json and Resources/{VoxelAstronomy.ProfileResourcePath}.csv";
            if (AstronomyMismatches.Count > 0)
            {
                // round 33 adjudication: fail, not just log - the scaled body is not built on data that disagrees with its source
                Debug.LogError("[VoxelPlanetDemo] the astronomy data disagrees with its source; the scaled body is not built: " + string.Join("; ", AstronomyMismatches));
                AstronomySource += " (REFUSED: " + AstronomyMismatches.Count + " mismatch(es))";
                return null;
            }
            return d;
        }

        private void LoadLedger()
        {
            var asset = Resources.Load<TextAsset>(VoxelLedger.ResourcePath);
            if (asset == null) { LedgerSource = "MISSING Resources/" + VoxelLedger.ResourcePath; Ledger = new List<VoxelLedger.Row>(); LedgerMismatches = new List<string> { "missing" }; return; }
            Ledger = VoxelLedger.Parse(asset.text);
            LedgerMismatches = VoxelLedger.CrossCheck(Ledger);
            LedgerSource = "Resources/" + VoxelLedger.ResourcePath + ".csv";
        }

        public VoxelLedger.Row LedgerRow(int k) => Ledger != null && k >= 0 && k < Ledger.Count ? Ledger[k] : null;

        // ------------------------------------------------------------------ input (production: the real devices)

        private void Update()
        {
            if (!Ready) return;
            VoxelFrameProbe.Begin(); // round 38: phase timings (timestamps only; nothing here changes what a frame does)
            _turnEndedThisFrame = false;
            _frameAcc += Time.unscaledDeltaTime; _frameCount++;
            if (_frameAcc >= 0.5f) { FrameMs = 1000.0 * _frameAcc / _frameCount; _frameAcc = 0f; _frameCount = 0; }
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            HandleWheel(mouse);
            bool esc = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
            bool right = mouse != null && mouse.rightButton.wasPressedThisFrame;
            if (keyboard != null)
            {
                if (BrickChunkBootstrap.EndTurnPressed(keyboard)) EndTurn(false);
                if (keyboard.lKey.wasPressedThisFrame) ToggleMode();
                if (keyboard.cKey.wasPressedThisFrame) SetCut(NextCutDown(_cut));
                if (keyboard.vKey.wasPressedThisFrame) SetCut(BrickWalkPicking.NoCut);
                if (keyboard.hKey.wasPressedThisFrame) ToggleHud();
            }
            // round 37 review: a right click on a screen control (the overlay's button, panel or continent strip) is not an order's cancel
            if (right && mouse != null && PointerOverControls != null && PointerOverControls(mouse.position.ReadValue())) right = false;
            if (esc || right) CancelOrder(esc && right ? "Esc and right-click" : esc ? "Esc" : "right-click");
            VoxelFrameProbe.Mark(VoxelFrameProbe.ViewKeys);
            HandleViewKeys(keyboard, mouse);
            VoxelFrameProbe.Mark(VoxelFrameProbe.Camera);
            Glide();
            MaybeShiftOrigin();
            ApplyView();
            PlaceSky();
            VoxelFrameProbe.Mark(VoxelFrameProbe.TerrainDecide);
            RedrawTerrain(false);
            VoxelFrameProbe.Mark(VoxelFrameProbe.PointerRay);
            Vector2? pointer = mouse != null ? mouse.position.ReadValue() : (Vector2?)null;
            if (pointer.HasValue && !_cam.pixelRect.Contains(pointer.Value)) pointer = null;
            // round 37: a pointer over a screen control picks nothing, and its click is the control's
            PointerOnControls = pointer.HasValue && PointerOverControls != null && PointerOverControls(pointer.Value);
            if (PointerOnControls) pointer = null;
            Hover(pointer);
            VoxelFrameProbe.Mark(VoxelFrameProbe.ClickPhase);
            if (!PointerOnControls && mouse != null && mouse.leftButton.wasPressedThisFrame && !DragBlocksClick(mouse)) Click();
            VoxelFrameProbe.Mark(VoxelFrameProbe.Walk);
            TickWalk();
            if (VoxelTurns.AutoAdvance(Mode, Walker.HasOrder, Animating, _liveStalled, _turnEndedThisFrame) && OrdersAllowed) EndTurn(true); // round 34 B: one a frame
            AimLight();
            VoxelFrameProbe.Mark(VoxelFrameProbe.Overlays);
            Redraw();
            VoxelFrameProbe.Mark(VoxelFrameProbe.LabelsHud);
            PositionLabels();
            RefreshHud();
            VoxelFrameProbe.Note(_zoom, DrawnLevel, DrawnFineFaces + DrawnCoarseFaces);
            VoxelFrameProbe.End();
        }

        private void HandleWheel(Mouse mouse)
        {
            if (mouse == null) return;
            float y = mouse.scroll.ReadValue().y;
            if (Mathf.Approximately(y, 0f)) { _wheelAcc = 0f; return; }
            _wheelAcc += y;
            if (_wheelAcc >= 0.1f) { _wheelAcc = 0f; WheelDetent(-1); }
            else if (_wheelAcc <= -0.1f) { _wheelAcc = 0f; WheelDetent(+1); }
        }

        /// Round 38 B: one wheel detent (+1 out, -1 in). In play a quarter of a level of camera distance; the camera level (the scale:
        /// the drawn level, the turn tier, the orders) changes only when the zoom leaves its level's band. Round 37's one level a detent
        /// on the pilot body and in the older self-tests' runs.
        public void WheelDetent(int outward)
        {
            WheelDetents++;
            if (DetentsPerLevel == 1) { SetZoom(_zoom + Math.Sign(outward)); return; }
            _zoomTarget = VoxelDollyBand.Detent(_zoomTarget, outward, VoxelDollyBand.DetentsPerLevel, Planet.Top);
            int k = VoxelDollyBand.LevelOf(_zoomTarget, _zoom, VoxelDollyBand.Hysteresis, Planet.Top);
            if (k == _zoom) return;
            if (k <= OrderCap) _forecastTier = VoxelLedger.TierAt(k);
            _zoom = k;
            _hoverPlanStamp = -1;
        }

        /// A view: the zoom level drawn and picked changes at once, the camera glides to it. The walker is never touched.
        public void SetZoom(int k)
        {
            k = Mathf.Clamp(k, 0, Planet.Top);
            _zoomTarget = k; // round 38 B: a level's own centre
            if (k == _zoom) return;
            if (k <= OrderCap) _forecastTier = VoxelLedger.TierAt(k);
            _zoom = k;
            _hoverPlanStamp = -1;
        }

        private void Glide()
        {
            double d = _zoomTarget - _zoomExp;
            if (Math.Abs(d) < 1e-6) { _zoomExp = _zoomTarget; _drawnK = _zoom; return; }
            double stepMax = ZoomRate * Time.unscaledDeltaTime;
            _zoomExp = Math.Abs(d) <= stepMax ? _zoomTarget : _zoomExp + Math.Sign(d) * stepMax;
            _drawnK = VoxelDollyBand.LevelOf(_zoomExp, _drawnK, VoxelDollyBand.Hysteresis, Planet.Top);
            if (Math.Abs(_zoomTarget - _zoomExp) < 1e-6) _drawnK = _zoom;
        }

        private void HandleViewKeys(Keyboard keyboard, Mouse mouse)
        {
            double dYaw = 0, dTilt = 0, panR = 0, panF = 0, panU = 0;
            if (keyboard != null)
            {
                if (keyboard.qKey.wasPressedThisFrame) dYaw -= BrickOrbit.KeyTurnDeg;
                if (keyboard.eKey.wasPressedThisFrame) dYaw += BrickOrbit.KeyTurnDeg;
                if (keyboard.pageUpKey.wasPressedThisFrame) dTilt += BrickOrbit.KeyTiltDeg;
                if (keyboard.pageDownKey.wasPressedThisFrame) dTilt -= BrickOrbit.KeyTiltDeg;
                if (keyboard.rKey.wasPressedThisFrame) ResetView();
                if (keyboard.fKey.wasPressedThisFrame) _focus = KeepOnGround(UnitPoint, DrawnLevel);
                if (keyboard.tKey.wasPressedThisFrame && Planet.Procedural) ToggleFreeCamera();
                if (keyboard.dKey.isPressed) panR += 1;
                if (keyboard.aKey.isPressed) panR -= 1;
                if (keyboard.wKey.isPressed) panF += 1;
                if (keyboard.sKey.isPressed) panF -= 1;
                if (FreeCamera && keyboard.xKey.isPressed) panU += 1;
                if (FreeCamera && keyboard.zKey.isPressed) panU -= 1;
            }
            if (mouse != null)
            {
                var at = mouse.position.ReadValue();
                if (!mouse.middleButton.isPressed)
                {
                    if (_dragFrom.HasValue && _dragMoved) _dragGuardUntil = Time.unscaledTime + DragClickGuardSeconds;
                    _dragFrom = null;
                    _dragMoved = false;
                }
                else
                {
                    if (_dragFrom.HasValue)
                    {
                        var moved = at - _dragFrom.Value;
                        if (moved.sqrMagnitude > 0f) { dYaw += moved.x * BrickOrbit.DragDegPerPixel; dTilt -= moved.y * BrickOrbit.DragDegPerPixel; _dragMoved = true; }
                    }
                    _dragFrom = at;
                }
            }
            _heading = (_heading + dYaw) % 360.0;
            _tilt = Math.Max(FreeCamera ? FreeMinTiltDeg : 15.0, Math.Min(89.0, _tilt + dTilt));
            if (panR != 0 || panF != 0 || panU != 0)
            {
                Frame(out var up, out var north, out var fwd, out var right);
                double speed = 0.9 * Distance * Time.unscaledDeltaTime;
                double r = _focus.Length;
                var moved = _focus + (right * panR + fwd * panF) * speed + up * (panU * FreeVerticalRate * Distance * Time.unscaledDeltaTime);
                if (!Planet.Procedural) _focus = moved.Normalized() * r;
                else if (FreeCamera) _focus = moved; // round 38 C: where it is put (kept above the ground just below)
                else
                {
                    // the scaled body: keep the focus on the surface (back down along the local up by its height above it); round 37
                    // review: on the geography's body, over raised land, on the drawn (lifted) ground straight below
                    Planet.LocalUp(moved.X, moved.Y, moved.Z, out double ux, out double uy, out double uz, out double h);
                    _focus = OnLiftedGround(DrawnLevel, moved, out var ground) ? ground : moved - new OVec(ux, uy, uz) * h;
                }
            }
            if (FreeCamera && Planet.Procedural)
            {
                // round 38 C: never under the drawn ground (a finer level's ground can rise past it): raised to it; round 38 review: and
                // never more than FreeCeiling above it (lowered to it as the wheel zooms in)
                _focus = FreeCameraRules.KeepWithin(Planet, DrawnLevel, _focus, FreeMarginCubes * VoxelPlanet.CubeEdge(DrawnLevel), FreeCeiling, out bool raised, out bool lowered);
                if (raised) FreeCameraRaises++;
                if (lowered) FreeCameraLowers++;
            }
        }

        /// Round 38 C: T. On: the pivot stays where it is (W/A/S/D move it level, Z/X down and up; the wheel, Q/E and PgUp/PgDn work as
        /// before; it may tilt down to FreeMinTiltDeg). Off: the pivot goes back onto the drawn ground below. R and F still lead home.
        public void ToggleFreeCamera()
        {
            _blendFrom = PoseBlend; _blendStart = Time.unscaledTime; // round 38 review: the target glides to (or from) the pivot
            FreeCamera = !FreeCamera;
            if (FreeCamera) return;
            _tilt = Math.Max(15.0, _tilt);
            var below = FreeCameraRules.GroundBelow(Planet, DrawnLevel, _focus);
            _focus = OnLiftedGround(DrawnLevel, below, out var g) ? g : below;
        }

        /// Round 38: a point more than a cube UNDER the ground drawn at level L is put on that ground (else left as it is). A unit's point
        /// is its walk cell's floor at the level it walked on - after a long walk at k 24, a level-20 floor tens of km under the fine
        /// ground: focused there at x1 (F), the clearance rule stood the camera 71 km out of a 1 km ladder and the rings round the buried
        /// focus took 11 s to build (measured in the round 34 self-test's run). The focus a pan or a jump places is on the ground already.
        private OVec KeepOnGround(OVec p, int L)
        {
            if (Planet == null || !Planet.Procedural) return p;
            return FreeCameraRules.HeightAboveGround(Planet, L, p) < -VoxelPlanet.CubeEdge(L) ? FreeCameraRules.GroundBelow(Planet, L, p) : p;
        }

        /// The point the rings and the hex grid are centred on: the focus, or with the free camera the ground under its pivot.
        public OVec GroundAnchor => FreeCamera && Planet != null && Planet.Procedural ? FreeCameraRules.GroundBelow(Planet, DrawnLevel, _focus) : _focus;

        private bool DragBlocksClick(Mouse mouse) =>
            mouse != null && (mouse.middleButton.isPressed || mouse.middleButton.wasReleasedThisFrame || _dragFrom.HasValue || Time.unscaledTime < _dragGuardUntil);

        public void ResetView()
        {
            VoxelPlanet.FloorPoint(StartCell, out double x, out double y, out double z);
            _focus = new OVec(x, y, z);
            _heading = 0; _tilt = StartTiltDeg;
            FreeCamera = false;
            _blendFrom = double.NaN;
            if (_zoom != 0) SetZoom(0);
            _zoomExp = 0; _zoomTarget = 0; _drawnK = 0;
            _forecastTier = 0;
        }

        // ------------------------------------------------------------------ the game actions

        private void Click()
        {
            if (Settling) { RefusedSettling++; LastMessage = SettlingMessage; return; }
            if (!HoverHex.HasValue)
            {
                LastMessage = HoverOnRing ? "The Ring is under the pointer (a stand-in, in front of the ground): nothing selected, nothing changed." : HoverCube.HasValue
                    ? (Planet.Procedural && HoverIsFar ? "Far cubes there (a coarser ring): nothing selected, nothing changed. Pan or zoom in to point there." : "Nothing selectable there (no chunk on that face): nothing changed.")
                    : "Nothing under the pointer: nothing changed.";
                return;
            }
            if (!OrdersAllowed)
            {
                PinnedHex = HoverHex;
                RefusedNoOrders++;
                LastMessage = $"Selected {HoverHex.Value} at {VoxelLedger.ZoomName(_zoom)} (above {CapName}: point and select only). Zoom in to {CapName} or closer to give the order.";
                return;
            }
            PinnedHex = null;
            if (!HoverTarget.HasValue) { LastMessage = $"{HoverHex.Value}: no walk cell there to go to."; return; }
            if (HoverTarget.Value == Walker.Position) { LastMessage = "Already there."; return; }
            // preview = commit: the plan the preview showed is the plan committed (planned now if the pointer had not rested yet:
            // the same search, so the same plan the preview would have shown)
            RefreshHoverPlan(force: true);
            var step = _hoverPlan != null && _hoverPlanTarget == HoverTarget ? Walker.Issue(_hoverPlan) : Walker.Issue(HoverTarget.Value);
            if (!step.Accepted) { LastMessage = $"Refused: {step.Note}."; return; }
            _liveStalled = false;
            LastMessage = $"Order to {HoverTarget.Value}: walked {step.StepsWalked} step{(step.StepsWalked == 1 ? "" : "s")} for {VoxelLedger.Metres(step.SpentDm)} this turn; {step.Note}.";
            StartWalk(step.Walked, step.Costs, VoxelPace.PictureTier(Walker.TurnTier, _zoom)); // round 34 B: the picture at the scale on screen
            _hoverPlanStamp = -1;
        }

        /// "x64" on the pilot, "k = 24" on the scaled body: the highest zoom at which orders work.
        public string CapName => Planet.Procedural ? $"camera level {ScaledMaxOrderLevel}" : VoxelLedger.ZoomName(MaxOrderLevel);

        /// The end of a turn: the next turn's tier is the zoom it is ended at (round 28 section 1, accepted).
        public void EndTurn(bool live)
        {
            if (Settling) { RefusedSettling++; LastMessage = SettlingMessage; return; }
            if (!OrdersAllowed)
            {
                RefusedNoOrders++;
                LastMessage = $"Above {CapName}: the turn waits. Ending turns and walking on happen at {CapName} or closer.";
                return;
            }
            if (Animating) FinishWalkPicture();
            int tier = VoxelLedger.TierAt(_zoom);
            var step = Walker.AdvanceTurn(tier);
            _turnEndedThisFrame = true; // round 34 B: no second end of turn in this frame
            if (live) LiveTurns++;
            // round 34 B: in live mode a turn that walked nothing leaves live mode waiting whoever ended it - the player's Enter too
            // (rounds 19 to 33 set it only for live mode's own turns, so Enter in live mode could be followed by a second turn)
            if (Mode == MoveMode.Live) _liveStalled = VoxelTurns.StallsAfter(Mode, live, Walker.HasOrder, step.StepsWalked + (step.PartialDm > 0 ? 1 : 0));
            LastMessage = Walker.TravelMode // Lane 3, opt-in: a travel turn's length is its own, whatever the zoom
                ? $"Turn {Walker.Turn} began: a turn of {CompactDuration(Walker.CurrentTurnSeconds)} ({VoxelLedger.Metres(Walker.BudgetDm)} at 1 m/s){(TravelTimeFollowsView ? ", its length the view's scale" : ", whatever the zoom")}" +
                  (step.SpentDm > 0 ? $"; walked {VoxelLedger.Metres(step.SpentDm)}; {step.Note}." : Walker.HasOrder ? $"; {step.Note}." : ".")
                : $"Turn {Walker.Turn} began at {VoxelLedger.ZoomName(_zoom)} (tier {tier}: {VoxelLedger.Metres(Walker.BudgetDm)} a turn)" +
                  (step.StepsWalked > 0 ? $"; walked {step.StepsWalked} step{(step.StepsWalked == 1 ? "" : "s")}, {VoxelLedger.Metres(step.SpentDm)}; {step.Note}." : Walker.HasOrder ? $"; {step.Note}." : ".");
            if (step.StepsWalked > 0 || step.PartialDm > 0) StartWalk(step.Walked, step.Costs, VoxelPace.PictureTier(Walker.TurnTier, _zoom));
            _hoverPlanStamp = -1;
        }

        public void ToggleMode()
        {
            Mode = BrickLive.Toggle(Mode);
            _liveStalled = false;
            LastMessage = Mode == MoveMode.Live ? "Live mode: an order walks on through its turn stops by itself." : "Turn-based mode: an order waits for Enter at each turn stop.";
        }

        private void CancelOrder(string how)
        {
            if (Settling) { RefusedSettling++; LastMessage = SettlingMessage; return; }
            if (!OrdersAllowed) { RefusedNoOrders++; LastMessage = $"Above {CapName}: {how} waits (point and select only up here; the order is kept)."; return; }
            if (Walker.Cancel()) { LastMessage = $"Order dropped ({how}): nothing refunded or spent; the unit stays on {Walker.Position}."; _liveStalled = false; }
            else LastMessage = $"No order to drop ({how}).";
            _hoverPlanStamp = -1;
        }

        public int NextCutDown(int cut)
        {
            var floors = Planet.BoardGrid.Floors;
            for (int i = floors.Count - 2; i >= 0; i--)
            {
                int y = floors[i] + Planet.BoardBase;
                if (y < cut) return y;
            }
            return BrickWalkPicking.NoCut;
        }

        public void SetCut(int cut)
        {
            _cut = cut;
            LastMessage = cut == BrickWalkPicking.NoCut ? "Cutaway off (V): everything shown." :
                $"Cutaway (C): on the board, cubes from height {cut - Planet.BoardBase} up are hidden (view only; cells and links unchanged).";
            _hoverPlanStamp = -1;
        }

        /// Round 38 review (BLK-2 of one review): the cut the drawn ground was built with. In play the ground builds off the main thread,
        /// so after C or V the old cut stays drawn until the rebuild lands; picking, the hexes shown and the grid follow what is drawn, not
        /// the key (b4 hid cubes from the pick that were still drawn). The pilot and the main-thread runs draw the new cut at once.
        public int DrawnCut => Planet != null && Planet.Procedural && !SyncTerrain && _drawnCut != int.MinValue ? _drawnCut : _cut;

        /// The cutaway hides the board's cubes from the cut up (a view: the walker, cells and links are untouched).
        public bool Hidden(int k, int x, int y, int z)
        {
            int cut = DrawnCut;
            if (cut == BrickWalkPicking.NoCut) return false;
            double s = VoxelPlanet.CubeEdge(k);
            if (y * s < cut) return false;
            double cx = (x + 0.5) * s, cz = (z + 0.5) * s;
            return Math.Abs(cx) <= 40 && Math.Abs(cz) <= 40 && y > 0;
        }

        /// A hex is shown (and can be picked) when the cubes it stands on are not hidden by the cutaway (round 24's IsShown).
        public bool CellShown(VoxelCellId id)
        {
            if (DrawnCut == BrickWalkPicking.NoCut || id.View != VoxelView.Top) return true;
            VoxelPlanet.FloorPoint(id, out double x, out double y, out double z);
            double s = VoxelPlanet.CubeEdge(id.Level);
            return !Hidden(id.Level, (int)Math.Floor(x / s), id.Floor - 1, (int)Math.Floor(z / s));
        }

        // ------------------------------------------------------------------ the view

        /// Round 30: the FLOATING ORIGIN. The scene is drawn relative to s_origin (world metres, double), so float coordinates stay
        /// small on a body thousands of km across (the pilot keeps it at the planet's centre). Positions go through V; directions
        /// (normals, the camera's forward and up) through Dv, which never subtracts the origin.
        private static OVec s_origin = new OVec(0, 0, 0);
        public static Vector3 V(OVec v) => new Vector3((float)(v.X - s_origin.X), (float)(v.Y - s_origin.Y), (float)(v.Z - s_origin.Z));
        public static Vector3 Dv(OVec v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);
        public OVec Origin => s_origin;
        public int OriginShifts { get; private set; }
        /// World metres (double) -> the scene's float coordinates; the self-test projects targets through this.
        public Vector3 ToUnity(OVec world) => V(world);
        /// The scene's float coordinates -> world metres (a ray's origin, for picking).
        public OVec ToWorld(Vector3 unity) => new OVec(unity.x + s_origin.X, unity.y + s_origin.Y, unity.z + s_origin.Z);
        /// The local up (unit) at a world point: the pilot's radius (round 29), the scaled body's surface normal.
        public OVec UpAt(OVec p)
        {
            Planet.LocalUp(p.X, p.Y, p.Z, out double ux, out double uy, out double uz, out double _);
            return new OVec(ux, uy, uz);
        }
        /// The ladder's distance from the camera to its target at this (gliding) camera level (VoxelZoom.CameraDistance).
        public double Distance => VoxelZoom.CameraDistance(Planet, _zoomExp);
        /// Round 33: the distance the camera actually stands from its target - the ladder's, or farther where that would leave it
        /// inside the body or too near its surface (VoxelZoom.ClearDistance). Exactly Distance wherever the ladder's pose is clear.
        public double ViewDistance { get { Pose(out var _, out var _, out var _, out double d); return d; } }

        /// Round 37 review: the geography's lift (metres along the local up) under a world point at the drawn level, by the drawn cubes'
        /// own column sample; 0 on round 36's body, the southern face and the sea.
        public double FocusLift(OVec p)
        {
            if (Planet == null || Planet.Geo == null || p.Y <= 0) return 0.0;
            int L = DrawnLevel;
            double s = VoxelPlanet.CubeEdge(L);
            return Planet.GeoLiftColumn(L, (int)Math.Floor(p.X / s), (int)Math.Floor(p.Y / s), (int)Math.Floor(p.Z / s));
        }
        /// Round 37 review: p moved onto the drawn (lifted) ground over its own plan point at level L (VoxelPlanet.GroundOver, the
        /// floors' own rule), where the geography lifts that column; false elsewhere (the caller keeps its bare-lens rule there). Lifting
        /// along the lens's normal by one column's lift lands over another column, up to the lift times the normal's tilt away (140 km
        /// at Wim), so at the finer levels a focus put there left the drawn ground.
        public bool OnLiftedGround(int L, OVec p, out OVec g)
        {
            g = p;
            if (Planet == null || Planet.Geo == null || p.Y <= 0) return false;
            double s = VoxelPlanet.CubeEdge(L);
            if (Planet.GeoLiftColumn(L, (int)Math.Floor(p.X / s), 0, (int)Math.Floor(p.Z / s)) <= 0) return false;
            double y = Planet.GroundOver(L, p.X, p.Z);
            if (double.IsNaN(y)) return false;
            g = new OVec(p.X, y, p.Z);
            return true;
        }
        private OVec _clearTarget, _clearDir;
        private double _clearLadder = double.NaN, _clearResult;
        private double ClearedDistance(OVec target, OVec dir, double ladder)
        {
            if (ladder == _clearLadder && target.Equals(_clearTarget) && dir.Equals(_clearDir)) return _clearResult; // the same pose: one ray a frame
            _clearTarget = target; _clearDir = dir; _clearLadder = ladder;
            _clearResult = VoxelZoom.ClearDistance(Planet, target, dir, ladder, Planet.Geo != null ? DrawnLevel : -1); // round 37 review: the lifted terrain too
            return _clearResult;
        }

        /// Round 30: the camera's world position (double), from its pose (the transform's float position is 1 m coarse at 10^7 m).
        public OVec CameraWorld { get { Pose(out var p, out var _, out var _); return p; } }

        /// Round 30: the pointer's ray in world metres. Unity's ScreenPointToRay un-projects in floats at the camera's scene position;
        /// with the camera 10^7 m from the scene's float origin (the whole-world view) that direction is off by degrees, a pick
        /// landing hundreds of km from the pointer. On the scaled body the ray is built here from the camera's double position and its
        /// own axes; the pilot keeps ScreenPointToRay exactly as in round 29.
        public void PointerRay(Vector2 pointer, out OVec origin, out OVec dir)
        {
            if (!Planet.Procedural)
            {
                var ray = _cam.ScreenPointToRay(pointer);
                origin = ToWorld(ray.origin);
                dir = new OVec(ray.direction.x, ray.direction.y, ray.direction.z);
                return;
            }
            Pose(out var pos, out var _, out var _);
            var rect = _cam.pixelRect;
            double nx = (pointer.x - rect.x) / rect.width * 2.0 - 1.0, ny = (pointer.y - rect.y) / rect.height * 2.0 - 1.0;
            double t = Math.Tan(_cam.fieldOfView * 0.5 * Math.PI / 180.0), aspect = rect.width / (double)rect.height;
            var tr = _cam.transform;
            Vector3 f = tr.forward, r = tr.right, u = tr.up;
            origin = pos;
            dir = new OVec(f.x + (r.x * nx * aspect + u.x * ny) * t, f.y + (r.y * nx * aspect + u.y * ny) * t, f.z + (r.z * nx * aspect + u.z * ny) * t).Normalized();
        }

        /// The local frame at the focus: up (the planet's radius), north (toward +Y; toward +Z at the poles), and the heading's
        /// forward and right along the ground.
        private void Frame(out OVec up, out OVec north, out OVec fwd, out OVec right) => FrameOf(Planet, _focus, _heading, out up, out north, out fwd, out right);

        /// Round 34 A: the local frame at a focus on a body, for a heading (the arithmetic Frame always used, made static so the
        /// self-test can rebuild a recorded observation's pose on that observation's own body).
        public static void FrameOf(VoxelPlanet p, OVec focus, double headingDeg, out OVec up, out OVec north, out OVec fwd, out OVec right)
        {
            p.LocalUp(focus.X, focus.Y, focus.Z, out double ux, out double uy, out double uz, out double _);
            up = new OVec(ux, uy, uz);
            var reference = Math.Abs(up.Y) > 0.99 ? new OVec(0, 0, 1) : new OVec(0, 1, 0);
            north = (reference - up * reference.Dot(up)).Normalized();
            fwd = OVec.Rotate(north, up, headingDeg);
            right = up.Cross(fwd).Normalized();
        }

        public void Pose(out OVec position, out OVec target, out OVec upHint) => Pose(out position, out target, out upHint, out double _);

        /// The camera's pose; distance: how far it stands from its target (round 33: the ladder's, or the clearance rule's).
        public void Pose(out OVec position, out OVec target, out OVec upHint, out double distance)
        {
            if (ComparisonPose != null)
            {
                position = ComparisonPose.Position; target = ComparisonPose.Target; upHint = ComparisonPose.Up;
                distance = (position - target).Length;
                return;
            }
            PoseOf(Planet, _focus, _heading, _tilt, _zoomExp, PoseBlend, ClearedDistance, out position, out target, out upHint, out distance); // round 33: never inside the body
        }

        /// Round 38 review (BLK-2 of the other review): how far the camera's target is drawn from the focus toward the body's centre.
        /// Ground-following: round 34's CentreBlend of the zoom (0 to k 19, then 0.35, 0.65, 0.90 and 1 from k 23). With the free camera
        /// 0 at every zoom - the target is its pivot (b4 kept the blend, so from k 20 the pivot moved only part of the view, and from k 23
        /// none of it). T glides between the two over FreeBlendSeconds.
        public double PoseBlend
        {
            get
            {
                if (Planet == null) return 0.0;
                double want = FreeCamera && Planet.Procedural ? 0.0 : VoxelZoom.CentreBlend(Planet, _zoomExp);
                if (double.IsNaN(_blendFrom)) return want;
                double t = (Time.unscaledTime - _blendStart) / FreeBlendSeconds;
                if (t >= 1.0) { _blendFrom = double.NaN; return want; }
                return _blendFrom + (want - _blendFrom) * SmoothStep(0, 1, t);
            }
        }

        /// Round 34 A: the camera's pose on a body from a focus, a heading, a tilt and a (gliding) camera level - the target blends
        /// from the focus to the centre (CentreBlend), the line of sight leaves it at the tilt above the focus's horizontal, the
        /// distance is the ladder's after `clear` (the clearance rule). Exactly the arithmetic Pose always used, made static.
        public static void PoseOf(VoxelPlanet p, OVec focus, double headingDeg, double tiltDeg, double zoomExp, Func<OVec, OVec, double, double> clear,
                                  out OVec position, out OVec target, out OVec upHint, out double distance)
            => PoseOf(p, focus, headingDeg, tiltDeg, zoomExp, VoxelZoom.CentreBlend(p, zoomExp), clear, out position, out target, out upHint, out distance);

        /// The same pose with the centre blend given (round 38 review: the free camera's is 0).
        public static void PoseOf(VoxelPlanet p, OVec focus, double headingDeg, double tiltDeg, double zoomExp, double blend, Func<OVec, OVec, double, double> clear,
                                  out OVec position, out OVec target, out OVec upHint, out double distance)
        {
            FrameOf(p, focus, headingDeg, out var up, out var _, out var fwd, out var _);
            target = OVec.Lerp(focus, new OVec(0, 0, 0), blend);
            double tilt = tiltDeg * Math.PI / 180.0;
            var dir = (up * Math.Sin(tilt) - fwd * Math.Cos(tilt)).Normalized();
            distance = clear(target, dir, VoxelZoom.CameraDistance(p, zoomExp));
            position = target + dir * distance;
            upHint = up;
        }

        /// Round 34 A, the SAME-POSE comparison (the owner: "show [the owner] the orbital view from the same viewpoint as before"): a camera
        /// state - position, target and up, in world metres - to stand at exactly, instead of where this body's ladder would put it.
        /// The self-test sets it to round 33 r2 b8's recorded whole-world pose (rebuilt with PoseOf on b8's own body and data) around
        /// its before/after frames: an auto-fit to the thinner Ring would stand nearer and make a flatter world look like a smaller one.
        /// Never set by play (null: the ladder's pose). Everything the view places - the terrain, the sky's stand-ins, the HUD's
        /// distance, the clip planes - reads the camera through Pose, so all of it follows.
        public sealed class FixedPose { public OVec Position, Target, Up; }
        public FixedPose ComparisonPose;

        /// Round 34 A: the self-test's shape probe points the camera at chosen places of the body - the focus only (the walker, the
        /// turn and the order are never touched; play moves the focus with W/A/S/D, F and R). The terrain recentres on it by itself.
        public void SetFocus(OVec p) { _focus = p; }

        private static double SmoothStep(double a, double b, double x)
        {
            double t = Math.Max(0, Math.Min(1, (x - a) / (b - a)));
            return t * t * (3 - 2 * t);
        }

        private void ApplyView()
        {
            Pose(out var pos, out var target, out var upHint, out double d); // round 33: d where the camera stands (ViewDistance)
            var fwd = (target - pos).Normalized();
            _cam.transform.SetPositionAndRotation(V(pos), Quaternion.LookRotation(Dv(fwd), Dv(upHint)));
            _cam.nearClipPlane = (float)Math.Min(0.5, Math.Max(0.1, d * 0.004)); // never past 1 m: a capture's HUD canvas sits there
            double far = Planet.Procedural ? Math.Max(d * 4.0 + 1500.0, d + HorizonMetres() + 2.2 * Planet.EqRadius * VoxelZoom.CentreBlend(Planet, _zoomExp)) : d * 4.0 + 1500.0;
            // round 33: out to the sky's stand-ins (drawn beyond the body and the torus, LedgeSky.DrawDistance) and the torus itself
            if (Planet.Procedural && Planet.Astronomy != null) far = Math.Max(far, 1.1 * LedgeSky.DrawDistance(Planet.Astronomy, Planet.BoundingRadius, pos.Length));
            _cam.farClipPlane = (float)far;
            float s = UnitScale;
            if (_unit != null && Math.Abs(_unit.localScale.x - s) > 1e-6f) _unit.localScale = new Vector3(s, s, s);
        }

        public float UnitScale => Planet.Procedural ? (float)Math.Max(1.0, Math.Pow(2.0, DrawnLevel - 1.0)) : (float)Math.Max(1.0, Math.Pow(2.0, Math.Min(_zoomExp, OrbitLevel) - 1.0));
        private float LineScale => Planet.Procedural ? (float)Math.Pow(2.0, DrawnLevel) : (float)Math.Pow(2.0, _zoomExp);
        /// Round 30: the level of the cubes drawn (and hexes picked) at this camera level (VoxelZoom: the pilot draws level k, and
        /// changes it at once while the camera glides, as in round 29). The scaled body draws for where the camera IS on its glide:
        /// drawing 1 m cubes out to the horizon while the camera is still 10^7 m out held 238,648 faces in build 5.
        public int DrawnLevel => Planet.Procedural ? VoxelZoom.DrawnLevel(Planet, Math.Max(0, Math.Min(Planet.Top, DetentsPerLevel == 1 ? (int)Math.Round(_zoomExp) : _drawnK))) : VoxelZoom.DrawnLevel(Planet, _zoom);
        /// Round 30: how far the camera can see ground (metres from the focus), from its height over the surface.
        public double HorizonMetres()
        {
            double h = Math.Max(1.0, EyeHeight());
            // the largest radius of curvature (the pole's): round 33, the lens's from its profile; the pilot's sphere its radius
            double rc = Planet.Lens != null ? Planet.Lens.PoleCurvatureRadius : Planet.EqRadius * Planet.EqRadius / Planet.PolarRadius;
            return Math.Sqrt(2.0 * rc * h + h * h);
        }

        /// Round 38 review (BLK-3 of one review): the camera's height above the ground - the ladder's height over its target, plus with
        /// the free camera the pivot's own height above the ground under it. b4 measured from the pivot alone, so a pivot raised and then
        /// zoomed in sized its rings and its picks for ground a ladder's distance away when the ground was far more.
        public double EyeHeight() => ViewDistance * Math.Sin(_tilt * Math.PI / 180.0) +
                                     (FreeCamera && Planet.Procedural ? Math.Max(0.0, FreeCameraRules.HeightAboveGround(Planet, DrawnLevel, _focus)) : 0.0);
        /// How far the camera is from the ground it is centred on: the focus, or with the free camera the ground under its pivot.
        public double EyeToGround => FreeCamera && Planet.Procedural ? (CameraWorld - GroundAnchor).Length : ViewDistance;

        private void MaybeShiftOrigin()
        {
            if (!Planet.Procedural) return;
            double grid = VoxelPlanet.CubeEdge(Math.Min(Planet.Top, DrawnLevel + 12));
            var snapped = new OVec(Math.Round(_focus.X / grid) * grid, Math.Round(_focus.Y / grid) * grid, Math.Round(_focus.Z / grid) * grid);
            if ((snapped - s_origin).Length < 1e-6) return;
            s_origin = snapped;
            OriginShifts++;
            _forceTerrain = true;
            // round 38: the committed ground was built for its own origin; it stays where it is in the world until the rebuild lands
            foreach (var mr in _terrainFine.Values) mr.transform.localPosition = V(_terrainOrigin);
            foreach (var mr in _terrainCoarse.Values) mr.transform.localPosition = V(_terrainOrigin);
            _outlineKey = "";
            if (_unit != null) _unit.SetPositionAndRotation(V(DisplayPoint(UnitPoint)), Quaternion.LookRotation(Dv(_unitForward), Dv(UnitUp.Length > 0 ? UnitUp : new OVec(0, 1, 0))));
        }

        private void AimLight()
        {
            if (_light == null) return;
            var t = _cam.transform;
            _light.transform.rotation = Quaternion.LookRotation(t.forward * 0.80f - t.up * 0.45f + t.right * 0.25f, t.up);
        }

        // ------------------------------------------------------------------ the terrain: real cubes of the zoom's level

        /// Which level-k cubes the fine window holds (levels 0 and 1): those whose level-(k+2) cube is centred within the window
        /// radius of the window centre, so the window is a union of whole level-(k+2) cubes and the coarse rest fits it exactly.
        public bool InWindow(int k, int x, int y, int z)
        {
            if (Planet.Procedural)
            {
                // the scaled body: the finest ring (pointing there selects; the coarser rings beyond are "far cubes")
                if (_drawnGlobal) return true;
                if (UseFrustumRings) return k == _drawnLevel && _fineDrawn.Contains((x, y, z)); // round 32: exactly the cubes ring 0 drew
                double s = VoxelPlanet.CubeEdge(k), ring = RingCubes * s;
                double px = (x + 0.5) * s - _windowCentre.X, py = (y + 0.5) * s - _windowCentre.Y, pz = (z + 0.5) * s - _windowCentre.Z;
                return px * px + py * py + pz * pz <= ring * ring;
            }
            if (k >= 2) return true;
            double S = VoxelPlanet.CubeEdge(k + 2), radius = WindowCubes * VoxelPlanet.CubeEdge(k);
            double cx = ((x >> 2) + 0.5) * S - _windowCentre.X, cy = ((y >> 2) + 0.5) * S - _windowCentre.Y, cz = ((z >> 2) + 0.5) * S - _windowCentre.Z;
            return cx * cx + cy * cy + cz * cz <= radius * radius;
        }

        /// What is drawn at a level-k cube at zoom k: the cube itself inside the window (or everywhere from x4 out), else its
        /// level-(k+2) cube; the cutaway hides the board's cubes from the cut up.
        public bool DrawnSolid(int k, int x, int y, int z)
        {
            if (Planet.Procedural) return !Hidden(k, x, y, z) && Planet.Solid(k, x, y, z);
            if (k >= 2 || InWindow(k, x, y, z)) return !Hidden(k, x, y, z) && Planet.Solid(k, x, y, z);
            return !Hidden(k + 2, x >> 2, y >> 2, z >> 2) && Planet.Solid(k + 2, x >> 2, y >> 2, z >> 2);
        }

        private void RedrawTerrain(bool force)
        {
            if (Planet.Procedural) { if (RedrawTerrainScaled(force || _forceTerrain)) _forceTerrain = false; return; }
            int k = _zoom;
            bool recentre = k <= 1 && (_windowCentre - _focus).Length > WindowCubes * VoxelPlanet.CubeEdge(k) * 0.25;
            if (!force && k == _drawnLevel && _cut == _drawnCut && !recentre) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _windowCentre = _focus;
            var fine = new List<VoxelFace>();
            var coarse = new List<VoxelFace>();
            int o = VoxelPlanet.Offset(k);
            Func<int, int, int, bool> hiddenK = (x, y, z) => Hidden(k, x, y, z);
            if (k >= 2)
            {
                Planet.CollectFaces(k, -o, o - 1, -o, o - 1, null, hiddenK, fine);
                DrawnCoarseLevel = -1;
            }
            else
            {
                double radius = WindowCubes * VoxelPlanet.CubeEdge(k) + 4 * VoxelPlanet.CubeEdge(k + 2);
                double s = VoxelPlanet.CubeEdge(k);
                int x0 = (int)Math.Floor((_focus.X - radius) / s), x1 = (int)Math.Floor((_focus.X + radius) / s);
                int z0 = (int)Math.Floor((_focus.Z - radius) / s), z1 = (int)Math.Floor((_focus.Z + radius) / s);
                Planet.CollectFaces(k, x0, x1, z0, z1, (x, y, z) => InWindow(k, x, y, z), hiddenK, fine);
                int K = k + 2, O = VoxelPlanet.Offset(K);
                Func<int, int, int, bool> outside = (x, y, z) =>
                {
                    double S = VoxelPlanet.CubeEdge(K), r = WindowCubes * VoxelPlanet.CubeEdge(k);
                    double cx = (x + 0.5) * S - _windowCentre.X, cy = (y + 0.5) * S - _windowCentre.Y, cz = (z + 0.5) * S - _windowCentre.Z;
                    return cx * cx + cy * cy + cz * cz > r * r;
                };
                Planet.CollectFaces(K, -O, O - 1, -O, O - 1, outside, (x, y, z) => Hidden(K, x, y, z), coarse);
                DrawnCoarseLevel = K;
            }
            Fill(_terrainFine, "Cubes", fine);
            Fill(_terrainCoarse, "Far cubes", coarse);
            DrawnFineFaces = fine.Count;
            DrawnCoarseFaces = coarse.Count;
            _drawnLevel = k;
            _drawnCut = _cut;
            _outlineKey = "";
            LastTerrainMs = watch.Elapsed.TotalMilliseconds;
        }

        // ---- round 30: the scaled body's drawn ground (nothing stored: every face computed from the cube rule when needed)
        /// Round 30: the mean frame time over the last half second (shown on the scaled body's HUD; measured in this window).
        public double FrameMs { get; private set; }
        private float _frameAcc;
        private int _frameCount;
        /// Round 31: how long the last route preview took to plan, the longest so far, and how many were planned.
        public double LastPlanMs { get; private set; }
        public double PeakPlanMs { get; private set; }
        public int PlansMade { get; private set; }
        public void ResetPlanStats() { PeakPlanMs = 0; PlansMade = 0; }
        public int RingCount { get; private set; }
        public int LastRingLevel { get; private set; }
        public int RingColumnsLooked { get; private set; }
        public bool DrawnWhole => _drawnGlobal;
        public double LastOutlineMs { get; private set; }
        public string DrawnRepresentation { get; private set; } = "";
        public int DrawnVertices { get; private set; }
        public int PeakDrawnFaces { get; private set; }

        /// The whole body in cubes of the drawn level once the finest ring would cover it (or the camera looks at its centre);
        /// otherwise RINGS around the focus: the drawn level out to RingCubes of its cubes, then each ring one level coarser and
        /// twice as far (RingCubes of its own cubes), out to the camera's horizon or round the whole body. Within the focus view's
        /// domain the ground comes from the heightfield fast path; the board's box and other views' ground from the cube rule.
        // ---- round 38: the rebuild off the main thread (VoxelTerrainWorker); the decision stays here, the commit swaps the result in whole
        /// Round 38: true runs the terrain build on the main thread, as rounds 30-37 did (`--sync-terrain`, and every older self-test, so
        /// their frame-by-frame expectations hold); false (play) builds on the worker while the committed ground stays drawn.
        public static bool SyncTerrain;
        public const string SyncTerrainArg = "--sync-terrain", AsyncTerrainArg = "--async-terrain";
        private static readonly string[] SyncSelfTestArgs = { "--geo-selftest", "--wheel-overlay-selftest", "--border-probe", "--cube-selftest" };
        private VoxelTerrainWorker _worker;
        private VoxelPlanWorker _planner;
        private VoxelPlanWorker.Job _planJob;
        /// Round 38: route previews planned on the planner thread so far (play), and the last one's search time there.
        public int PlannerPlans => _planner?.Planned ?? 0;
        private VoxelTerrainWorker.Job _terrainJob;
        // ---- round 38 review: what the player waits for, one entry an event (recorded only while the frame probe records: the perf
        // self-test reads and clears them per scene; play keeps nothing). Terrain: from the first frame the view no longer matched the
        // committed ground to the frame its rebuild was committed (wall ms; the last committed ground stays drawn meanwhile), and that
        // build's own time. Preview: from the frame the rested pointer's plan was asked for to the frame the preview appeared, and the
        // search's own time. Click plan: a click that planned on the spot because its preview had not landed (main thread, that frame).
        public readonly List<double> TerrainWaitMs = new List<double>(), TerrainBuildMs = new List<double>(), PreviewWaitMs = new List<double>(),
                                     PreviewPlanMs = new List<double>(), ClickPlanMs = new List<double>();
        private long _terrainWantedSince, _planAskedAt;
        private static void RecordWait(List<double> list, double ms) { if (VoxelFrameProbe.Recording && list.Count < 100_000) list.Add(ms); }
        private Dictionary<(int, int, int, int), CubeLocal.Corner> _spareCorners;
        private long _terrainSerial;
        private int _focusPlacedLevel = -1;
        private OVec _terrainOrigin;
        /// A rebuild is building on the worker now (the drawn ground is the last committed one).
        public bool TerrainBusy => _terrainJob != null;
        public int TerrainCommits { get; private set; }
        public double LastTerrainCollectMs { get; private set; }
        public double LastTerrainFillMs { get; private set; }
        public bool LastTerrainOnWorker { get; private set; }
        public int WorkerBuilds => _worker?.Built ?? 0;

        private Dictionary<(int, int, int, int), CubeLocal.Corner> TakeSpareCorners()
        {
            var c = _spareCorners ?? new Dictionary<(int, int, int, int), CubeLocal.Corner>();
            _spareCorners = null;
            return c;
        }

        /// The scaled body's drawn ground: decides whether the view needs a rebuild (round 30-37's tests, unchanged), then builds it -
        /// on the worker (the committed ground stays drawn meanwhile) or, with SyncTerrain, here. False when a rebuild is wanted but
        /// one is still building (asked again next frame).
        private bool RedrawTerrainScaled(bool force)
        {
            if (_terrainJob != null && _terrainJob.Done)
            {
                var done = _terrainJob; _terrainJob = null;
                if (done.Result.Error != null) { Debug.LogWarning("[VoxelPlanetDemo] terrain build failed on the worker: " + done.Result.Error); _spareCorners = done.Corners; force = true; }
                else { VoxelFrameProbe.Mark(VoxelFrameProbe.TerrainFill); Commit(done.Result); VoxelFrameProbe.Mark(VoxelFrameProbe.TerrainDecide); }
            }
            int L = DrawnLevel;
            // round 37 review: each level draws its own ground (the geography's finer octaves); on a new level over raised land the
            // focus moves onto that level's drawn ground straight below or above it - before the rings are sized from the camera's
            // distance (a focus left inside another level's ground pushed the camera, and with it the rings, far out)
            if (L != _focusPlacedLevel)
            {
                if (!FreeCamera) _focus = OnLiftedGround(L, _focus, out var onGround) ? onGround : KeepOnGround(_focus, L);
                _focusPlacedLevel = L;
            }
            var anchor = GroundAnchor;
            double s = VoxelPlanet.CubeEdge(L);
            bool global = VoxelZoom.CentreBlend(Planet, _zoomExp) >= 0.999 || RingCubes * s >= Planet.EqRadius;
            double r0 = global ? 0 : RingR0Now(L, anchor);
            bool play = !SyncTerrain; // round 38 B: in play a small dolly back and forth reuses the ground already drawn
            if (play && !global && L == _drawnLevel && RingR0 > 0 && r0 < RingR0 && r0 >= RingR0 / 2) r0 = RingR0;
            bool recentre = !global && (_windowCentre - anchor).Length > r0 * 0.25;
            int needed = global ? 1 : RingsNeeded(L, r0);
            if (play && !global && L == _drawnLevel && !_drawnGlobal && needed < RingCount) needed = RingCount;
            bool culled = !global && UseFrustumRings && r0 > RingCubes * s * 1.0001;
            var eyeMove = CameraWorld - _drawnEye;
            if (play)
            {
                // the eye sliding along its own line of sight (the wheel) shows no new ground at the sides: only sideways motion counts
                Pose(out var ep, out var et, out var _);
                var los = (et - ep).Normalized();
                eyeMove = eyeMove - los * eyeMove.Dot(los);
            }
            bool turned = culled && RingsCulled && (Math.Abs(DeltaDeg(_heading, _drawnHeading)) > CullRebuildDeg || Math.Abs(_tilt - _drawnTilt) > CullRebuildDeg ||
                                                     eyeMove.Length > 0.25 * r0);
            string mode = ModeKey();
            if (!force && L == _drawnLevel && _cut == _drawnCut && !recentre && global == _drawnGlobal && needed == RingCount && r0 == RingR0 &&
                culled == RingsCulled && !turned && mode == _drawnMode) { if (_terrainJob == null) _terrainWantedSince = 0; return true; }
            if (_terrainWantedSince == 0) _terrainWantedSince = VoxelFrameProbe.Now;
            if (_terrainJob != null) return false;
            var req = MakeRequest(L, global, r0, needed, culled, mode);
            VoxelFrameProbe.Detail = $"level {L}, {(global ? "whole body" : $"ring 0 {r0 / s:0} cubes ({r0 / 1000:0} km), {needed} rings{(culled ? " culled" : "")}")}; camera {(CameraWorld - _focus).Length / 1000:0} km from the focus, ladder {Distance / 1000:0} km";
            if (SyncTerrain || _worker == null)
            {
                VoxelFrameProbe.Mark(VoxelFrameProbe.TerrainCollect);
                var r = TerrainBuild.Build(Planet, req, TakeSpareCorners());
                VoxelFrameProbe.Mark(VoxelFrameProbe.TerrainFill);
                Commit(r);
                VoxelFrameProbe.Mark(VoxelFrameProbe.TerrainBook);
            }
            else _terrainJob = _worker.Submit(req, TakeSpareCorners());
            return true;
        }

        private TerrainRequest MakeRequest(int L, bool global, double r0, int needed, bool culled, string mode)
        {
            var centre = _keepWindow ? _windowCentre : GroundAnchor; // (the self-test's panned overlay case keeps the window; nothing else does)
            _keepWindow = false;
            var q = new TerrainRequest
            {
                Serial = ++_terrainSerial, Level = L, Needed = needed, Cut = _cut, Global = global, Culled = culled, R0 = r0,
                FrustumRings = UseFrustumRings, CubeLocalMeshes = UseCubeLocal, ShapeNear = SmoothNearRing(L),
                LegacyGains = CubeLocal.LegacyGains, GuidedMaxShift = CubeLocal.GuidedMaxShift,
                Heading = _heading, Tilt = _tilt, Centre = centre, Origin = s_origin, Eye = CameraWorld, Mode = mode,
            };
            if (culled)
            {
                // the view test MakeVisible builds, from the pose now
                Pose(out var pos, out var target, out var upHint);
                var fwd = (target - pos).Normalized();
                var right = fwd.Cross(upHint).Normalized();
                var up = right.Cross(fwd).Normalized();
                double aspect = _cam.pixelRect.width / Math.Max(1.0, _cam.pixelRect.height);
                double halfV = _cam.fieldOfView * 0.5, halfH = Math.Atan(Math.Tan(halfV * Math.PI / 180.0) * aspect) * 180.0 / Math.PI;
                q.HasView = true; q.ViewPos = pos; q.ViewFwd = fwd; q.ViewRight = right; q.ViewUp = up;
                q.TanV = Math.Tan(Math.Min(89.0, halfV + CullMarginDeg) * Math.PI / 180.0);
                q.TanH = Math.Tan(Math.Min(89.0, halfH + CullMarginDeg) * Math.PI / 180.0);
            }
            return q;
        }

        /// Swaps a built ground in whole: meshes, rings, the corner cache, the drawn-cube set and the numbers the HUD and tests read.
        private TerrainRequest _committedRequest;

        /// Round 38, for the self-test: the committed ground rebuilt from its own request here on the main thread with the main planet,
        /// compared face by face (and mesh by mesh) with what the worker built and the commit drew. True when identical.
        public bool CommittedTerrainMatchesMainThreadBuild(out string detail)
        {
            detail = "nothing committed";
            if (_committedRequest == null || _auditFaces == null) return false;
            var r = TerrainBuild.Build(Planet, _committedRequest, new Dictionary<(int, int, int, int), CubeLocal.Corner>());
            bool facesSame = SameFaces(r.Fine, _auditFaces) && SameFaces(r.Coarse, _auditFacesCoarse);
            int meshes = 0, meshDiff = 0;
            var all = new List<(StyleMesh m, Dictionary<int, MeshRenderer> set)>();
            foreach (var m in r.FineMeshes) all.Add((m, _terrainFine));
            foreach (var m in r.CoarseMeshes) all.Add((m, _terrainCoarse));
            foreach (var (m, set) in all)
            {
                meshes++;
                if (!set.TryGetValue(m.Style, out var mr) || !mr.enabled) { meshDiff++; continue; }
                var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
                var v = new List<Vector3>(); mesh.GetVertices(v);
                bool same = v.Count == m.V.Length;
                for (int i = 0; same && i < v.Count; i++) if ((v[i] - m.V[i]).sqrMagnitude > 1e-6f) same = false;
                if (!same) meshDiff++;
            }
            detail = $"request {_committedRequest.Serial} (level {_committedRequest.Level}, {(LastTerrainOnWorker ? "built on the worker" : "built on the main thread")}): faces {_auditFaces.Count} + {_auditFacesCoarse.Count} drawn, the main-thread build {r.Fine.Count} + {r.Coarse.Count}, the same in order {facesSame}; style meshes {meshes}, differing {meshDiff}";
            return facesSame && meshDiff == 0;
        }

        /// Round 38, for the self-test: the route preview shown now, planned again here on the main thread (Walker.Plan) and compared
        /// cell by cell and cost by cost. True when the preview exists and is identical.
        public bool HoverPlanMatchesMainThread(out string detail)
        {
            detail = "no preview shown";
            if (_hoverPlan == null || !_hoverPlanTarget.HasValue) return false;
            var again = Walker.Plan(_hoverPlanTarget.Value);
            bool same = again.Ok == _hoverPlan.Ok && again.Path.Count == _hoverPlan.Path.Count && again.CostDm == _hoverPlan.CostDm;
            for (int i = 0; same && i < again.Path.Count; i++) if (again.Path[i] != _hoverPlan.Path[i]) same = false;
            for (int i = 0; same && i < again.StepCosts.Count; i++) if (again.StepCosts[i] != _hoverPlan.StepCosts[i]) same = false;
            detail = $"preview to {_hoverPlanTarget.Value}: {_hoverPlan.Path.Count} cells, {VoxelLedger.Metres(_hoverPlan.CostDm)} ({(_planner != null ? "planned on the planner thread" : "planned on the main thread")}, {LastPlanMs:0.0} ms); the main thread's search: {again.Path.Count} cells, {VoxelLedger.Metres(again.CostDm)}; identical {same}";
            return same;
        }

        private static bool SameFaces(List<VoxelFace> a, List<VoxelFace> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Level != b[i].Level || a[i].X != b[i].X || a[i].Y != b[i].Y || a[i].Z != b[i].Z || a[i].Dir != b[i].Dir || a[i].Style != b[i].Style) return false;
            return true;
        }

        private void Commit(TerrainResult r)
        {
            var q = r.Req;
            _committedRequest = q;
            int L = q.Level;
            double s = VoxelPlanet.CubeEdge(L);
            _windowCentre = q.Centre;
            _drawnGlobal = q.Global;
            _drawnLevel = L;
            _drawnMode = q.Mode;
            var oldCorners = _corners; _corners = r.Corners; _spareCorners = oldCorners;
            _solidOf.Clear(); _pinOf.Clear(); _ringRadii.Clear(); _ringRadii.AddRange(r.RingRadii); _drawnCubes = null; _columnTris.Clear();
            LastRingLevel = r.LastRingLevel;
            RingColumnsLooked = q.Global ? 0 : r.Looked;
            RingCount = r.Rings;
            if (q.Global) DrawnRepresentation = $"the whole body in level {L} cubes" + (q.CubeLocalMeshes ? ", each cube's own mesh shaped (cube-local)" : "");
            else DrawnRepresentation = q.FrustumRings
                    ? $"{r.Rings} ring{(r.Rings == 1 ? "" : "s")} round the focus, sized to the camera: level {L} cubes out to {VoxelLedger.Metres((long)(q.R0 * 10))}" +
                      $"{(q.Culled ? " (only what the view can see)" : "")}, then each ring one level coarser and twice as far, to level {LastRingLevel}" +
                      (q.CubeLocalMeshes ? (q.ShapeNear ? "; every ring in cube-local meshes (the near one too: round 37's smoothing)" : "; the far rings in cube-local meshes") : "")
                    : $"{r.Rings} ring{(r.Rings == 1 ? "" : "s")} round the focus: level {L} cubes out to {VoxelLedger.Metres((long)(RingCubes * s * 10))}, then each ring one level coarser and twice as far, to level {LastRingLevel}";
            _terrainOrigin = q.Origin;
            ApplyMeshes(_terrainFine, "Cubes", r.FineMeshes);
            ApplyMeshes(_terrainCoarse, "Far cubes", r.CoarseMeshes);
            _auditFaces = r.Fine; _auditFacesCoarse = r.Coarse; _auditTops = null;
            _fineDrawn = r.FineDrawn;
            DrawnFineFaces = r.Fine.Count;
            DrawnCoarseFaces = r.Coarse.Count;
            DrawnVertices = 4 * (r.Fine.Count + r.Coarse.Count);
            DeformedFaces = q.CubeLocalMeshes ? r.Coarse.Count + (q.Global || q.ShapeNear ? r.Fine.Count : 0) : 0;
            CornersShifted = r.Shifted;
            PeakDrawnFaces = Math.Max(PeakDrawnFaces, r.Fine.Count + r.Coarse.Count);
            DrawnCoarseLevel = q.Global ? -1 : L + 1;
            RingR0 = q.R0; RingsCulled = q.Culled; RingColumnsCulled = r.CulledColumns;
            _drawnHeading = q.Heading; _drawnTilt = q.Tilt; _drawnEye = q.Eye;
            _drawnCut = q.Cut;
            _outlineKey = "";
            _outlineJob = null; // round 38 review: a grid build in progress was for the ground just replaced
            LastTerrainMs = r.BuildMs; LastTerrainCollectMs = r.CollectMs; LastTerrainFillMs = r.FillMs; LastTerrainOnWorker = r.OnWorker;
            TerrainCommits++;
            if (_terrainWantedSince != 0) { RecordWait(TerrainWaitMs, VoxelFrameProbe.MsSince(_terrainWantedSince)); _terrainWantedSince = 0; }
            RecordWait(TerrainBuildMs, r.BuildMs);
            if (r.BuildMs > 1000.0) Debug.Log($"[VoxelPlanetDemo] slow terrain build {r.BuildMs:0} ms ({(r.OnWorker ? "worker" : "main thread")}: collect {r.CollectMs:0}, meshes {r.FillMs:0}): level {L}, ring 0 {q.R0 / s:0} cubes, {r.Rings} rings, {r.Looked} columns looked, {r.Fine.Count + r.Coarse.Count} faces");
        }

        /// The built meshes onto the style renderers (made on first use, as Fill makes them), placed at the origin they were built for
        /// (an origin shift moves them, below, until the next commit).
        private void ApplyMeshes(Dictionary<int, MeshRenderer> set, string name, List<StyleMesh> meshes)
        {
            foreach (var kv in set) kv.Value.enabled = false;
            foreach (var m in meshes)
            {
                if (!set.TryGetValue(m.Style, out var mr))
                {
                    int family = m.Style / 6, shade = (m.Style / 2) % 3, parity = m.Style % 2;
                    var b = FamilyColors[Math.Min(family, FamilyColors.Length - 1)];
                    float k = Shades[shade] * (parity == 0 ? 1f : 0.94f);
                    mr = MakeRenderer($"{name} style {m.Style}", new Color(b.r * k, b.g * k, b.b * k));
                    set[m.Style] = mr;
                }
                var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
                mesh.Clear();
                mesh.SetVertices(m.V);
                mesh.SetNormals(m.N);
                mesh.SetTriangles(m.T, 0);
                mesh.RecalculateBounds();
                mr.transform.localPosition = V(_terrainOrigin);
                _faceOwners[mr] = m.Owners;
                _rendererShaped[mr] = m.Shaped;
                mr.enabled = true;
            }
        }

        private string ModeKey() => $"{LegacyR31Terrain}|{FrustumRings}|{CubeLocalMeshes}|{Planet.LegacyAirSideFaces}|{CubeLocal.LegacyGains}"; // round 36: the comparison switch redraws

        private static double DeltaDeg(double a, double b)
        {
            double d = (a - b) % 360.0;
            if (d > 180) d -= 360; else if (d < -180) d += 360;
            return d;
        }

        /// Ring 0's outer radius (metres) for drawn level L now: round 31's 48 cubes, or (round 32) RingScale times the camera's distance
        /// from the focus when that is more, in quarter-octave steps so a glide rebuilds only now and then.
        private double RingR0Now(int L) => RingR0Now(L, _focus);

        private double RingR0Now(int L, OVec centre)
        {
            double floor = RingCubes * VoxelPlanet.CubeEdge(L);
            if (!UseFrustumRings) return floor;
            double want = RingScale * (CameraWorld - centre).Length;
            if (want <= floor) return floor;
            double r0 = floor * Math.Pow(2, Math.Max(0, Math.Round(4 * Math.Log(want / floor, 2))) / 4);
            // round 38: never more than MaxRingCubes of the level's cubes. A view's ring is 50-130 cubes (the ladder ties the camera's
            // distance to the cube's size); only a camera pushed far out by the clearance rule (its line of sight through the body) asked
            // for more - round 37's self-test froze 23 s and then over 150 s in one frame on such rings. The coarser rings draw beyond.
            double cap = MaxRingCubes * VoxelPlanet.CubeEdge(L);
            if (r0 > cap) { RingClamps++; r0 = cap; }
            return r0;
        }
        /// Round 38: the largest ring 0 in its level's cubes, and how many times a view asked for more (diagnostics).
        public const int MaxRingCubes = 256;
        public int RingClamps { get; private set; }

        /// The camera's view as a test on world points (metres), widened by CullMarginDeg and by `pad` metres.
        private Func<double, double, double, bool> MakeVisible(double pad)
        {
            Pose(out var pos, out var target, out var upHint);
            var fwd = (target - pos).Normalized();
            var right = fwd.Cross(upHint).Normalized();
            var up = right.Cross(fwd).Normalized();
            double aspect = _cam.pixelRect.width / Math.Max(1.0, _cam.pixelRect.height);
            double halfV = _cam.fieldOfView * 0.5, halfH = Math.Atan(Math.Tan(halfV * Math.PI / 180.0) * aspect) * 180.0 / Math.PI;
            double tv = Math.Tan(Math.Min(89.0, halfV + CullMarginDeg) * Math.PI / 180.0), th = Math.Tan(Math.Min(89.0, halfH + CullMarginDeg) * Math.PI / 180.0);
            return (x, y, z) =>
            {
                double dx = x - pos.X, dy = y - pos.Y, dz = z - pos.Z;
                double zf = dx * fwd.X + dy * fwd.Y + dz * fwd.Z;
                if (zf < -pad) return false;
                double zz = Math.Max(zf, 0) + pad;
                return Math.Abs(dx * right.X + dy * right.Y + dz * right.Z) <= th * zz + pad && Math.Abs(dx * up.X + dy * up.Y + dz * up.Z) <= tv * zz + pad;
            };
        }

        /// The drawn occupancy of one level as a predicate (cached per rebuild).
        private Func<int, int, int, bool> SolidOf(int L)
        {
            if (!_solidOf.TryGetValue(L, out var f))
            {
                // memoised for the rebuild: each cube is asked for by up to 8 corners (bounded; cleared with the rebuild)
                var memo = new Dictionary<(int, int, int), bool>();
                f = (x, y, z) =>
                {
                    if (memo.TryGetValue((x, y, z), out bool b)) return b;
                    b = DrawnSolid(L, x, y, z);
                    if (memo.Count < 2_000_000) memo[(x, y, z)] = b;
                    return b;
                };
                _solidOf[L] = f;
            }
            return f;
        }

        /// Round 32: the lattice corners a ring's cube-local mesh may not move - within 4 of its cubes of a seam with another ring - so
        /// that across a seam both sides keep their box corners (the seam is then exactly round 30's, with the seam rule and skirts).
        private Func<int, int, int, bool> PinOf(int L)
        {
            if (_pinOf.TryGetValue(L, out var f)) return f;
            f = null;
            foreach (var r in _ringRadii)
            {
                if (r.level != L) continue;
                double sl = VoxelPlanet.CubeEdge(L), band = 4 * sl, rIn = r.rIn, rOut = r.rOut;
                var c = _windowCentre;
                f = (X, Y, Z) =>
                {
                    double dx = X * sl - c.X, dy = Y * sl - c.Y, dz = Z * sl - c.Z, d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    return Math.Abs(d - rOut) < band || (rIn > 0 && Math.Abs(d - rIn) < band);
                };
                break;
            }
            _pinOf[L] = f;
            return f;
        }

        /// Round 32: a grid hexagon is drawn only where every piece of it lies over a ring-0 cube that is drawn (culling leaves some out).
        private bool HexGroundDrawn(VoxelCellId id)
        {
            _outlinePieces.Clear();
            OutlinePieces(id, _outlinePieces);
            foreach (var q in _outlinePieces)
            {
                bool drawn = false;
                for (int du = -2; du <= 2 && !drawn; du++)
                {
                    VoxelViews.FromView(id.View, (int)Math.Floor(0.5 * (q.A0 + q.A1)), (int)Math.Floor(0.5 * (q.B0 + q.B1)), q.Top + du, out int x, out int y, out int z);
                    drawn = _fineDrawn.Contains((x, y, z));
                }
                if (!drawn) return false;
            }
            return true;
        }

        /// Round 32: whether level L is drawn as cube-local meshes now (the far rings; the whole-body view).
        public bool IsDeformedLevel(int L) => UseCubeLocal && (_drawnGlobal ? L == _drawnLevel : (L > _drawnLevel || (L == _drawnLevel && SmoothNearRing(L))) && L <= LastRingLevel);

        /// Round 37 (the owner: "an overall smoother surface even at the higher scales ... not like a collection of jagged cubes"): with the
        /// geography, the finest ring is shaped too (cube-local meshes, the surface-guided corners) from SmoothNearFromLevel up - the
        /// regional zooms, where the continents' steep staircases of cubes showed; finer levels (the walking scales and the start board)
        /// keep their boxes. Round 36's body (--r36-planet) keeps round 32's rule (the finest ring shaped only at the whole-world view).
        public const int SmoothNearFromLevel = 17;
        public bool SmoothNearRing(int L) => Planet != null && Planet.Geo != null && L >= SmoothNearFromLevel;

        /// Round 32, for the self-test: whether level-L cube (x, y, z) has a face in the drawn ground now.
        public bool DrawnCubeAt(int L, int x, int y, int z)
        {
            if (_drawnCubes == null)
            {
                _drawnCubes = new HashSet<(int, int, int, int)>();
                if (_auditFaces != null) foreach (var f in _auditFaces) _drawnCubes.Add((f.Level, f.X, f.Y, f.Z));
                if (_auditFacesCoarse != null) foreach (var f in _auditFacesCoarse) _drawnCubes.Add((f.Level, f.X, f.Y, f.Z));
            }
            return _drawnCubes.Contains((L, x, y, z));
        }

        public IReadOnlyList<(int level, double rIn, double rOut)> RingRadii => _ringRadii;
        /// Round 32, for the self-test: the faces drawn now (ring 0 or the whole body; or the rings beyond).
        public IReadOnlyList<VoxelFace> FacesNow(bool fine) => (fine ? _auditFaces : _auditFacesCoarse) ?? new List<VoxelFace>();
        public OVec WindowCentre => _windowCentre;
        public IEnumerable<MeshRenderer> FineRenderers { get { foreach (var r in _terrainFine.Values) yield return r; } }
        public IEnumerable<MeshRenderer> CoarseRenderers { get { foreach (var r in _terrainCoarse.Values) yield return r; } }
        /// The cube-local corner of a lattice point as the drawn mesh used it (or computed now), for the self-test's containment audit.
        public CubeLocal.Corner CornerOf(int L, int X, int Y, int Z) => CubeLocal.Get(_corners, L, SolidOf(L), PinOf(L), X, Y, Z);
        /// The cube-local surface over a view point (metres), for the self-test (false where it is not a cube-local level).
        public bool ShapedSurfaceAt(int L, VoxelView v, double A, double B, int uTop, out double U)
        {
            U = 0;
            return IsDeformedLevel(L) && CubeLocal.ColumnSurface(L, v, A, B, uTop, SolidOf(L), PinOf(L), out U, _corners);
        }

        /// How many rings the drawn level needs from here: ring j (level L + j, out to RingCubes of its cubes, from half that) while
        /// its inner edge is inside the camera's horizon, stopping once a ring would go round the whole body or past level 22.
        public int RingsNeeded(int L) => RingsNeeded(L, RingCubes * VoxelPlanet.CubeEdge(L));

        public int RingsNeeded(int L, double r0)
        {
            double horizon = HorizonMetres() + EyeToGround; // round 33: from where the camera stands (round 38 review: the free camera's eye)
            int rings = 0;
            for (int j = 0; ; j++)
            {
                int Lj = L + j;
                if (Lj > Planet.Top) break;
                double rOut = r0 * Math.Pow(2, j), rIn = j == 0 ? 0 : rOut / 2;
                if (rIn > horizon) break;
                rings++;
                if (rOut >= 2.2 * Planet.EqRadius || Lj >= VoxelZoom.MaxDrawnLevel + 2) break;
            }
            return rings;
        }

        private void Fill(Dictionary<int, MeshRenderer> set, string name, List<VoxelFace> faces, bool shaped = false)
        {
            var byStyle = new Dictionary<int, (List<float> p, List<float> n, List<int> t)>();
            var owners = new Dictionary<int, List<VoxelFace>>();
            foreach (var f in faces)
            {
                if (!byStyle.TryGetValue(f.Style, out var g)) { g = (new List<float>(), new List<float>(), new List<int>()); byStyle[f.Style] = g; owners[f.Style] = new List<VoxelFace>(); }
                owners[f.Style].Add(f); // round 32 adjudication: face i of this style owns its mesh's vertices 4i..4i+3 (both appenders add four)
                if (shaped) VoxelMesh.AppendDeformedFace(f, s_origin.X, s_origin.Y, s_origin.Z, SolidOf(f.Level), PinOf(f.Level), _corners, g.p, g.n, g.t);
                else VoxelMesh.AppendFace(f, s_origin.X, s_origin.Y, s_origin.Z, g.p, g.n, g.t);
            }
            foreach (var kv in set) kv.Value.enabled = false;
            foreach (var kv in byStyle)
            {
                if (!set.TryGetValue(kv.Key, out var mr))
                {
                    int family = kv.Key / 6, shade = (kv.Key / 2) % 3, parity = kv.Key % 2;
                    var b = FamilyColors[Math.Min(family, FamilyColors.Length - 1)];
                    float m = Shades[shade] * (parity == 0 ? 1f : 0.94f);
                    mr = MakeRenderer($"{name} style {kv.Key}", new Color(b.r * m, b.g * m, b.b * m));
                    set[kv.Key] = mr;
                }
                var (p, n, t) = kv.Value;
                var verts = new List<Vector3>(p.Count / 3);
                var norms = new List<Vector3>(p.Count / 3);
                for (int i = 0; i < p.Count; i += 3) { verts.Add(new Vector3(p[i], p[i + 1], p[i + 2])); norms.Add(new Vector3(n[i], n[i + 1], n[i + 2])); }
                SetMesh(mr, verts, norms, t);
                _faceOwners[mr] = owners[kv.Key];
                _rendererShaped[mr] = shaped;
                mr.enabled = true;
            }
        }

        /// Round 32 adjudication, for the self-test: the faces a terrain renderer's mesh was built from (face i owns vertices 4i..4i+3),
        /// and whether they were emitted as cube-local (shaped) faces.
        public IReadOnlyList<VoxelFace> FaceOwners(MeshRenderer mr) => _faceOwners.TryGetValue(mr, out var list) ? list : null;
        public bool RendererShaped(MeshRenderer mr) => _rendererShaped.TryGetValue(mr, out bool b) && b;
        /// The grid outline's mesh and the lit hex's (the overlays as drawn), and the grid's first vertex for each outlined hex.
        public Mesh OutlineMesh => _outlines != null ? _outlines.GetComponent<MeshFilter>().sharedMesh : null;
        public Mesh HoverLineMesh => _hoverLine != null ? _hoverLine.GetComponent<MeshFilter>().sharedMesh : null;
        public IReadOnlyList<int> OutlineHexStarts => _outlineHexStarts;

        // ------------------------------------------------------------------ pointing

        private void Hover(Vector2? pointer)
        {
            // Round 30: a miss clears everything (no stale target survives a frame).
            HoverHex = null; HoverCube = null; HoverFace = ""; HoverDir = -1; HoverChunk.Clear(); HoverTarget = null; HoverPick = VoxelPickResult.Miss; HoverOnRing = false;
            if (Settling) { RefreshHoverPlan(); return; } // round 31: nothing is picked or lit until the drawn level is the zoom's
            if (pointer.HasValue)
            {
                PointerRay(pointer.Value, out var o, out var rd);
                int k = DrawnLevel;
                double dx = rd.X, dy = rd.Y, dz = rd.Z;
                bool struck;
                BrickRayHit hit;
                double wx, wy, wz;
                if (Planet.Procedural)
                {
                    // the scaled body: a ray through the finest ring only (a level-0 march to the horizon would be millions of steps)
                    double reach = EyeToGround + (_drawnGlobal ? 2.5 * Planet.EqRadius : 2.5 * Math.Max(RingCubes * VoxelPlanet.CubeEdge(k), RingR0)); // round 38 review: from the eye
                    if (IsDeformedLevel(k))
                    {
                        // round 32: what is drawn is each cube's own mesh: the cube's box is the broad phase, its mesh the narrow one, so
                        // a ray through a bevelled-away corner goes on to the next cube (it never picks material that is not drawn)
                        double ht = 0; byte hd = 255; int hx = 0, hy = 0, hz = 0;
                        var solidK = SolidOf(k);
                        var pinK = PinOf(k);
                        struck = Planet.RaycastBounded(k, o.X, o.Y, o.Z, dx, dy, dz, reach, (x, y, z) =>
                        {
                            if (!CubeLocal.RayHitsCube(k, x, y, z, o.X, o.Y, o.Z, dx, dy, dz, solidK, pinK, out double tc, out byte fd, _corners)) return false;
                            ht = tc; hd = fd; hx = x; hy = y; hz = z;
                            return true;
                        }, out hit, out wx, out wy, out wz);
                        if (struck)
                        {
                            double sk = VoxelPlanet.CubeEdge(k);
                            VoxelMesh.Normal(hd, out int fnx, out int fny, out int fnz);
                            wx = o.X + dx * ht; wy = o.Y + dy * ht; wz = o.Z + dz * ht;
                            hit = new BrickRayHit(new BrickCube(hx, hy, hz), fnx, fny, fnz, ht / sk, wx / sk, wy / sk, wz / sk);
                        }
                    }
                    else struck = Planet.RaycastBounded(k, o.X, o.Y, o.Z, dx, dy, dz, reach, (x, y, z) => DrawnSolid(k, x, y, z), out hit, out wx, out wy, out wz);
                }
                else struck = VoxelPlanet.Raycast(k, o.X, o.Y, o.Z, dx, dy, dz, (x, y, z) => DrawnSolid(k, x, y, z), out hit, out wx, out wy, out wz);
                double tGround = struck ? Math.Sqrt((wx - o.X) * (wx - o.X) + (wy - o.Y) * (wy - o.Y) + (wz - o.Z) * (wz - o.Z)) : double.PositiveInfinity;
                (int x, int y, int z, int level)? coarseCube = null;
                VoxelFrameProbe.Mark(VoxelFrameProbe.PointerFar);
                if (!struck && Planet.Procedural)
                {
                    // past the finest ring: is there drawn ground (a coarser ring) under the pointer at all, or only sky?
                    int kc = Math.Min(Planet.Top, k + 4);
                    double far = EyeToGround + HorizonMetres() + 2.5 * RingCubes * VoxelPlanet.CubeEdge(k);
                    // round 33: the coarse cube holding the camera is not ground the pointer is over (the camera stands over the drawn
                    // fine ground). On the lens the board's floor lies 11 m into a level-4 cube, so at x1 the camera sat inside that
                    // cube's majority and every ray - the sky's too - read as far cubes.
                    double sc = VoxelPlanet.CubeEdge(kc);
                    int ocx = (int)Math.Floor(o.X / sc), ocy = (int)Math.Floor(o.Y / sc), ocz = (int)Math.Floor(o.Z / sc);
                    if (Planet.RaycastBounded(kc, o.X, o.Y, o.Z, dx, dy, dz, far, (x, y, z) => !(x == ocx && y == ocy && z == ocz) && Planet.Solid(kc, x, y, z), out var h2, out double cwx, out double cwy, out double cwz))
                    {
                        coarseCube = (h2.Cube.X, h2.Cube.Y, h2.Cube.Z, kc);
                        tGround = Math.Sqrt((cwx - o.X) * (cwx - o.X) + (cwy - o.Y) * (cwy - o.Y) + (cwz - o.Z) * (cwz - o.Z));
                    }
                }
                // round 33 adjudication: the Ring (the torus stand-in) is opaque and drawn in front of the ground it hides, so a ray that
                // meets it before any ground picks nothing behind it (b3 picked the hidden hex, and could order to it)
                if (Planet.Procedural && _torus != null && _torus.enabled && Planet.Astronomy != null &&
                    LedgeSky.RayHitsTorus(Planet.Astronomy.TorusCentreRadius, Planet.Astronomy.TorusTubeRadius, o, rd, tGround, out double _))
                {
                    HoverOnRing = true;
                    struck = false;
                    coarseCube = null;
                }
                if (coarseCube.HasValue) HoverCube = coarseCube;
                VoxelFrameProbe.Mark(VoxelFrameProbe.PointerPick);
                if (struck)
                {
                    var c = hit.Cube;
                    HoverCube = (c.X, c.Y, c.Z, k);
                    HoverFace = FaceName(hit.NormalX, hit.NormalY, hit.NormalZ);
                    HoverDir = hit.NormalX > 0 ? 0 : hit.NormalX < 0 ? 1 : hit.NormalY > 0 ? 2 : hit.NormalY < 0 ? 3 : hit.NormalZ > 0 ? 4 : hit.NormalZ < 0 ? 5 : -1;
                    if (Planet.Procedural ? InWindow(k, c.X, c.Y, c.Z) : (k >= 2 || InWindow(k, c.X, c.Y, c.Z)))
                    {
                        // THE pick (round 30, the owner's rule): the chunk whose cubes the ray hits, by the face it hits.
                        var pick = VoxelPick.Resolve(Planet, k, hit, wx, wy, wz);
                        HoverPick = pick;
                        if (pick.Chunk.HasValue && CellShown(pick.Chunk.Value))
                        {
                            HoverHex = pick.Chunk;
                            HoverChunk.AddRange(Planet.ChunkCubes(pick.Chunk.Value));
                            if (OrdersAllowed) HoverTarget = OrderTargetOf(pick.Chunk.Value);
                        }
                    }
                }
            }
            VoxelFrameProbe.Mark(VoxelFrameProbe.PointerPlan);
            RefreshHoverPlan();
        }

        /// The pointer is on drawn ground that cannot be picked here: coarser cubes beyond the near window (pilot) or the finest ring.
        public bool HoverIsFar => HoverCube.HasValue && (Planet.Procedural
            ? HoverCube.Value.level != DrawnLevel || !InWindow(DrawnLevel, HoverCube.Value.x, HoverCube.Value.y, HoverCube.Value.z)
            : HoverCube.Value.level < _zoom || (_zoom <= 1 && !InWindow(_zoom, HoverCube.Value.x, HoverCube.Value.y, HoverCube.Value.z)));

        /// The zooms that draw (and pick) cubes of level L: the pilot draws level k at x2^k; the scaled body a run of camera levels.
        public string ZoomsDrawing(int L)
        {
            int lo = -1, hi = -1;
            for (int k = 0; k <= Planet.Top; k++)
                if (VoxelZoom.DrawnLevel(Planet, k) == L) { if (lo < 0) lo = k; hi = k; }
            if (lo < 0) return VoxelLedger.ZoomName(L);
            return lo == hi ? VoxelLedger.ZoomName(lo) : $"{VoxelLedger.ZoomName(lo)} to {VoxelLedger.ZoomName(hi)}";
        }

        /// Round 31: what a click on a hex orders. Up to x64: the 1 m walk cell nearest its middle (round 24's walk). Above, on the
        /// scaled body: the hex itself when it is of the route level, else the route level's cell nearest its middle (x512 draws
        /// level 8 but routes over level 7, so one step never costs more than a turn there).
        public VoxelCellId? OrderTargetOf(VoxelCellId hex)
        {
            VoxelPlanet.FloorPoint(hex, out double hx, out double hy, out double hz);
            VoxelPlanet.FloorPoint(Walker.Position, out double wx, out double wy, out double wz);
            int R = VoxelRoute.RouteLevelFor(Planet, _zoom, Math.Sqrt((hx - wx) * (hx - wx) + (hy - wy) * (hy - wy) + (hz - wz) * (hz - wz)));
            if (R == 0) return Planet.WalkTargetOf(hex);
            if (hex.Level == R) return hex;
            VoxelPlanet.FloorPoint(hex, out double x, out double y, out double z);
            return Planet.NearestCellAt(R, x, y, z, 4.0 * VoxelPlanet.CubeEdge(Math.Max(R, hex.Level)));
        }

        public static string FaceName(int nx, int ny, int nz) =>
            ny > 0 ? "+Y (top) face" : ny < 0 ? "-Y (bottom) face" : nx > 0 ? "+X face" : nx < 0 ? "-X face" : nz > 0 ? "+Z face" : nz < 0 ? "-Z face" : "inside";

        /// The floor face of a hex: the face of its cubes its view looks at.
        public static string FloorFaceOf(VoxelCellId id)
        {
            VoxelViews.Up(id.View, out int x, out int y, out int z);
            return FaceName(x, y, z);
        }

        /// Round 31 (packet C: no freeze when hovering rapidly): a route preview is planned once the pointer has rested on the same
        /// target for HoverRestFrames frames; a sweep across the view plans nothing until it stops. A click plans at once.
        public const int HoverRestFrames = 2;
        private VoxelCellId? _restTarget;
        private int _restFrames;

        private void RefreshHoverPlan(bool force = false)
        {
            long stamp = Walker.TotalSpentDm * 1000003L + Walker.Turn * 7919L + (Walker.HasOrder ? 1 : 0) + _forecastTier * 31L + Walker.Steps * 131L +
                         (Walker.TravelMode ? Walker.TravelTurnSeconds * 8191L + Walker.BudgetDm * 524287L : 0L); // Lane 3: travel mode only
            if (!HoverTarget.HasValue || HoverTarget.Value == Walker.Position) { _hoverPlan = null; HoverStops = new List<VoxelTurnStop>(); _hoverPlanTarget = null; _restTarget = null; _restFrames = 0; _planJob = null; return; }
            if (_hoverPlanTarget == HoverTarget && _hoverPlanStamp == stamp) return;
            if (!force)
            {
                if (_restTarget != HoverTarget) { _restTarget = HoverTarget; _restFrames = 0; }
                if (++_restFrames < HoverRestFrames) { _hoverPlan = null; HoverStops = new List<VoxelTurnStop>(); _hoverPlanTarget = null; return; }
                if (_planner != null)
                {
                    // round 38: the preview's search on the planner thread; the frame goes on and the preview appears when it lands
                    if (_planJob == null || _planJob.To != HoverTarget.Value || _planJob.From != Walker.Position || _planJob.Stamp != stamp)
                    { _planJob = _planner.Submit(Walker.Position, HoverTarget.Value, stamp); _planAskedAt = VoxelFrameProbe.Now; }
                    if (!_planJob.Done) { _hoverPlan = null; HoverStops = new List<VoxelTurnStop>(); _hoverPlanTarget = null; return; }
                    var job = _planJob; _planJob = null;
                    if (job.Error == null && job.Result != null)
                    {
                        _hoverPlanTarget = HoverTarget;
                        _hoverPlanStamp = stamp;
                        _hoverPlan = job.Result;
                        LastPlanMs = job.Ms;
                        PeakPlanMs = Math.Max(PeakPlanMs, LastPlanMs);
                        PlansMade++;
                        HoverStops = _hoverPlan.Ok ? Walker.Forecast(_hoverPlan, VoxelLedger.TurnBudgetDm(_forecastTier), out _) : new List<VoxelTurnStop>();
                        RecordWait(PreviewWaitMs, VoxelFrameProbe.MsSince(_planAskedAt)); RecordWait(PreviewPlanMs, job.Ms);
                        return;
                    }
                    // a failed search on the planner thread: plan here as before
                }
            }
            _hoverPlanTarget = HoverTarget;
            _hoverPlanStamp = stamp;
            var planWatch = System.Diagnostics.Stopwatch.StartNew();
            _hoverPlan = Walker.Plan(HoverTarget.Value);
            LastPlanMs = planWatch.Elapsed.TotalMilliseconds;
            PeakPlanMs = Math.Max(PeakPlanMs, LastPlanMs);
            PlansMade++;
            HoverStops = _hoverPlan.Ok ? Walker.Forecast(_hoverPlan, VoxelLedger.TurnBudgetDm(_forecastTier), out _) : new List<VoxelTurnStop>();
            if (force) RecordWait(ClickPlanMs, LastPlanMs); // a click before its preview: planned here, in the click's frame
            else { RecordWait(PreviewWaitMs, LastPlanMs); RecordWait(PreviewPlanMs, LastPlanMs); } // the main-thread runs: in that frame
        }

        // ------------------------------------------------------------------ the unit's walk

        /// Round 31 (the owner: "the move speed ... so that they can move that distance in that time"): metres of walk shown per
        /// real second at a picture tier n, so that a whole turn of that tier (6 x 10^n m at 1 m/s of game time) plays in about
        /// TurnPlaySeconds. Round 34 B: the PICTURE's tier (VoxelPace.PictureTier), no longer the turn's (see VoxelPace).
        public static double PaceMetresPerSecond(int pictureTier) => VoxelPace.MetresPerWallSecond(pictureTier);

        /// The picture of a walk the walker has ALREADY made (its cells and their costs): each step shown for its metres at the
        /// picture's pace. Round 34 B: pictureTier is the presentation's (VoxelPace.PictureTier: the smaller of the turn's tier and the
        /// camera level's at the start), never the turn's tier as such; the step times are set here once, so a zoom during the walk
        /// changes neither its picture nor the unit's place.
        private void StartWalk(List<VoxelCellId> walked, List<int> costsDm, int pictureTier)
        {
            if (Walker != null && Walker.TravelMode) { StartTravelPicture(walked, costsDm, pictureTier); return; } // Lane 3: opt-in
            if (walked == null || walked.Count < 2) return;
            if (Animating) FinishWalkPicture();
            _walkCells.Clear();
            _walkCells.AddRange(walked);
            _walkDurations.Clear();
            double pace = PaceMetresPerSecond(pictureTier), metres = 0;
            for (int i = 0; i + 1 < walked.Count; i++)
            {
                double m = costsDm != null && i < costsDm.Count ? costsDm[i] / 10.0 : (P(walked[i + 1]) - P(walked[i])).Length;
                metres += m;
                _walkDurations.Add((float)Math.Max(1e-4, m / pace));
            }
            _walkIndex = 0;
            _walkStepStart = Time.unscaledTime;
            _walkStartedAt = Time.unscaledTime;
            _walkStartFrame = Time.frameCount;
            _walkMetres = metres;
            _walkPictureTier = pictureTier;
        }

        private void FinishWalkPicture()
        {
            if (_walkPoints.Count > 0) { FinishTravelPicture(); return; } // Lane 3: opt-in (empty with travel mode off)
            if (_walkCells.Count > 0) PlaceUnitAt(_walkCells[_walkCells.Count - 1], StepDirection(_walkCells.Count - 2));
            MarkerCell = _walkCells.Count > 0 ? _walkCells[_walkCells.Count - 1] : MarkerCell;
            if (_walkStepStart >= 0f && _walkCells.Count > 1)
            {
                LastWalkSeconds = Time.unscaledTime - _walkStartedAt;
                LastWalkFrames = Time.frameCount - _walkStartFrame;
                LastWalkMetres = _walkMetres;
                LastWalkPictureTier = _walkPictureTier;
                LastWalkSteps = _walkCells.Count - 1;
                WalksShown++;
            }
            _walkStepStart = -1f;
            _walkCells.Clear();
            _walkDurations.Clear();
        }

        /// Round 31, measured pace: the last walk picture's wall-clock seconds, frames, metres, steps and the tier its PICTURE played at
        /// (round 34 B: VoxelPace.PictureTier - the turn's own tier is Walker.TurnTier).
        public double LastWalkSeconds { get; private set; }
        public int LastWalkFrames { get; private set; }
        public double LastWalkMetres { get; private set; }
        public int LastWalkPictureTier { get; private set; } = -1;
        public int LastWalkSteps { get; private set; }
        public int WalksShown { get; private set; }
        private readonly List<float> _walkDurations = new List<float>();
        private float _walkStartedAt;
        private int _walkStartFrame;
        private double _walkMetres;
        private int _walkPictureTier;

        private OVec StepDirection(int i)
        {
            if (i < 0 || i + 1 >= _walkCells.Count) return new OVec(0, 0, 1);
            return P(_walkCells[i + 1]) - P(_walkCells[i]);
        }

        private static OVec P(VoxelCellId id) { VoxelPlanet.FloorPoint(id, out double x, out double y, out double z); return new OVec(x, y, z); }

        private void TickWalk()
        {
            if (!Animating) return;
            if (_walkPoints.Count > 0) { TickTravelPicture(); return; } // Lane 3: opt-in (empty with travel mode off)
            float now = Time.unscaledTime;
            while (_walkIndex < _walkCells.Count - 1 && _walkIndex < _walkDurations.Count && now - _walkStepStart >= _walkDurations[_walkIndex])
            {
                _walkStepStart += _walkDurations[_walkIndex];
                _walkIndex++;
            }
            if (_walkIndex >= _walkCells.Count - 1) { FinishWalkPicture(); return; }
            float t = Mathf.Clamp01((now - _walkStepStart) / _walkDurations[_walkIndex]);
            var a = P(_walkCells[_walkIndex]); var b = P(_walkCells[_walkIndex + 1]);
            var point = OVec.Lerp(a, b, t);
            if (Planet.Procedural)
            {
                // a long coarse step: the picture rides the body's surface, not the chord under it
                // (round 37 review: over raised land, the drawn lifted ground straight below)
                if (OnLiftedGround(DrawnLevel, point, out var ground)) { if ((ground - point).Length < 0.5 * (b - a).Length) point = ground; }
                else
                {
                    Planet.LocalUp(point.X, point.Y, point.Z, out double ux0, out double uy0, out double uz0, out double h0);
                    if (Math.Abs(h0) < 0.5 * (b - a).Length) point = point - new OVec(ux0, uy0, uz0) * h0;
                }
            }
            var up = UpAt(point);
            point = point + up * (Math.Sin(Math.PI * t) * 0.15 * Math.Min((b - a).Length, 2.4));
            MarkerCell = t < 0.5f ? _walkCells[_walkIndex] : _walkCells[_walkIndex + 1];
            PlaceUnit(point, up, b - a);
        }

        // ---- Lane 3, travel mode's picture (opt-in: only when the walker is in travel mode, VoxelWalker.UseTravelSeconds). The walk is
        //      drawn from where the unit is drawn now, through each cell it reached, to where it stopped - mid-step if the turn's time ran
        //      out there (VoxelWalker.TryTravelPoint). Presentation only: every point is the walker's; the pace is any walk's (VoxelPace).
        private readonly List<OVec> _walkPoints = new List<OVec>();

        private void StartTravelPicture(List<VoxelCellId> walked, List<int> costsDm, int pictureTier)
        {
            if (walked == null || walked.Count == 0) return;
            if (Animating) FinishWalkPicture();
            var s = Walker.LastTravelStep;
            _walkCells.Clear(); _walkPoints.Clear(); _walkDurations.Clear();
            double pace = PlaybackFromTurnLength ? VoxelPace.MetresPerWallSecondOfTurn(Walker.CurrentTurnSeconds) : PaceMetresPerSecond(pictureTier), metres = 0; // Lane 3: opt-in
            void Leg(OVec to, double m) { _walkPoints.Add(to); metres += m; _walkDurations.Add((float)Math.Max(1e-4, m / pace)); }
            _walkPoints.Add(UnitPoint);
            if (s == null || s.StartIntoDm == 0)
            {
                var p0 = P(walked[0]);
                if ((p0 - UnitPoint).Length > 1e-6) Leg(p0, (p0 - UnitPoint).Length); // a new order from mid-step: back to the cell last reached
            }
            for (int i = 1; i < walked.Count; i++) Leg(P(walked[i]), costsDm != null && i - 1 < costsDm.Count ? costsDm[i - 1] / 10.0 : (P(walked[i]) - _walkPoints[_walkPoints.Count - 1]).Length);
            if (s != null && s.PartialDm > 0 && Walker.TryTravelPoint(out double x, out double y, out double z)) Leg(new OVec(x, y, z), s.PartialDm / 10.0);
            if (_walkPoints.Count < 2) { _walkPoints.Clear(); _walkDurations.Clear(); return; }
            _walkIndex = 0;
            _walkStepStart = Time.unscaledTime;
            _walkStartedAt = Time.unscaledTime;
            _walkStartFrame = Time.frameCount;
            _walkMetres = metres;
            _walkPictureTier = pictureTier;
            _walkPace = pace;
            _walkPlannedSeconds = 0;
            foreach (float d in _walkDurations) _walkPlannedSeconds += d;
        }

        /// Lane 3: the pace the last travel picture played at (metres shown per wall-clock second) and the wall-clock time it was planned
        /// to take (the sum of its legs, fixed when it started: a zoom or a retime during it changes neither).
        public double LastWalkPace { get; private set; }
        public double LastWalkPlannedSeconds { get; private set; }
        private double _walkPace, _walkPlannedSeconds;

        private void TickTravelPicture()
        {
            float now = Time.unscaledTime;
            while (_walkIndex < _walkPoints.Count - 1 && _walkIndex < _walkDurations.Count && now - _walkStepStart >= _walkDurations[_walkIndex])
            {
                _walkStepStart += _walkDurations[_walkIndex];
                _walkIndex++;
            }
            if (_walkIndex >= _walkPoints.Count - 1) { FinishWalkPicture(); return; }
            float t = Mathf.Clamp01((now - _walkStepStart) / _walkDurations[_walkIndex]);
            var a = _walkPoints[_walkIndex]; var b = _walkPoints[_walkIndex + 1];
            var point = OVec.Lerp(a, b, t);
            if (Planet.Procedural)
            {
                if (OnLiftedGround(DrawnLevel, point, out var ground)) { if ((ground - point).Length < 0.5 * (b - a).Length) point = ground; }
                else
                {
                    Planet.LocalUp(point.X, point.Y, point.Z, out double ux0, out double uy0, out double uz0, out double h0);
                    if (Math.Abs(h0) < 0.5 * (b - a).Length) point = point - new OVec(ux0, uy0, uz0) * h0;
                }
            }
            var up = UpAt(point);
            point = point + up * (Math.Sin(Math.PI * t) * 0.15 * Math.Min((b - a).Length, 2.4));
            MarkerCell = Walker.Position;
            PlaceUnit(point, up, b - a);
        }

        private void FinishTravelPicture()
        {
            var end = _walkPoints[_walkPoints.Count - 1];
            PlaceUnit(end, UpAt(end), _walkPoints.Count > 1 ? end - _walkPoints[_walkPoints.Count - 2] : new OVec(0, 0, 1));
            MarkerCell = Walker.Position;
            if (_walkStepStart >= 0f && _walkPoints.Count > 1)
            {
                LastWalkSeconds = Time.unscaledTime - _walkStartedAt;
                LastWalkFrames = Time.frameCount - _walkStartFrame;
                LastWalkMetres = _walkMetres;
                LastWalkPictureTier = _walkPictureTier;
                LastWalkPace = _walkPace;
                LastWalkPlannedSeconds = _walkPlannedSeconds;
                LastWalkSteps = _walkPoints.Count - 1;
                WalksShown++;
            }
            _walkStepStart = -1f;
            _walkPoints.Clear();
            _walkDurations.Clear();
            _walkCells.Clear();
        }

        /// Round 31: a point placed on the top of the DISPLAYED terrain under it (the scaled body draws level-L cubes; a walk cell's
        /// true floor can sit inside a coarse cube, or above its top). Round 31 adjudication (a reviewer's blocker): placed on that top
        /// in BOTH directions - b2 only raised it, so at k = 23 the unit was drawn 63,958 m above the face it stood on. The pilot
        /// draws its own levels as before (unchanged).
        public OVec DisplayPoint(OVec p)
        {
            if (Planet == null || !Planet.Procedural) return p;
            int L = DrawnLevel;
            if (L == 0) return p;
            double s = VoxelPlanet.CubeEdge(L);
            var v = Planet.NormalViewOf(p.X, p.Y, p.Z);
            VoxelViews.PointToView(v, p.X, p.Y, p.Z, out double A, out double B, out double U);
            int top = Planet.ColumnTopNear(L, v, (int)Math.Floor(A / s), (int)Math.Floor(B / s), (int)Math.Floor(U / s), 4);
            if (top == int.MinValue) return p;
            if (ShapedSurfaceAt(L, v, A, B, top, out double Ud))
            {
                VoxelViews.PointFromView(v, A, B, Ud, out double sx, out double sy, out double sz); // round 32: on the cube-local mesh
                return new OVec(sx, sy, sz);
            }
            VoxelViews.PointFromView(v, A, B, (top + 1) * s, out double x, out double y, out double z);
            return new OVec(x, y, z);
        }

        private void PlaceUnitAt(VoxelCellId id, OVec facing)
        {
            var p = P(id);
            PlaceUnit(p, UpAt(p), facing);
            MarkerCell = id;
        }

        private void PlaceUnit(OVec point, OVec up, OVec facing)
        {
            var f = facing - up * facing.Dot(up);
            if (f.Length < 1e-9) f = new OVec(0, 0, 1) - up * up.Z;
            if (f.Length < 1e-9) f = new OVec(1, 0, 0) - up * up.X;
            f = f.Normalized();
            UnitPoint = point; UnitUp = up; _unitForward = f;
            _unit.SetPositionAndRotation(V(DisplayPoint(point)), Quaternion.LookRotation(Dv(f), Dv(up)));
        }

        // ------------------------------------------------------------------ overlays

        private void Redraw()
        {
            DrawOutlines();
            float w = 0.10f * LineScale;
            // Round 31 (the owner: "I still want the hexes to be what's highlighted and for that to be the indicator ... we don't
            // have to see the cube or the chunk selection"): the PICK is unchanged (the cube the ray hits decides the chunk), but
            // the indicator is that chunk's hex, laid on the terrain's steps (the core's column-split pieces) and drawn bold. The
            // chunk's cube wires and the white hit-face square are diagnostics, off unless DebugPickWires. A pin (a selection made
            // above the order cap) is drawn only at its own level.
            {
                var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
                bool pinHere = !HoverHex.HasValue && PinnedHex.HasValue && PinnedHex.Value.Level == DrawnLevel;
                PinnedHexDrawn = pinHere;
                var hex = HoverHex ?? (pinHere ? PinnedHex : null);
                _partsOverAir = 0;
                if (hex.HasValue) AddHexOutline(v, n, t, hex.Value, (float)(0.16 * VoxelPlanet.CubeEdge(hex.Value.Level) + 0.05), LitLiftCubes);
                LitPartsOverAir = _partsOverAir;
                SetMesh(_hoverLine, v, n, t);
                HoverMeshVertices = v.Count;
                var cv = new List<Vector3>(); var cn = new List<Vector3>(); var ct = new List<int>();
                var cubes = HoverHex.HasValue ? HoverChunk : pinHere ? Planet.ChunkCubes(PinnedHex.Value) : null;
                int level = hex?.Level ?? 0;
                if (DebugPickWires && cubes != null) foreach (var q in cubes) AddCubeEdges(cv, cn, ct, level, q.x, q.y, q.z, (float)(0.06 * VoxelPlanet.CubeEdge(level) + 0.03));
                SetMesh(_chunkBoxes, cv, cn, ct);
                ChunkMeshVertices = cv.Count;
                var fv = new List<Vector3>(); var fn = new List<Vector3>(); var ft = new List<int>();
                HitFaceDrawn = DebugPickWires && HoverHex.HasValue && HoverPick.Hit;
                if (HitFaceDrawn) AddFaceSquare(fv, fn, ft, HoverPick.Level, HoverPick.X, HoverPick.Y, HoverPick.Z, HoverPick.NX, HoverPick.NY, HoverPick.NZ);
                SetMesh(_hitFace, fv, fn, ft);
            }
            // the route preview (white this turn, red later) and the committed order (teal)
            {
                var v1 = new List<Vector3>(); var n1 = new List<Vector3>(); var t1 = new List<int>();
                var v2 = new List<Vector3>(); var n2 = new List<Vector3>(); var t2 = new List<int>();
                var labels = new List<(OVec at, string text, Color color)>();
                bool sameTrip = Walker.TravelMode && Walker.HasOrder && _hoverPlan != null && _hoverPlan.Ok && _hoverPlan.Path.Count > 0 &&
                                _hoverPlan.Path[_hoverPlan.Path.Count - 1] == Walker.Destination; // Lane 3: travel mode only
                if (_hoverPlan != null && _hoverPlan.Ok && !Animating && HoverStops.Count > 0 && !sameTrip)
                {
                    int split = HoverStops[0].PathIndex;
                    if (HoverStops.Count == 1) split = _hoverPlan.Path.Count - 1;
                    AddPath(v1, n1, t1, _hoverPlan.Path, 0, split, w);
                    AddPath(v2, n2, t2, _hoverPlan.Path, split, _hoverPlan.Path.Count - 1, w);
                    foreach (var s in HoverStops) labels.Add((StopPoint(s, _hoverPlan.Path), s.Turn.ToString(CultureInfo.InvariantCulture), s.Turn == 1 ? new Color(0.15f, 0.15f, 0.15f, 0.9f) : new Color(0.55f, 0.05f, 0.05f, 0.92f)));
                }
                SetMesh(_routeNow, v1, n1, t1);
                SetMesh(_routeLater, v2, n2, t2);
                var v3 = new List<Vector3>(); var n3 = new List<Vector3>(); var t3 = new List<int>();
                OrderStops = new List<VoxelTurnStop>();
                if (Walker.HasOrder)
                {
                    var path = new List<VoxelCellId> { Walker.Position };
                    path.AddRange(Walker.Order);
                    AddPath(v3, n3, t3, path, 0, path.Count - 1, w * 0.8f);
                    OrderStops = Walker.OrderForecast(VoxelLedger.TurnBudgetDm(_forecastTier), out _);
                    foreach (var s in OrderStops) labels.Add((StopPoint(s, path), s.Turn.ToString(CultureInfo.InvariantCulture), new Color(0.0f, 0.40f, 0.44f, 0.92f)));
                }
                SetMesh(_orderLine, v3, n3, t3);
                OrderLineVertices = v3.Count;
                ShowLabels(labels);
            }
        }

        /// Round 38: one hex's outline geometry, kept for the committed ground it was built on (DrawOutlines reuses it while the view
        /// pans, and builds only the hexes new to the view - at most OutlineBudgetMs of them a frame when the terrain builds off the main
        /// thread; the outline drawn now stays until the new one is whole).
        private sealed class HexGeom { public bool Shown, Seam; public int PartsOverAir; public Vector3[] V, N; public int[] T; }
        private readonly Dictionary<VoxelCellId, HexGeom> _hexGeoms = new Dictionary<VoxelCellId, HexGeom>();
        private string _hexGeomStamp = "";
        public const double OutlineBudgetMs = 4.0;
        public int OutlineHexesPending { get; private set; }
        /// Round 38 review: hexes whose kept geometry was missing at the grid's assembly (built there instead; 0 expected - b4's defect).
        public int OutlineGeomMisses { get; private set; }

        /// Round 38: the grid's build in progress - the views and columns still to enumerate (FloorsOf on a level not yet cached was most
        /// of round 38 b1's remaining long frames) and the hexes still to shape; resumed each frame within OutlineBudgetMs.
        private sealed class OutlineJob
        {
            public string Key; public bool Whole; public OVec Focus; public int K; public double S; public float Width;
            public int View = -1, C, R, C0, R0, Span, Geom;
            public bool Enumerated;
            public readonly List<VoxelCellId> Ids = new List<VoxelCellId>();
        }
        private OutlineJob _outlineJob;

        private void DrawOutlines()
        {
            int k = DrawnLevel;
            // round 38 review: while the new level's ground is still building on the worker the grid drawn stays the committed ground's
            // (hexes of the new level over the old level's rings were work for nothing, and nothing is picked while settling)
            if (Planet.Procedural && !SyncTerrain && _drawnLevel != k) return;
            double s = VoxelPlanet.CubeEdge(k);
            // the whole body's hexes (the pilot from x32; the scaled body once it is drawn whole), else those round the focus
            bool whole = Planet.Procedural ? _drawnGlobal : k >= OrbitLevel;
            double cell = 4.0 * s;
            var focus = GroundAnchor; // round 38 C: with the free camera, the ground under its pivot
            string key = whole ? $"{k}|{_drawnCut}|whole|{OriginShifts}|{VoxelPlanet.LegacyB6Overlay}|{ModeKey()}" : $"{k}|{_drawnCut}|{ModeKey()}|{RingR0}|{Math.Round(focus.X / cell)}|{Math.Round(focus.Y / cell)}|{Math.Round(focus.Z / cell)}|{OriginShifts}|{Math.Round(_windowCentre.X / cell)}|{Math.Round(_windowCentre.Z / cell)}|{VoxelPlanet.LegacyB6Overlay}";
            if (key == _outlineKey) { _outlineJob = null; OutlineHexesPending = 0; return; }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string stamp = $"{TerrainCommits}|{_drawnCut}|{ModeKey()}|{OriginShifts}|{VoxelPlanet.LegacyB6Overlay}|{k}|{_drawnGlobal}|{RingsCulled}";
            // round 38 review (BLK-1 of both reviews): a new committed ground (or cut, origin, mode) clears the kept geometry AND restarts the
            // build in progress. b4 cleared the geometry but resumed a job of the same key past hexes whose geometry was gone: a
            // KeyNotFoundException at the assembly (5 in b4's rendered perf run), with the key already marked drawn - the grid left stale.
            if (stamp != _hexGeomStamp) { _hexGeoms.Clear(); _hexGeomStamp = stamp; _outlineJob = null; }
            if (_outlineJob == null || _outlineJob.Key != key)
                _outlineJob = new OutlineJob { Key = key, Whole = whole, Focus = focus, K = k, S = s, Width = (float)(0.06 * s) };
            var job = _outlineJob;
            bool budgeted = Planet.Procedural && !SyncTerrain;
            // the hexes to outline, in round 37's order (the cheap tests here; whether the view drew the ground under one is in its geometry)
            while (!job.Enumerated)
            {
                if (budgeted && watch.Elapsed.TotalMilliseconds > OutlineBudgetMs) { OutlineHexesPending = 1 + job.Ids.Count - job.Geom; return; }
                if (job.View < 0 || job.R > job.R0 + job.Span)
                {
                    if (job.View >= 0) { job.C++; job.R = job.R0 - job.Span; }
                    if (job.View < 0 || job.C > job.C0 + job.Span)
                    {
                        // the next view
                        job.View++;
                        if (job.View >= VoxelViews.All.Length) { job.Enumerated = true; break; }
                        var view = VoxelViews.All[job.View];
                        VoxelViews.PointToView(view, job.Focus.X, job.Focus.Y, job.Focus.Z, out double A, out double B, out double U);
                        if (job.Whole) { job.C0 = 0; job.R0 = 0; job.Span = (Planet.Procedural ? (int)Math.Ceiling(Planet.EqRadius / job.S) + 2 : VoxelPlanet.Offset(job.K)) / 2 + 2; }
                        else
                        {
                            if (Planet.Procedural ? U < -OutlineColumns * 2 * job.S : U < -VoxelPlanet.Radius * 0.2) { job.C = int.MaxValue - 1; job.C0 = 0; job.Span = 0; job.R = 1; job.R0 = 0; continue; }
                            VoxelViews.ColumnOf((int)Math.Floor(A / job.S), (int)Math.Floor(B / job.S), out job.C0, out job.R0);
                            job.Span = OutlineColumns;
                        }
                        job.C = job.C0 - job.Span; job.R = job.R0 - job.Span;
                    }
                    continue;
                }
                var v = VoxelViews.All[job.View];
                foreach (int f in Planet.FloorsOf(job.K, v, job.C, job.R))
                {
                    var id = new VoxelCellId(job.K, v, job.C, job.R, f);
                    if (!CellShown(id)) continue;
                    if (!job.Whole && (P(id) - job.Focus).Length > OutlineColumns * 2 * job.S) continue;
                    // round 31: never over a coarser ring's cubes (b6 drew outlines up to 12 cubes past the finest ring after a pan)
                    if (Planet.Procedural && !job.Whole && !VoxelPlanet.LegacyB6Overlay && !Planet.HexInRing(id, _windowCentre.X, _windowCentre.Y, _windowCentre.Z, RingR0 > 0 ? RingR0 / job.S : RingCubes)) continue;
                    if (!Planet.Procedural && job.K <= 1 && !InWindowPoint(id)) continue;
                    job.Ids.Add(id);
                }
                job.R++;
            }
            while (job.Geom < job.Ids.Count)
            {
                var id = job.Ids[job.Geom];
                if (!_hexGeoms.ContainsKey(id))
                {
                    if (budgeted && watch.Elapsed.TotalMilliseconds > OutlineBudgetMs) { OutlineHexesPending = job.Ids.Count - job.Geom; return; }
                    _hexGeoms[id] = BuildHexGeom(id, job.Whole, job.Width);
                }
                job.Geom++;
            }
            OutlineHexesPending = 0;
            _outlinedIds.Clear();
            _outlineHexStarts.Clear();
            int parts = 0;
            var vv = new List<Vector3>(); var nn = new List<Vector3>(); var tt0 = new List<int>();
            var sv = new List<Vector3>(); var sn = new List<Vector3>(); var st = new List<int>();
            int count = 0, seams = 0;
            foreach (var id in job.Ids)
            {
                if (!_hexGeoms.TryGetValue(id, out var g)) { g = BuildHexGeom(id, job.Whole, job.Width); _hexGeoms[id] = g; OutlineGeomMisses++; } // never expected
                if (!g.Shown) continue; // round 32: not over ground the view culled
                _outlinedIds.Add(id);
                _outlineHexStarts.Add(g.Seam ? -1 : vv.Count); // round 32 adjudication: where this hex's strips start (-1: in the seam mesh)
                var (tv, tn, tt) = g.Seam ? (sv, sn, st) : (vv, nn, tt0);
                int baseIndex = tv.Count;
                tv.AddRange(g.V); tn.AddRange(g.N);
                foreach (int i in g.T) tt.Add(baseIndex + i);
                parts += g.PartsOverAir;
                if (g.Seam) seams++;
                count++;
            }
            _partsOverAir = parts;
            SetMesh(_outlines, vv, nn, tt0);
            SetMesh(_seamOutlines, sv, sn, st);
            OutlinedHexes = count;
            OutlinedSeamHexes = seams;
            OutlinePartsOverAir = _partsOverAir;
            LastOutlineMs = watch.Elapsed.TotalMilliseconds;
            // round 38 review: marked drawn only once the grid is (b4 marked it before the assembly)
            _outlineKey = key;
            _outlineJob = null;
        }

        private HexGeom BuildHexGeom(VoxelCellId id, bool whole, float width)
        {
            var g = new HexGeom { Shown = !(Planet.Procedural && !whole && RingsCulled && !HexGroundDrawn(id)) };
            if (!g.Shown) return g;
            g.Seam = id.Level == 0 && Planet.OnSeam(id);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            int before = _partsOverAir;
            if (g.Seam) AddHexOutline(v, n, t, id, width * 1.3f, 0.03f);
            else AddHexOutline(v, n, t, id, width, GridLiftCubes);
            g.PartsOverAir = _partsOverAir - before;
            _partsOverAir = before;
            g.V = v.ToArray(); g.N = n.ToArray(); g.T = t.ToArray();
            return g;
        }

        private readonly List<VoxelOutlinePiece> _outlinePieces = new List<VoxelOutlinePiece>();
        private readonly List<VoxelCellId> _outlinedIds = new List<VoxelCellId>();
        private List<VoxelFace> _auditFaces, _auditFacesCoarse;
        private Dictionary<(int level, int dir, int a, int b), List<int>> _auditTops;
        private List<int> _auditLevels;

        /// The pieces a hex outline is drawn from: the core's column-split pieces, or (evidence switch) b6's rule exactly.
        public void OutlinePieces(VoxelCellId id, List<VoxelOutlinePiece> pieces)
        {
            if (!VoxelPlanet.LegacyB6Overlay)
            {
                // the cutaway is a view: what it hides is air for the outline too, as it is for the drawn ground (round 31, b1 found
                // the road's hex floating a cube where the cutaway had removed a column's top)
                int level = id.Level;
                Planet.HexOutlinePieces(id, pieces, DrawnCut == BrickWalkPicking.NoCut ? null : (Func<int, int, int, bool>)((x, y, z) => Hidden(level, x, y, z)));
                return;
            }
            VoxelViews.FootprintCentre(id.Column, id.Row, out int ac, out int bc);
            double[] da = VoxelViews.HexCornerA, db = VoxelViews.HexCornerB;
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                if (id.Level == 0) { pieces.Add(new VoxelOutlinePiece(ac + da[i], bc + db[i], ac + da[j], bc + db[j], id.Floor - 1)); continue; }
                for (int p = 0; p < 6; p++)
                {
                    double t0 = p / 6.0, t1 = (p + 1) / 6.0, tm = (t0 + t1) / 2;
                    double am = ac + da[i] + (da[j] - da[i]) * tm, bm = bc + db[i] + (db[j] - db[i]) * tm;
                    int top = Planet.ColumnTop(id.Level, id.View, (int)Math.Floor(am), (int)Math.Floor(bm), id.Floor - 6, id.Floor + 2);
                    if (top == int.MinValue) continue;
                    pieces.Add(new VoxelOutlinePiece(ac + da[i] + (da[j] - da[i]) * t0, bc + db[i] + (db[j] - db[i]) * t0, ac + da[i] + (da[j] - da[i]) * t1, bc + db[i] + (db[j] - db[i]) * t1, top));
                }
            }
        }

        private void EnsureAuditTops()
        {
            if (_auditTops != null || _auditFaces == null) return;
            _auditTops = new Dictionary<(int, int, int, int), List<int>>();
            _auditLevels = new List<int>();
            foreach (var list in new[] { _auditFaces, _auditFacesCoarse })
                foreach (var f in list)
                {
                    if (!_auditLevels.Contains(f.Level)) _auditLevels.Add(f.Level);
                    foreach (var vw in VoxelViews.All)
                    {
                        VoxelViews.Up(vw, out int ux, out int uy, out int uz);
                        if (f.Dir != DirIndex(ux, uy, uz)) continue;
                        VoxelViews.ToView(vw, f.X, f.Y, f.Z, out int a, out int b, out int u);
                        var key = (f.Level, (int)f.Dir, a, b);
                        if (!_auditTops.TryGetValue(key, out var us)) _auditTops[key] = us = new List<int>(1);
                        us.Add(u);
                    }
                }
        }

        private static int DirIndex(int ux, int uy, int uz) => ux > 0 ? 0 : ux < 0 ? 1 : uy > 0 ? 2 : uy < 0 ? 3 : uz > 0 ? 4 : 5;

        /// Round 31, for the self-test's overlay audit: every up-facing face of the terrain DRAWN NOW under a point (A, B) of a
        /// view (any drawn level), as the height of its top in metres along the view's up, lowest first; none where nothing
        /// up-facing is drawn there. (A road's top under a bridge deck is one of them, the deck's another.)
        public void DrawnTopsAt(VoxelView view, double A, double B, List<double> into)
        {
            into.Clear();
            if (Planet == null || !Planet.Procedural || _auditFaces == null) return;
            EnsureAuditTops();
            VoxelViews.Up(view, out int ux, out int uy, out int uz);
            int dir = DirIndex(ux, uy, uz);
            foreach (int L in _auditLevels)
            {
                double sl = VoxelPlanet.CubeEdge(L);
                if (_auditTops.TryGetValue((L, dir, (int)Math.Floor(A / sl), (int)Math.Floor(B / sl)), out var us))
                {
                    if (IsDeformedLevel(L))
                    {
                        int topU = int.MinValue;
                        foreach (int u in us) topU = Math.Max(topU, u);
                        if (ShapedSurfaceAt(L, view, A, B, topU, out double Us)) { into.Add(Us); continue; } // round 32: the shaped surface
                    }
                    foreach (int u in us) into.Add((u + 1) * sl);
                }
            }
            into.Sort();
        }

        /// Round 31: the hexes the grid outline drew last (the overlay audit's sample set).
        public IReadOnlyList<VoxelCellId> OutlinedIds => _outlinedIds;

        /// Round 31: rebuild the terrain and the outlines now (the self-test's matched before/after frames of the overlay fix).
        public void ForceRedraw(bool keepWindow = false) { _forceTerrain = true; _keepWindow = keepWindow; _outlineKey = ""; }
        private bool _keepWindow;

        private bool InWindowPoint(VoxelCellId id)
        {
            VoxelPlanet.FloorPoint(id, out double x, out double y, out double z);
            double s = VoxelPlanet.CubeEdge(id.Level);
            return InWindow(id.Level, (int)Math.Floor(x / s), (int)Math.Floor(y / s - 0.5), (int)Math.Floor(z / s));
        }

        /// The hexagon of a hex on its floor face (round 24's stretched hexagon: corners (0, +-4/3), (+-1, +-2/3) cubes of its level
        /// around the footprint centre, in its view's (a, b)), lifted off the face along the view's up.
        public static List<OVec> HexCorners(VoxelCellId id, double lift)
        {
            double s = VoxelPlanet.CubeEdge(id.Level);
            VoxelViews.FootprintCentre(id.Column, id.Row, out int ac, out int bc);
            double[] da = VoxelViews.HexCornerA, db = VoxelViews.HexCornerB; // the one table (the HUD's hex guide uses it too)
            var list = new List<OVec>(6);
            for (int i = 0; i < 6; i++)
            {
                VoxelViews.PointFromView(id.View, (ac + da[i]) * s, (bc + db[i]) * s, id.Floor * s + lift, out double x, out double y, out double z);
                list.Add(new OVec(x, y, z));
            }
            return list;
        }

        /// A hex's outline. At x1 (level footprints) flat on its floor, as round 24 draws it. From x2 out it is laid onto the cubes
        /// under it: each edge in short pieces, each piece on the top of the column of cubes beneath it (a coarse footprint's four
        /// columns can stand at different heights), so the outline never floats over lower cubes or cuts into higher ones.
        private void AddHexOutline(List<Vector3> v, List<Vector3> n, List<int> t, VoxelCellId id, float width, float lift)
        {
            // Round 31: one piece per cube column under the hexagon, on that column's own exposed top (the core's
            // HexOutlinePieces), so the outline follows the terrain's steps; with the evidence switch (VoxelPlanet.LegacyB6Overlay)
            // b6's pieces exactly (six per edge at the top under each midpoint, or flat on the floor at level 0).
            double s = VoxelPlanet.CubeEdge(id.Level);
            VoxelViews.Up(id.View, out int ux, out int uy, out int uz);
            var normal = new OVec(ux, uy, uz);
            _outlinePieces.Clear();
            OutlinePieces(id, _outlinePieces);
            bool shaped = IsDeformedLevel(id.Level);
            foreach (var q in _outlinePieces)
            {
                double u = (q.Top + 1) * s + lift * s + 0.01;
                if (!shaped)
                {
                    VoxelViews.PointFromView(id.View, q.A0 * s, q.B0 * s, u, out double x0, out double y0, out double z0);
                    VoxelViews.PointFromView(id.View, q.A1 * s, q.B1 * s, u, out double x1, out double y1, out double z1);
                    AddStrip(v, n, t, new OVec(x0, y0, z0), new OVec(x1, y1, z1), width, normal);
                    continue;
                }
                // round 32: on a cube-local mesh the piece lies on the triangles its column emits (round 32 adjudication: b3 joined
                // three samples a piece with straight lines, 20 km above and 25 km into the shaped ground at k = 24)
                if (LegacyThreeSampleOutline)
                {
                    // evidence only (the self-test's red control): b3's rule exactly - the piece's ends and middle on the shaped surface
                    OVec prev = default;
                    for (int i = 0; i <= 2; i++)
                    {
                        double tt = i / 2.0, tq = i == 0 ? 1e-6 : i == 2 ? 1 - 1e-6 : 0.5;
                        double Aq = (q.A0 + (q.A1 - q.A0) * tq) * s, Bq = (q.B0 + (q.B1 - q.B0) * tq) * s;
                        double U = ShapedSurfaceAt(id.Level, id.View, Aq, Bq, q.Top, out double Us) ? Us : (q.Top + 1) * s;
                        VoxelViews.PointFromView(id.View, (q.A0 + (q.A1 - q.A0) * tt) * s, (q.B0 + (q.B1 - q.B0) * tt) * s, U + lift * s + 0.01, out double px, out double py, out double pz);
                        var pt = new OVec(px, py, pz);
                        if (i > 0) AddStrip(v, n, t, prev, pt, width, normal);
                        prev = pt;
                    }
                    continue;
                }
                AddShapedPiece(v, n, t, id, q, s, width, lift, normal);
            }
        }

        /// Round 32 adjudication (a reviewer's blocker): one outline piece laid on the triangles its column's cube-local mesh EMITS. The
        /// piece is cut wherever it crosses a triangle's edge seen from above, so each part lies over ONE triangle - the highest whose
        /// footprint holds it, the one a ray from above meets first (as ColumnSurface finds it) - and is drawn on that triangle's
        /// plane at the intended lift, tilted with it (so its sides lie on the plane as well). Parts over coplanar triangles are
        /// drawn as one. A part over no triangle keeps the cube's flat top (round 31's piece).
        private void AddShapedPiece(List<Vector3> v, List<Vector3> n, List<int> t, VoxelCellId id, VoxelOutlinePiece q, double s, float width, float lift, OVec up)
        {
            double A0 = q.A0 * s, B0 = q.B0 * s, dA = (q.A1 - q.A0) * s, dB = (q.B1 - q.B0) * s;
            var tris = ColumnTris(id.Level, id.View, (int)Math.Floor(0.5 * (q.A0 + q.A1)), (int)Math.Floor(0.5 * (q.B0 + q.B1)), q.Top);
            var cuts = _pieceCuts;
            cuts.Clear(); cuts.Add(0.0); cuts.Add(1.0);
            double dLen = Math.Abs(dA) + Math.Abs(dB);
            for (int i = 0; i < tris.Length; i += 9)
                for (int e = 0; e < 3; e++)
                {
                    int p = i + 3 * e, r = i + 3 * ((e + 1) % 3);
                    double eA = tris[r] - tris[p], eB = tris[r + 1] - tris[p + 1];
                    double den = dA * eB - dB * eA;
                    if (Math.Abs(den) <= 1e-12 * dLen * (Math.Abs(eA) + Math.Abs(eB))) continue; // parallel to the piece, or a point from above
                    double wA = tris[p] - A0, wB = tris[p + 1] - B0;
                    double tc = (wA * eB - wB * eA) / den, ue = (wA * dB - wB * dA) / den;
                    if (tc > 1e-9 && tc < 1 - 1e-9 && ue >= -1e-9 && ue <= 1 + 1e-9) cuts.Add(tc);
                }
            cuts.Sort();
            double lifted = lift * s + 0.01;
            int runTri = -2;
            double runT0 = 0;
            for (int c = 0; c + 1 < cuts.Count; c++)
            {
                double t0 = cuts[c], t1 = cuts[c + 1];
                if (t1 - t0 < 1e-9) continue;
                double tm = 0.5 * (t0 + t1);
                int best = TopTriangle(tris, A0 + dA * tm, B0 + dB * tm);
                if (runTri == -2) { runTri = best; runT0 = t0; continue; }
                if (best == runTri || SamePlane(tris, best, runTri, A0 + dA * runT0, B0 + dB * runT0, A0 + dA * t1, B0 + dB * t1, s)) continue;
                EmitPart(v, n, t, id, q, tris, runTri, s, A0 + dA * runT0, B0 + dB * runT0, A0 + dA * t0, B0 + dB * t0, width, lifted, up);
                runTri = best; runT0 = t0;
            }
            if (runTri != -2) EmitPart(v, n, t, id, q, tris, runTri, s, A0 + dA * runT0, B0 + dB * runT0, A0 + dA, B0 + dB, width, lifted, up);
        }

        private void EmitPart(List<Vector3> v, List<Vector3> n, List<int> t, VoxelCellId id, VoxelOutlinePiece q, double[] tris, int tri, double s,
                                     double Aa, double Ba, double Ab, double Bb, float width, double lifted, OVec up)
        {
            double Ua, Ub;
            var normal = up;
            // round 32 adjudication (recovery): no triangle of its column under this part - at a view's rim the bevels take the
            // column's outer corner away, and a part laid flat at the old box top floated over nothing drawn (up to 1.7 cubes off the
            // ground in b4's audit). It is not drawn, and counted: round 31's rule for an outline over no ground ("a gap, never a float")
            if (tri < 0) { _partsOverAir++; return; }
            {
                Ua = PlaneU(tris, tri, Aa, Ba);
                Ub = PlaneU(tris, tri, Ab, Bb);
                // the triangle's own normal in the world, on the view's up side: the strip lies parallel to the triangle
                VoxelViews.PointFromView(id.View, tris[tri], tris[tri + 1], tris[tri + 2], out double x0, out double y0, out double z0);
                VoxelViews.PointFromView(id.View, tris[tri + 3], tris[tri + 4], tris[tri + 5], out double x1, out double y1, out double z1);
                VoxelViews.PointFromView(id.View, tris[tri + 6], tris[tri + 7], tris[tri + 8], out double x2, out double y2, out double z2);
                var nn = new OVec(x1 - x0, y1 - y0, z1 - z0).Cross(new OVec(x2 - x0, y2 - y0, z2 - z0));
                if (nn.Length > 0)
                {
                    nn = nn.Normalized();
                    if (nn.Dot(up) < 0) nn = nn * -1.0;
                    if (nn.Dot(up) >= 0.3) normal = nn;
                }
            }
            VoxelViews.PointFromView(id.View, Aa, Ba, Ua + lifted, out double xa, out double ya, out double za);
            VoxelViews.PointFromView(id.View, Ab, Bb, Ub + lifted, out double xb, out double yb, out double zb);
            AddStrip(v, n, t, new OVec(xa, ya, za), new OVec(xb, yb, zb), width, normal);
        }

        /// The highest emitted triangle whose footprint (seen from above) holds (A, B): its first index in `tris`, or -1.
        private static int TopTriangle(double[] tris, double A, double B)
        {
            int best = -1;
            double bestU = double.MinValue;
            for (int i = 0; i < tris.Length; i += 9)
            {
                if (!Bary(tris, i, A, B, out double w0, out double w1, out double w2) || w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
                double U = w0 * tris[i + 2] + w1 * tris[i + 5] + w2 * tris[i + 8];
                if (U > bestU) { bestU = U; best = i; }
            }
            return best;
        }

        /// Barycentric coordinates of (A, B) in triangle i's footprint; false when the footprint has no area (a wall seen from above).
        private static bool Bary(double[] tris, int i, double A, double B, out double w0, out double w1, out double w2)
        {
            double ax = tris[i], ay = tris[i + 1], bx = tris[i + 3], by = tris[i + 4], cx = tris[i + 6], cy = tris[i + 7];
            double det = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
            double scale = Math.Abs(bx - ax) + Math.Abs(by - ay) + Math.Abs(cx - ax) + Math.Abs(cy - ay);
            w0 = w1 = w2 = 0;
            if (Math.Abs(det) <= 1e-12 * scale * scale) return false;
            w1 = ((A - ax) * (cy - ay) - (cx - ax) * (B - ay)) / det;
            w2 = ((bx - ax) * (B - ay) - (A - ax) * (by - ay)) / det;
            w0 = 1 - w1 - w2;
            return true;
        }

        /// The height (U, metres) of triangle i's plane over (A, B).
        private static double PlaneU(double[] tris, int i, double A, double B)
        {
            Bary(tris, i, A, B, out double w0, out double w1, out double w2);
            return w0 * tris[i + 2] + w1 * tris[i + 5] + w2 * tris[i + 8];
        }

        private static bool SamePlane(double[] tris, int a, int b, double Aa, double Ba, double Ab, double Bb, double s)
        {
            if (a < 0 || b < 0) return false;
            double tol = 1e-9 * s + 1e-6;
            return Math.Abs(PlaneU(tris, a, Aa, Ba) - PlaneU(tris, b, Aa, Ba)) <= tol && Math.Abs(PlaneU(tris, a, Ab, Bb) - PlaneU(tris, b, Ab, Bb)) <= tol;
        }

        /// Round 32 adjudication: the triangles column (a, b) of view v emits at level L: every exposed face of its cubes uTop + 2 down to
        /// uTop - 6 (ColumnSurface's search; a vertex never leaves its cube, so nothing else lies over the column), its corners moved by
        /// the shared cube-local shifts from the rebuild's cache (the values the drawn mesh used) and split as AppendDeformedFace splits
        /// it - in the view's (A, B, U) metres, nine numbers a triangle. Cached until the terrain is rebuilt.
        private double[] ColumnTris(int L, VoxelView v, int a, int b, int uTop)
        {
            var key = (L, (int)v, a, b, uTop);
            if (_columnTris.TryGetValue(key, out var arr)) return arr;
            var list = new List<double>(54);
            double s = VoxelPlanet.CubeEdge(L);
            var solid = SolidOf(L);
            var pin = PinOf(L);
            var ca = new double[4]; var cb = new double[4]; var cu = new double[4];
            for (int u = uTop + 2; u >= uTop - 6; u--)
            {
                VoxelViews.FromView(v, a, b, u, out int x, out int y, out int z);
                if (!solid(x, y, z)) continue;
                for (byte fd = 0; fd < 6; fd++)
                {
                    VoxelMesh.Normal(fd, out int nx, out int ny, out int nz);
                    if (solid(x + nx, y + ny, z + nz)) continue;
                    var f = new VoxelFace(L, x, y, z, fd, 0);
                    for (int c = 0; c < 4; c++)
                    {
                        VoxelMesh.FaceCorner(f, c, out int X, out int Y, out int Z);
                        var cr = CubeLocal.Get(_corners, L, solid, pin, X, Y, Z);
                        VoxelViews.PointToView(v, (X + cr.SX) * s, (Y + cr.SY) * s, (Z + cr.SZ) * s, out ca[c], out cb[c], out cu[c]);
                    }
                    for (int h = 0; h < 2; h++)
                    {
                        int p1 = h == 0 ? 1 : 2, p2 = h == 0 ? 2 : 3;
                        list.Add(ca[0]); list.Add(cb[0]); list.Add(cu[0]);
                        list.Add(ca[p1]); list.Add(cb[p1]); list.Add(cu[p1]);
                        list.Add(ca[p2]); list.Add(cb[p2]); list.Add(cu[p2]);
                    }
                }
            }
            arr = list.ToArray();
            _columnTris[key] = arr;
            return arr;
        }

        /// A flat strip from a to b lying across `normal`, wound to face it.
        private static void AddStrip(List<Vector3> v, List<Vector3> n, List<int> t, OVec a, OVec b, double width, OVec normal)
        {
            var dir = b - a;
            if (dir.Length < 1e-9) return;
            var side = normal.Cross(dir).Normalized() * (width / 2);
            int i0 = v.Count;
            v.Add(V(a - side)); v.Add(V(a + side)); v.Add(V(b + side)); v.Add(V(b - side));
            for (int i = 0; i < 4; i++) n.Add(Dv(normal));
            // cross((a+side)-(a-side), (b+side)-(a-side)) = cross(2 side, dir + side): along normal x ... choose the winding facing `normal`
            var e1 = (a + side) - (a - side); var e2 = (b + side) - (a - side);
            bool facing = e1.Cross(e2).Dot(normal) > 0;
            if (facing) { t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3); }
            else { t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 1); t.Add(i0); t.Add(i0 + 3); t.Add(i0 + 2); }
        }

        /// Round 30: a white square on one face of a cube (the face the pointer's ray hit), inset and lifted off the face.
        private static void AddFaceSquare(List<Vector3> v, List<Vector3> n, List<int> t, int k, int x, int y, int z, int nx, int ny, int nz)
        {
            double s = VoxelPlanet.CubeEdge(k);
            var normal = new OVec(nx, ny, nz);
            var centre = new OVec((x + 0.5) * s, (y + 0.5) * s, (z + 0.5) * s) + normal * (0.5 * s + 0.03 * s + 0.004);
            var e1 = Math.Abs(nx) == 1 ? new OVec(0, 1, 0) : new OVec(1, 0, 0);
            var e2 = normal.Cross(e1);
            double h = 0.40 * s;
            var a = centre - e1 * h - e2 * h; var b = centre + e1 * h - e2 * h; var c = centre + e1 * h + e2 * h; var d = centre - e1 * h + e2 * h;
            int i0 = v.Count;
            v.Add(V(a)); v.Add(V(b)); v.Add(V(c)); v.Add(V(d));
            for (int i = 0; i < 4; i++) n.Add(Dv(normal));
            if ((b - a).Cross(c - a).Dot(normal) > 0) { t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3); }
            else { t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 1); t.Add(i0); t.Add(i0 + 3); t.Add(i0 + 2); }
        }

        /// A square bar from a to b (visible from every side): the chunk's cube edges.
        private static void AddBar(List<Vector3> v, List<Vector3> n, List<int> t, OVec a, OVec b, double thick)
        {
            var dir = (b - a).Normalized();
            var any = Math.Abs(dir.Y) < 0.9 ? new OVec(0, 1, 0) : new OVec(1, 0, 0);
            var p = dir.Cross(any).Normalized() * (thick / 2);
            var q = dir.Cross(p).Normalized() * (thick / 2);
            OVec[] off = { p + q, p - q, -p - q, -p + q };
            for (int i = 0; i < 4; i++)
            {
                var o1 = off[i]; var o2 = off[(i + 1) % 4];
                var normal = (o1 + o2).Normalized();
                int i0 = v.Count;
                v.Add(V(a + o1)); v.Add(V(a + o2)); v.Add(V(b + o2)); v.Add(V(b + o1));
                for (int j = 0; j < 4; j++) n.Add(Dv(normal));
                var e1 = (a + o2) - (a + o1); var e2 = (b + o2) - (a + o1);
                if (e1.Cross(e2).Dot(normal) > 0) { t.Add(i0); t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 3); }
                else { t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 1); t.Add(i0); t.Add(i0 + 3); t.Add(i0 + 2); }
            }
        }

        /// The 12 edges of one cube of level k, as bars just outside its faces.
        private static void AddCubeEdges(List<Vector3> v, List<Vector3> n, List<int> t, int k, int x, int y, int z, float thick)
        {
            double s = VoxelPlanet.CubeEdge(k), e = thick * 0.5;
            double x0 = x * s - e, y0 = y * s - e, z0 = z * s - e, x1 = (x + 1) * s + e, y1 = (y + 1) * s + e, z1 = (z + 1) * s + e;
            OVec C(int i) => new OVec((i & 1) != 0 ? x1 : x0, (i & 2) != 0 ? y1 : y0, (i & 4) != 0 ? z1 : z0);
            int[,] edges = { { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };
            for (int i = 0; i < 12; i++) AddBar(v, n, t, C(edges[i, 0]), C(edges[i, 1]), thick);
        }

        /// Where a turn stop's label goes: where that turn really ends (VoxelTurnStop.Point: its cell, or partway along its next step in
        /// travel mode).
        private static OVec StopPoint(VoxelTurnStop s, IReadOnlyList<VoxelCellId> path)
        {
            s.Point(path, out double x, out double y, out double z);
            return new OVec(x, y, z);
        }

        private void AddPath(List<Vector3> v, List<Vector3> n, List<int> t, IReadOnlyList<VoxelCellId> path, int from, int to, float width)
        {
            double lift = Planet.Procedural ? 0.15 * VoxelPlanet.CubeEdge(DrawnLevel) + 0.1 : 0.15 * VoxelPlanet.CubeEdge(Math.Min(DrawnLevel, 4)) + 0.1;
            for (int i = from; i < to && i + 1 < path.Count; i++)
            {
                var a = DisplayPoint(P(path[i])); var b = DisplayPoint(P(path[i + 1]));
                var na = UpAt(a); var nb = UpAt(b);
                AddStrip(v, n, t, a + na * lift, b + nb * lift, width, (na + nb).Normalized());
            }
        }

        // ------------------------------------------------------------------ labels (one numbered box per turn stop)

        private void ShowLabels(List<(OVec at, string text, Color color)> wanted)
        {
            while (_labels.Count < wanted.Count) _labels.Add(MakeLabel());
            for (int i = 0; i < _labels.Count; i++)
            {
                var l = _labels[i];
                l.Wanted = i < wanted.Count;
                if (!l.Wanted) { if (l.Go.activeSelf) l.Go.SetActive(false); continue; }
                var at = DisplayPoint(wanted[i].at);
                l.World = at + UpAt(at) * (0.9 * UnitScale);
                if (l.Text.text != wanted[i].text)
                {
                    l.Text.text = wanted[i].text;
                    ((RectTransform)l.Go.transform).sizeDelta = new Vector2(Mathf.Max(24f, 6f + 9f * wanted[i].text.Length), 22f); // 24 px for 1-2 digits, as before
                }
                l.Back.color = wanted[i].color;
            }
        }

        private void PositionLabels()
        {
            foreach (var l in _labels)
            {
                if (!l.Wanted) continue;
                var s = _cam.WorldToScreenPoint(V(l.World));
                bool on = s.z > 0 && _hudShown;
                if (on != l.Go.activeSelf) l.Go.SetActive(on);
                if (!on) continue;
                if (Planet.Procedural)
                {
                    // Round 30, the scaled body: the canvas fills the view, so its local point is the screen point from the middle;
                    // un-projecting through a camera 10^7 m from the scene's float origin fails ("out of view frustum").
                    var size = _canvasRect.rect.size;
                    float f = _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
                    ((RectTransform)l.Go.transform).anchoredPosition = new Vector2((s.x - _cam.pixelRect.x) / f - size.x * 0.5f, (s.y - _cam.pixelRect.y) / f - size.y * 0.5f);
                    continue;
                }
                var cam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, new Vector2(s.x, s.y), cam, out var local))
                    ((RectTransform)l.Go.transform).anchoredPosition = local;
            }
        }

        private TurnLabel MakeLabel()
        {
            var go = new GameObject("Turn label");
            go.transform.SetParent(_canvas.transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(24, 22);
            var back = go.AddComponent<Image>();
            back.raycastTarget = false;
            var tgo = new GameObject("Text");
            tgo.transform.SetParent(go.transform, false);
            var trt = tgo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
            var text = tgo.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 16;
            text.fontStyle = FontStyle.Bold;
            text.color = Color.white;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow; // a number is never wrapped: "500" was cut to "50" in a 24 px box
            text.raycastTarget = false;
            go.SetActive(false);
            return new TurnLabel { Go = go, Text = text, Back = back };
        }

        // ------------------------------------------------------------------ drawing helpers

        private MeshRenderer MakeRenderer(string name, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            PaperMaterials.Paint(mr, color);
            return mr;
        }

        private static void SetMesh(MeshRenderer mr, List<Vector3> v, List<Vector3> n, List<int> tri)
        {
            var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
            mesh.Clear();
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
        }

        private void BuildUnit()
        {
            _unit = new GameObject("CubePlanetUnit").transform;
            _unit.SetParent(_root, false);
            Part(PrimitiveType.Cylinder, new Vector3(0.9f, 0.03f, 0.9f), new Vector3(0f, 0.03f, 0f), UnitColor);
            Part(PrimitiveType.Cylinder, new Vector3(0.55f, 0.70f, 0.55f), new Vector3(0f, 0.70f, 0f), UnitColor);
            Part(PrimitiveType.Cube, new Vector3(0.20f, 0.20f, 0.46f), new Vector3(0f, 1.18f, 0.30f), NoseColor);
        }

        // ------------------------------------------------------------------ round 33: the sky (the card's Ring and section 2's stand-ins)

        /// The torus's mesh resolution (quads round its centre line, and round its tube): rendering only, not astronomy.
        public const int TorusAround = 192, TorusTube = 48;
        private MeshRenderer _torus;
        private readonly List<(LedgeSky.Body body, Transform tr)> _standIns = new List<(LedgeSky.Body, Transform)>();
        /// For the self-test: the torus as drawn, and each stand-in with its transform.
        public MeshRenderer TorusRenderer => _torus;
        public IReadOnlyList<(LedgeSky.Body body, Transform tr)> StandIns => _standIns;

        /// Round 33, an evidence switch for the self-test only (as LegacyThreeSampleOutline): the sky (the torus and the stand-ins)
        /// shown or hidden, so that round 32's pixel measurements of the terrain (the limb, the background seen through openings)
        /// see the terrain alone. Shown from the start; nothing in play turns it off.
        public bool SkyShown
        {
            get => _skyShown;
            set
            {
                _skyShown = value;
                if (_torus != null) _torus.enabled = value;
                foreach (var (_, tr) in _standIns) { var r = tr.GetComponent<Renderer>(); if (r != null) r.enabled = value; }
            }
        }
        private bool _skyShown = true;

        /// Round 33 (the owner's handoff: "Conform the planet and its Ring ... add stand-ins for the Sun, the Rift and the Moon"): on the
        /// scaled body, the equatorial torus (the card's Ring; "ring" names the drawn distance bands here, so it is EquatorialTorus) as
        /// one mesh about the world's centre, and a stand-in each for the Sun, the Rift (a disc of the Sun's width, edge-on in the
        /// orbit plane) and the Moon (standing still), from the astronomy data. Existing primitives and material only.
        private void BuildSky()
        {
            if (!Planet.Procedural || Planet.Astronomy == null) return;
            var a = Planet.Astronomy;
            if (a.Number("ring.drawn") != 0) // the card's open decision 2 (draw the Ring), held in the data
            {
                var rgb = a.Rgb("look.ring_rgb");
                _torus = MakeRenderer(a.TorusIdentifier + " (the Astronomical Model's Ring, a stand-in)", new Color(rgb.r, rgb.g, rgb.b));
                var pos = new List<OVec>(); var nrm = new List<OVec>(); var tri = new List<int>();
                LedgeSky.TorusMesh(a.TorusCentreRadius, a.TorusTubeRadius, TorusAround, TorusTube, pos, nrm, tri);
                var v = new List<Vector3>(pos.Count); var n = new List<Vector3>(nrm.Count);
                foreach (var q in pos) v.Add(Dv(q));
                foreach (var q in nrm) n.Add(Dv(q));
                SetMesh(_torus, v, n, tri); // in the torus's own frame: its transform stands at the world's centre (PlaceSky)
            }
            foreach (var body in LedgeSky.Bodies(a))
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = body.Name + " (stand-in)";
                var col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
                go.transform.SetParent(_root, false);
                var r = go.GetComponent<Renderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                PaperMaterials.Paint(r, new Color(body.R, body.G, body.B));
                _standIns.Add((body, go.transform));
            }
        }

        /// Every frame: the torus at the world's centre (the floating origin moves), and each stand-in by the card's licence - along its
        /// TRUE direction from the camera, drawn beyond the body and the torus (LedgeSky.DrawDistance), its size scaled by the same
        /// factor, so that from the camera its direction and its width in the sky are exactly the true ones.
        private void PlaceSky()
        {
            if (_torus != null) _torus.transform.localPosition = V(new OVec(0, 0, 0));
            if (_standIns.Count == 0) return;
            var cam = CameraWorld;
            double draw = LedgeSky.DrawDistance(Planet.Astronomy, Planet.BoundingRadius, cam.Length);
            foreach (var (body, tr) in _standIns)
            {
                LedgeSky.DrawPlacement(body.Position, body.Radius, cam, draw, out var at, out double radius);
                tr.localPosition = V(at);
                float d = (float)(2 * radius);
                if (body.ThinShare < 1)
                {
                    tr.localRotation = Quaternion.FromToRotation(Vector3.up, Dv(body.ThinAxis));
                    tr.localScale = new Vector3(d, (float)(d * body.ThinShare), d);
                }
                else
                {
                    tr.localRotation = Quaternion.identity;
                    tr.localScale = new Vector3(d, d, d);
                }
            }
        }

        private void Part(PrimitiveType type, Vector3 scale, Vector3 at, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(_unit, false);
            go.transform.localScale = scale;
            go.transform.localPosition = at;
            var r = go.GetComponent<Renderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            PaperMaterials.Paint(r, color);
        }

        // ------------------------------------------------------------------ the HUD (the ledger's rows, the walker's numbers)

        private void BuildHud()
        {
            var canvasGo = new GameObject("CubePlanetCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGo.AddComponent<CanvasScaler>();
            _canvasRect = (RectTransform)canvasGo.transform;
            var topLeft = new Vector2(0, 1);
            var topRight = new Vector2(1, 1);
            _statusPanel = MakePanel(canvasGo.transform, "CubeStatusPanel", topLeft, new Vector2(8, -8));
            _helpPanel = MakePanel(canvasGo.transform, "CubeHelpPanel", topRight, new Vector2(-8, -8));
            _status = MakeText(canvasGo.transform, "CubeStatus", topLeft, new Vector2(16, -16), new Vector2(640, 300), TextAnchor.UpperLeft);
            _help = MakeText(canvasGo.transform, "CubeHelp", topRight, new Vector2(-16, -16), new Vector2(300, 300), TextAnchor.UpperRight);
            _hintPanel = MakePanel(canvasGo.transform, "CubeHintPanel", Vector2.zero, new Vector2(8, 8));
            // round 34 B: the hint panel also carries the two readouts (ReadoutText); wide enough for them on one line each
            _hint = MakeText(canvasGo.transform, "CubeHint", Vector2.zero, new Vector2(16, 16), new Vector2(900, 60), TextAnchor.LowerLeft);
            _hint.text = ReadoutText();
            _help.text = string.Join("\n", new[]
            {
                "Point at the ground: the hex that lights up",
                "  is where a click sends the unit",
                "  (picked from the cube under the pointer)",
                "Left-click: send the unit there",
                "Enter: end the turn (walks on)",
                "L: live / turn-based",
                "Esc or right-click: drop the order",
                "C / V: cutaway on the board / off",
                "Wheel: zoom (up in, down out)",
                "Middle-drag, Q/E, PgUp/PgDn: turn, tilt",
                "W/A/S/D: pan;  F: centre on the unit",
                "T: free camera (Z/X: down / up)",
                "R: back to the start view",
            });
            Fit(_helpPanel, _help);
            Fit(_hintPanel, _hint);
        }

        private void ToggleHud()
        {
            _hudShown = !_hudShown;
            _statusPanel.gameObject.SetActive(_hudShown);
            _helpPanel.gameObject.SetActive(_hudShown);
            _status.gameObject.SetActive(_hudShown);
            _help.gameObject.SetActive(_hudShown);
            RefreshReadouts();
        }

        // ------------------------------------------------------------------ round 34 B: the scale and time readouts (always shown)

        /// Round 34 B (the owner: "a separate time indicator along with a scale indicator in the UI. Just enough so that even with the
        /// debugging info hidden, we can easily see how much time is passing between turns or how much time is passing in simulated
        /// timesteps during the live mode"): two compact lines in the always-visible hint panel (bottom left; H hides the info panels,
        /// never these; nothing in the panel takes the pointer), over the H hint.
        /// SCALE: the visual level k (powers of two: x2^k) and the size of the cubes drawn there.
        /// TIME: the turn in force - its gameplay tier n (powers of ten) and its simulated length, the real one in effect; the turn an
        /// end of turn here would begin, where its tier differs (live mode: the turns it ends by itself - its timestep - shown always);
        /// the rate a new walk is shown at here (simulated seconds per real second: the picture's, VoxelPace); and the simulated time
        /// elapsed before this turn (the walker's clock, Walker.SimulatedSeconds).
        public string ScaleReadout => Planet == null ? "" :
            $"Scale  k {_zoom} (x{(1L << _zoom).ToString("#,0", CultureInfo.InvariantCulture)})  ·  cubes {VoxelLedger.Metres((long)(VoxelPlanet.CubeEdge(DrawnLevel) * 10))}" +
            (DetentsPerLevel > 1 ? $"  ·  camera {VoxelLedger.Metres((long)(ViewDistance * 10))}{(FreeCamera ? "  ·  FREE (T)" : "")}" : ""); // round 38: the distance, apart from the level and the tier

        public string TimeReadout
        {
            get
            {
                if (Walker == null) return "";
                var w = Walker;
                if (w.TravelMode) // Lane 3, opt-in: the turn is its own length, whatever the zoom
                    return $"Time  {(Mode == MoveMode.Live ? "LIVE  " : "")}turn {w.Turn}: {CompactDuration(w.CurrentTurnSeconds)} (travel: {(TravelTimeFollowsView ? $"next turns {CompactDuration(w.TravelTurnSeconds)}, set by the view" : $"every turn {CompactDuration(w.TravelTurnSeconds)}, any zoom")})" +
                           $"  ·  walks shown x{(PlaybackFromTurnLength ? (Animating ? _walkPace : VoxelPace.MetresPerWallSecondOfTurn(w.CurrentTurnSeconds)) : VoxelPace.MetresPerWallSecond(Animating ? _walkPictureTier : VoxelPace.PictureTier(w.TurnTier, _zoom))).ToString("#,0", CultureInfo.InvariantCulture)}  ·  elapsed {CompactDuration(w.SimulatedSeconds)}";
                int n = w.TurnTier;
                string Tier(int t) => $"n {t}, {CompactDuration(VoxelLedger.TurnSeconds(t))}";
                int? here = _zoom <= OrderCap ? VoxelLedger.TierAt(_zoom) : (int?)null;
                string s = Mode == MoveMode.Live ? $"Time  LIVE  turn {w.Turn}: {Tier(n)}" : $"Time  turn {w.Turn}: {Tier(n)}";
                if (Mode == MoveMode.Live) s += here.HasValue ? $"  ·  live turns here: {Tier(here.Value)}" : $"  ·  live turns wait (k <= {OrderCap})";
                else if (!here.HasValue) s += $"  ·  turns end at k <= {OrderCap}";
                else if (here.Value != n) s += $"  ·  Enter here: {Tier(here.Value)}";
                int picture = Animating ? _walkPictureTier : VoxelPace.PictureTier(n, _zoom);
                s += $"  ·  walks shown x{VoxelPace.MetresPerWallSecond(picture).ToString("#,0", CultureInfo.InvariantCulture)}  ·  elapsed {CompactDuration(w.SimulatedSeconds)}";
                return s;
            }
        }

        /// The readouts and the H hint, as the hint panel shows them.
        public string ReadoutText() => $"{ScaleReadout}\n{TimeReadout}\n{(_hudShown ? "H: hide info" : "H: show info")}";

        /// Round 34 B: the hint panel's top edge above the frame's bottom, in pixels (the self-test's pixel scans keep below it out).
        public float HintPanelTopPx => _hintPanel != null ? _hintPanel.anchoredPosition.y + _hintPanel.sizeDelta.y : 0f;

        private void RefreshReadouts()
        {
            if (_hint == null) return;
            string text = ReadoutText();
            if (text == _hint.text) return;
            _hint.text = text;
            Fit(_hintPanel, _hint);
        }

        /// Round 34 B: a simulated duration in a few characters, with its unit: seconds, minutes, hours, days (24 h; no years - the
        /// Ledge world's year is data, 364 days, and nothing here counts calendar time yet).
        public static string CompactDuration(long seconds)
        {
            var c = CultureInfo.InvariantCulture;
            if (seconds < 60) return seconds.ToString(c) + " s";
            if (seconds < 3600) return (seconds / 60.0).ToString("0.#", c) + " min";
            if (seconds < 86400) return (seconds / 3600.0).ToString("0.#", c) + " h";
            double d = seconds / 86400.0;
            return d.ToString(d < 100 ? "#,0.#" : "#,0", c) + " d";
        }

        private static RectTransform MakePanel(Transform parent, string name, Vector2 corner, Vector2 offset)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = corner;
            rt.anchoredPosition = offset;
            var image = go.AddComponent<Image>();
            image.color = BrickChunkBootstrap.HudPanelColor;
            image.raycastTarget = false;
            return rt;
        }

        private static Text MakeText(Transform parent, string name, Vector2 corner, Vector2 offset, Vector2 size, TextAnchor alignment)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = corner;
            rt.anchoredPosition = offset;
            rt.sizeDelta = size;
            var text = go.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 14;
            text.color = Color.white;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(1, -1);
            return text;
        }

        private static void Fit(RectTransform panel, Text text)
        {
            var rt = text.rectTransform;
            float w = Mathf.Min(rt.sizeDelta.x, text.preferredWidth) + 16f;
            float h = text.preferredHeight + 16f;
            panel.sizeDelta = new Vector2(w, h);
        }

        public string ZoomLine()
        {
            if (Planet.Procedural)
            {
                // the scaled body: the camera level k and the decimal tier n (the drawn cubes have their own line)
                int n = VoxelLedger.TierAt(_zoom);
                var r = LedgerRow(_zoom);
                string check = r == null ? " (computed: the round-28 ledger stops at level 26)" : r.Tier == n ? "" : $" LEDGER SAYS TIER {r.Tier}";
                // round 38 review: what the camera looks at as the pose has it (the blend toward the centre; the free camera's pivot)
                double blend = PoseBlend;
                string at = blend >= 0.999 ? "the body's centre" : blend <= 0.001 ? (FreeCamera ? "the free camera's pivot" : "the focus")
                    : $"a point {(blend * 100).ToString("0", CultureInfo.InvariantCulture)} % of the way from the {(FreeCamera ? "pivot" : "focus")} to the body's centre";
                return $"Camera level k = {_zoom} ({VoxelLedger.ZoomName(_zoom)}), {VoxelLedger.Metres((long)(ViewDistance * 10))} from " +
                       $"{at}. Tier n = {n} here: a turn is " +
                       $"{VoxelLedger.TurnLabel(VoxelLedger.TurnSeconds(n))}, {VoxelLedger.Metres(VoxelLedger.TurnBudgetDm(n))} at 1 m/s{check}.";
            }
            var row = LedgerRow(_zoom);
            if (row == null) return $"Zoom {VoxelLedger.ZoomName(_zoom)} (level {_zoom}): no ledger row";
            return $"Zoom {row.Camera} (level {row.K}): cubes {row.CubeEdgeM} m, hexes {row.HexWidthM} m (2 x 2 x 2 cubes of {row.CubeEdgeM} m). " +
                   $"Tier {row.Tier}: a turn is {VoxelLedger.TurnLabel(row.TurnSeconds)}; at 1 m/s that is {row.MoveM:#,0} m, " +
                   $"{row.MoveInCubesValue.ToString("0.###", CultureInfo.InvariantCulture)} cubes of this size.";
        }

        private void RefreshHud()
        {
            if (_status == null) return;
            RefreshReadouts(); // round 34 B: always, the info panels shown or not
            var w = Walker;
            var lines = new List<string>
            {
                (Planet.Procedural
                    ? "CUBE PLANET (opt-in): real 1 m cubes on one fixed grid; every bigger cube is 8 whole smaller ones; off the board its solidity comes from the body's shape, not from counting them. "
                    : "CUBE PLANET (opt-in): real 1 m cubes on one fixed grid, merged 8 to 1 at every zoom step. ") + Planet.BodyLabel + "." +
                (Planet.Procedural ? $" Octree box: 2^{Planet.Top + 1} m on a side (cube levels 0 to {Planet.Top}); nothing of it is stored." : ""),
                ZoomLine(),
                w.TravelMode // Lane 3, opt-in
                ? $"Turn {w.Turn} (travel: {CompactDuration(w.CurrentTurnSeconds)}, {(TravelTimeFollowsView ? $"next turns {CompactDuration(w.TravelTurnSeconds)}, set by the view's scale" : $"every turn {CompactDuration(w.TravelTurnSeconds)} whatever the zoom")}): moved {VoxelLedger.Metres(w.SpentDm)} of " +
                  $"{VoxelLedger.Metres(w.BudgetDm)}, {VoxelLedger.Metres(w.RemainingDm)} left" + (w.IntoStepDm > 0 ? $"; stopped {VoxelLedger.Metres(w.IntoStepDm)} into its next step." : ".")
                : $"Turn {w.Turn} (tier {w.TurnTier}, set when the turn began): moved {VoxelLedger.Metres(w.SpentDm)} of {VoxelLedger.Metres(w.BudgetDm)}, " +
                $"{VoxelLedger.Metres(w.RemainingDm)} left. " +
                (_zoom <= OrderCap
                    ? $"If you end the turn at this zoom, the next one gives {VoxelLedger.Metres(VoxelLedger.TurnBudgetDm(VoxelLedger.TierAt(_zoom)))}."
                    : Planet.Procedural
                        ? $"Turns are ended at {CapName} or closer; the next turn's length is set by the zoom you end it at."
                        : $"Turns are ended at x64 or closer: from x1 to x8 the next one gives {VoxelLedger.Metres(VoxelLedger.TurnBudgetDm(0))}, from x16 to x64 {VoxelLedger.Metres(VoxelLedger.TurnBudgetDm(1))}."),
                $"Unit: {(Animating ? "walking, now on " + MarkerCell : w.Position.ToString())} ({VoxelViews.Name((Animating ? MarkerCell : w.Position).View)} view); " +
                $"its down is {OVec.AngleDeg(-UnitUp, new OVec(0, -1, 0)):0.0} deg from the planet's axis (it follows the ground).",
                Mode == MoveMode.Live ? "Mode: LIVE (L): an order walks on through its turn stops by itself." : "Mode: turn-based (L for live): an order waits for Enter at each turn stop.",
            };
            if (Planet.Procedural)
            {
                double sd = VoxelPlanet.CubeEdge(DrawnLevel);
                lines.Add($"Drawn: level {DrawnLevel} cubes ({VoxelLedger.Metres((long)(sd * 10))} each, hexes {VoxelLedger.Metres((long)(2 * sd * 10))}): {DrawnRepresentation}. " +
                          $"{DrawnFineFaces + DrawnCoarseFaces:#,0} faces, built in {LastTerrainMs:0} ms. Frame {FrameMs:0.0} ms (mean of the last half second).");
                lines.Add($"Held in memory now: {Planet.FloorsCached:#,0} column floors, {Planet.LinksCached:#,0} link sets, {Planet.BoardMergesCached:#,0} board merges " +
                          $"(each capped at {VoxelPlanet.CacheBound:#,0}; cleared {Planet.CacheClears} times); peak drawn {PeakDrawnFaces:#,0} faces.");
                int rl = RouteLevelNow;
                lines.Add(Settling ? SettlingMessage
                        : OrdersAllowed ? $"Orders, Enter, Esc and live walking work at this zoom (up to camera level {ScaledMaxOrderLevel}); a route here " +
                                          (rl == 0 ? $"walks 1 m cells (up to {VoxelRoute.FineReachMetres:0} m away; further, from x16, it steps between 32 m hexes)." : $"steps between level-{rl} cells ({VoxelLedger.Metres((long)(VoxelPlanet.CubeEdge(rl) * 20))} hexes), each step paid in the real metres walked.") +
                                          (PlaybackFromTurnLength
                                              ? $" Walk picture: a whole turn in about {TurnPlaySeconds:0.#} s whatever its length or this view (here x{VoxelPace.MetresPerWallSecondOfTurn(w.CurrentTurnSeconds).ToString("#,0", CultureInfo.InvariantCulture)})."
                                              : $" Walk picture: a whole turn of its tier in about {TurnPlaySeconds:0.#} s, at the smaller of the turn's tier and this view's (here n {VoxelPace.PictureTier(w.TurnTier, _zoom)}).")
                        : $"Above camera level {ScaledMaxOrderLevel}: point and select only. Orders, Enter, Esc and live walking work at {ScaledMaxOrderLevel} and closer.");
            }
            else if (!OrdersAllowed) lines.Add("Above x64: point and select only. Orders, Enter, Esc and live walking work at x64 and closer (they are not built above x64 yet).");
            else if (IsOrbit) lines.Add("Orbit view (from x32 the whole pilot planet is on screen): orders, Enter, Esc and live walking all work here, up to x64.");
            if (HoverHex.HasValue)
            {
                var h = HoverHex.Value;
                var pk = HoverPick;
                string route = "";
                if (OrdersAllowed && _hoverPlan != null)
                {
                    if (_hoverPlan.Ok) route = $" Route: {_hoverPlan.StepCount} steps{(_hoverPlan.RouteLevel > 0 ? $" of level-{_hoverPlan.RouteLevel} cells" : "")}, {VoxelLedger.Metres(_hoverPlan.CostDm)}, {(HoverStops.Count > 0 ? HoverStops[HoverStops.Count - 1].Turn : 0)} turn(s).";
                    else route = $" No route: {_hoverPlan.Refusal}.";
                }
                lines.Add($"Target: hex {h} ({VoxelViews.Name(h.View)} view), the lit hexagon; picked from cube ({pk.X}, {pk.Y}, {pk.Z}) of {VoxelPlanet.CubeEdge(pk.Level)} m under the pointer, hit on its {pk.FaceName}." +
                          (h.Level == 0 && Planet.OnSeam(h) ? " SEAM hex." : "") + route);
                if (pk.GuideView.HasValue && !pk.GuideAgrees)
                    lines.Add($"The pointer is inside {pk.GuideText}'s outline but over {h}'s cubes: the lit hexagon is where you'd go. Aim nearer a hex's middle to pick that one.");
            }
            else if (Settling) lines.Add("Pointer: " + SettlingMessage);
            else if (HoverOnRing) lines.Add("Pointer: the Ring (a stand-in) is in front of the ground there: nothing selected, and a click does nothing.");
            else if (HoverCube.HasValue) lines.Add($"Pointer: {(HoverIsFar ? (Planet.Procedural ? "far cubes (a coarser ring, beyond the finest one): nothing selected; pan or zoom to point there" : "far cubes (coarser, beyond the near window): nothing selected; pan or zoom to point there") : "a cube face with no chunk: nothing selected")}.");
            else lines.Add("Pointer: nothing under it (sky, or past the drawn ground): nothing selected, and a click does nothing.");
            if (PinnedHex.HasValue)
                lines.Add($"Selected above {CapName}: {PinnedHex.Value} - " + (PinnedHexDrawn ? "outlined now." : $"kept, and drawn only at {ZoomsDrawing(PinnedHex.Value.Level)}."));
            if (w.HasOrder) lines.Add($"Order: {w.Order.Count} steps still to walk (teal), to {w.Destination}; {(w.TravelMode && OrderStops.Count > 0 ? OrderStops[OrderStops.Count - 1].Turn : OrderStops.Count)} turn stop(s)."); // Lane 3: travel mode, the last stop's turn
            if (_cut != BrickWalkPicking.NoCut) lines.Add($"Cutaway on the board from height {_cut - Planet.BoardBase} (V: off).");
            if (LastMessage.Length > 0) lines.Add("Last: " + LastMessage);
            string text = string.Join("\n", lines);
            if (text == _shownStatus) return;
            _shownStatus = text;
            _status.text = text;
            Fit(_statusPanel, _status);
        }
    }
}
