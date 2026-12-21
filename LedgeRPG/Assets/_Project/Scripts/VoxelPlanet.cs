using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Magi.LedgeRPG
{
    /// Round 29 (owner, accepting the round-28 proposal: "let's go with your proposal and continue to the next testable demo"):
    /// the CUBE PLANET's pure-C# core. Opt-in: only the player launched with VoxelPlanetDemo.FlagArg builds it.
    ///
    /// ONE PLANET-FIXED LATTICE OF REAL CUBES (round 27, settled: the cube axes never turn). Level k's cubes are 2^k m on a side
    /// (1 cube = 1 m at level 0); a level-k cube is exactly the 8 level-(k-1) cubes under it (canonical octree ownership:
    /// Parent = index >> 1 on every axis, floor division, so negative indices nest too), solid when at least 4 of the 8 are.
    /// The planet is PILOT-SIZE (radius 240 m, labelled on the HUD): a stair-stepped sphere inside the root box [-256, 256)^3,
    /// which is 2 x 2 x 2 level-8 cubes, i.e. one chunk of the coarsest cubes.
    ///
    /// SIX STRAIGHT-ON VIEWS (round 28 section 4): top (+Y), bottom (-Y) and four sides. Each view is round 24's brick board
    /// laid on the cube faces that point its way: in-plane axes (a, b), outward axis u. Chunk columns are R24's: rows along a,
    /// row index b / 2, every odd row shifted ONE CUBE OF ITS OWN LEVEL along a. On the top and bottom a = x; on the four sides
    /// a = y, so the brick offset runs VERTICALLY there (the owner's "offset chunks ... vertically as well").
    ///
    /// THE TERRAIN (level 0) is the union of the views' DOMAIN COLUMNS: a view's column belongs to its domain when the sphere
    /// point over the column's footprint centre faces that view (its outward coordinate dominates). Each domain column is solid
    /// from its floor (the sphere height at the footprint centre, rounded) down to just past its pyramid's edge (uMin), so the
    /// union is a closed stair-stepped ball with every footprint level inside a view. Round 24's board (BrickTerrain.Round10Board,
    /// cube for cube: the bridge deck over the sunken road, the mesas, the hillside) is embedded at the north pole on the top
    /// view's own chunk grid (column shift -4, row shift -2, so the brick parity is kept), its open ground on the planet's floor.
    ///
    /// CELLS (level 0, where units stand): round 24's rule per view (a 2 x 2 footprint, solid at u = f - 1 in all four, Headroom
    /// of air above). On the board the cells and links ARE round 24's BrickWalkGrid's. Elsewhere a step's rise is measured along
    /// the local down (the planet's radius, round 27/28): at most MaxRise, with the straight path between the two floors (lifted
    /// ClearLift along the local up) through air. Seams: cells of neighbouring views within SeamReach of each other, near the
    /// pyramid edge, are linked by the same rule. Links are symmetric by construction.
    ///
    /// COARSE HEXES (levels 1..8, selection and orders' targets): the same footprints on that level's cubes; a footprint's floor is
    /// its highest column top; its chunk is the top two cubes of each of its four columns (8 whole cubes of that level).
    ///
    /// OWNERSHIP, explicit and deterministic (round 28 review: the staggered chunks are NOT octree nodes):
    ///   - canonical: cube -> parent cube (index >> 1), 8 children each; occupancy by majority.
    ///   - gameplay: a surface cube of level k belongs to the hex whose chunk holds it, looked up first in the view of the cube's
    ///     own pyramid, then in the fixed view order Top, Bottom, X+, X-, Z+, Z- (CellOfCube); a deeper cube on a cliff belongs
    ///     to the hex standing over its column.
    ///   - across scales: a hex of level k belongs to the level-(k+1) hex that owns the level-(k+1) cube holding its floor
    ///     centre (CoarseOwner). Every fine hex of an odd row (half of them) straddles two coarse cubes; its centre then lies
    ///     exactly on their shared face, and floor division gives it to the one on the +a side.
    /// TURNS (round 28, accepted): 1 m/s, a turn of 6 x 10^n seconds at decimal tier n = floor(log10(2^k)) of the zoom the turn
    /// was ended at, so a turn's movement is 6 x 10^n metres (VoxelLedger), kept in decimetres in a long; the documented ceiling
    /// is tier MaxTier. A step costs its terrain rate times its length (round 24's rates; a level 2 m step on open ground is
    /// 2.0 m). Pure C#, deterministic: no clock, no seed.
    public enum VoxelView : byte { Top = 0, Bottom = 1, XPlus = 2, XMinus = 3, ZPlus = 4, ZMinus = 5 }

    public static class VoxelViews
    {
        public const int Count = 6;
        public static readonly VoxelView[] All = { VoxelView.Top, VoxelView.Bottom, VoxelView.XPlus, VoxelView.XMinus, VoxelView.ZPlus, VoxelView.ZMinus };

        public static string Name(VoxelView v)
        {
            switch (v)
            {
                case VoxelView.Top: return "top";
                case VoxelView.Bottom: return "bottom";
                case VoxelView.XPlus: return "side +X";
                case VoxelView.XMinus: return "side -X";
                case VoxelView.ZPlus: return "side +Z";
                default: return "side -Z";
            }
        }

        public static string Short(VoxelView v)
        {
            switch (v)
            {
                case VoxelView.Top: return "T";
                case VoxelView.Bottom: return "B";
                case VoxelView.XPlus: return "X+";
                case VoxelView.XMinus: return "X-";
                case VoxelView.ZPlus: return "Z+";
                default: return "Z-";
            }
        }

        /// The world axis the view looks along: 0 = x, 1 = y, 2 = z.
        public static int Axis(VoxelView v) => v == VoxelView.Top || v == VoxelView.Bottom ? 1 : v == VoxelView.XPlus || v == VoxelView.XMinus ? 0 : 2;
        public static int Sign(VoxelView v) => ((int)v & 1) == 0 ? 1 : -1;
        public static bool IsSide(VoxelView v) => Axis(v) != 1;
        public static VoxelView Of(int axis, int sign) =>
            axis == 1 ? (sign >= 0 ? VoxelView.Top : VoxelView.Bottom) : axis == 0 ? (sign >= 0 ? VoxelView.XPlus : VoxelView.XMinus) : (sign >= 0 ? VoxelView.ZPlus : VoxelView.ZMinus);

        /// Cube indices (any level) -> the view's (a, b, u): a along the brick rows, b the row axis, u outward (0 = the first cube
        /// out from the centre plane). Top/Bottom: a = x, b = z. Sides: a = y (vertical), b = z (X views) or x (Z views).
        public static void ToView(VoxelView v, int x, int y, int z, out int a, out int b, out int u)
        {
            switch (v)
            {
                case VoxelView.Top: a = x; b = z; u = y; break;
                case VoxelView.Bottom: a = x; b = z; u = -y - 1; break;
                case VoxelView.XPlus: a = y; b = z; u = x; break;
                case VoxelView.XMinus: a = y; b = z; u = -x - 1; break;
                case VoxelView.ZPlus: a = y; b = x; u = z; break;
                default: a = y; b = x; u = -z - 1; break;
            }
        }

        public static void FromView(VoxelView v, int a, int b, int u, out int x, out int y, out int z)
        {
            switch (v)
            {
                case VoxelView.Top: x = a; z = b; y = u; break;
                case VoxelView.Bottom: x = a; z = b; y = -u - 1; break;
                case VoxelView.XPlus: y = a; z = b; x = u; break;
                case VoxelView.XMinus: y = a; z = b; x = -u - 1; break;
                case VoxelView.ZPlus: y = a; x = b; z = u; break;
                default: y = a; x = b; z = -u - 1; break;
            }
        }

        /// A real point (world units of the level) in view coordinates: U is the outward coordinate itself (no -1 shift).
        public static void PointToView(VoxelView v, double x, double y, double z, out double a, out double b, out double u)
        {
            switch (v)
            {
                case VoxelView.Top: a = x; b = z; u = y; break;
                case VoxelView.Bottom: a = x; b = z; u = -y; break;
                case VoxelView.XPlus: a = y; b = z; u = x; break;
                case VoxelView.XMinus: a = y; b = z; u = -x; break;
                case VoxelView.ZPlus: a = y; b = x; u = z; break;
                default: a = y; b = x; u = -z; break;
            }
        }

        public static void PointFromView(VoxelView v, double a, double b, double u, out double x, out double y, out double z)
        {
            switch (v)
            {
                case VoxelView.Top: x = a; z = b; y = u; break;
                case VoxelView.Bottom: x = a; z = b; y = -u; break;
                case VoxelView.XPlus: y = a; z = b; x = u; break;
                case VoxelView.XMinus: y = a; z = b; x = -u; break;
                case VoxelView.ZPlus: y = a; x = b; z = u; break;
                default: y = a; x = b; z = -u; break;
            }
        }

        public static void Up(VoxelView v, out int x, out int y, out int z)
        {
            x = y = z = 0;
            int s = Sign(v);
            switch (Axis(v)) { case 0: x = s; break; case 1: y = s; break; default: z = s; break; }
        }

        /// The view a point faces: its dominant coordinate (ties: y, then x, then z; a zero coordinate counts as +).
        public static VoxelView PyramidOf(double x, double y, double z)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            if (ay >= ax && ay >= az) return y >= 0 ? VoxelView.Top : VoxelView.Bottom;
            if (ax >= az) return x >= 0 ? VoxelView.XPlus : VoxelView.XMinus;
            return z >= 0 ? VoxelView.ZPlus : VoxelView.ZMinus;
        }

        public static int FloorDiv(int a, int b) { int q = a / b; if ((a % b != 0) && ((a < 0) != (b < 0))) q--; return q; }

        /// Round 24's brick layout on (a, b): row = b / 2 (floor), odd rows shifted one cube along a.
        public static void ColumnOf(int a, int b, out int c, out int r)
        {
            r = FloorDiv(b, 2);
            c = FloorDiv(a - (r & 1), 2);
        }

        /// The i-th (0..3) cube column of a footprint: lower row first, then by a.
        public static void FootprintCube(int c, int r, int i, out int a, out int b)
        {
            a = 2 * c + (r & 1) + (i & 1);
            b = 2 * r + (i >> 1);
        }

        /// The footprint centre in cube-corner units of its level (the planet centre is the origin, a cube corner).
        public static void FootprintCentre(int c, int r, out int ac, out int bc)
        {
            ac = 2 * c + (r & 1) + 1;
            bc = 2 * r + 1;
        }

        /// The six neighbouring columns (round 24's BrickChunkLayout.Neighbours, the same odd-r adjacency).
        public static BrickChunk[] Neighbours(int c, int r) => BrickChunkLayout.Neighbours(new BrickChunk(c, r));

        /// Round 30: the DRAWN hexagon of a footprint (round 24's stretched hexagon), one table for the drawing and the HUD's
        /// "hex guide": corners (0, +-4/3) and (+-1, +-2/3) cubes of the level around the footprint centre, in (a, b), clockwise.
        public static readonly double[] HexCornerA = { 0, 1, 1, 0, -1, -1 };
        public static readonly double[] HexCornerB = { 4.0 / 3, 2.0 / 3, -2.0 / 3, -4.0 / 3, -2.0 / 3, 2.0 / 3 };

        /// Signed distance of (a, b) (cube units of the level) inside the drawn hexagon of column (c, r): positive inside.
        public static double HexMargin(int c, int r, double a, double b)
        {
            FootprintCentre(c, r, out int ac, out int bc);
            double m = double.MaxValue;
            for (int i = 0; i < 6; i++)
            {
                double x1 = ac + HexCornerA[i], y1 = bc + HexCornerB[i], x2 = ac + HexCornerA[(i + 1) % 6], y2 = bc + HexCornerB[(i + 1) % 6];
                double ex = x2 - x1, ey = y2 - y1, len = Math.Sqrt(ex * ex + ey * ey);
                m = Math.Min(m, -(ex * (b - y1) - ey * (a - x1)) / len);
            }
            return m;
        }

        /// The column whose DRAWN hexagon contains (a, b): the point's own footprint column or one of its six neighbours (the
        /// largest margin; the drawn hexagons tile the plane). Decoration only since round 30: selection is the terrain.
        public static void GuideColumnOf(double a, double b, out int c, out int r)
        {
            ColumnOf((int)Math.Floor(a), (int)Math.Floor(b), out c, out r);
            double best = HexMargin(c, r, a, b);
            foreach (var n in Neighbours(c, r))
            {
                double m = HexMargin(n.Column, n.Row, a, b);
                if (m > best) { best = m; c = n.Column; r = n.Row; }
            }
        }
    }

    /// A hex (one chunk) of one level: its view, chunk column, row and floor (u of the face it stands on, in that level's units).
    public readonly struct VoxelCellId : IEquatable<VoxelCellId>, IComparable<VoxelCellId>
    {
        public readonly int Level;
        public readonly VoxelView View;
        public readonly int Column, Row, Floor;

        public VoxelCellId(int level, VoxelView view, int column, int row, int floor)
        {
            Level = level; View = view; Column = column; Row = row; Floor = floor;
        }

        /// Round 29's packed key: exact ONLY for |column|, |row| < 4096 and floors -1024..1023 (the pilot). Round 30: no longer used
        /// for identity (the scaled body's ids are millions of cubes out); equality, hashing and order use the fields themselves.
        public long Key => ((long)Level << 40) | ((long)View << 37) | ((long)(Column + 4096) << 24) | ((long)(Row + 4096) << 11) | (long)(Floor + 1024);
        public bool Equals(VoxelCellId o) => Level == o.Level && View == o.View && Column == o.Column && Row == o.Row && Floor == o.Floor;
        public override bool Equals(object obj) => obj is VoxelCellId o && Equals(o);
        public override int GetHashCode() { unchecked { int h = Level * 31 + (int)View; h = h * 1000003 + Column; h = h * 1000003 + Row; return h * 1000003 + Floor; } }
        /// Lexicographic (level, view, column, row, floor): the same order as round 29's packed key wherever that key was exact, so
        /// the pilot's tie-breaks are unchanged; correct for any int.
        public int CompareTo(VoxelCellId o)
        {
            if (Level != o.Level) return Level < o.Level ? -1 : 1;
            if (View != o.View) return View < o.View ? -1 : 1;
            if (Column != o.Column) return Column < o.Column ? -1 : 1;
            if (Row != o.Row) return Row < o.Row ? -1 : 1;
            return Floor == o.Floor ? 0 : Floor < o.Floor ? -1 : 1;
        }
        public static bool operator ==(VoxelCellId a, VoxelCellId b) => a.Equals(b);
        public static bool operator !=(VoxelCellId a, VoxelCellId b) => !a.Equals(b);
        /// "T[-3,-2]f239" at level 0; "L2 X+[30,-1]f43" at level 2.
        public override string ToString() =>
            (Level > 0 ? "L" + Level.ToString(CultureInfo.InvariantCulture) + " " : "") + VoxelViews.Short(View) + "[" +
            Column.ToString(CultureInfo.InvariantCulture) + "," + Row.ToString(CultureInfo.InvariantCulture) + "]f" + Floor.ToString(CultureInfo.InvariantCulture);
    }

    /// A walk link out of a level-0 cell.
    public readonly struct VoxelLink
    {
        public readonly VoxelCellId To;
        public readonly int CostDm;
        public readonly bool CrossView;
        public readonly bool Board;
        public VoxelLink(VoxelCellId to, int costDm, bool crossView, bool board) { To = to; CostDm = costDm; CrossView = crossView; Board = board; }
    }

    /// Round 31: one straight piece of a hex outline, in its view's (a, b) cube units of the hex's level, lying on the top face of
    /// cube u = Top of the one column under it.
    public readonly struct VoxelOutlinePiece
    {
        public readonly double A0, B0, A1, B1;
        public readonly int Top;
        public VoxelOutlinePiece(double a0, double b0, double a1, double b1, int top) { A0 = a0; B0 = b0; A1 = a1; B1 = b1; Top = top; }
    }

    /// One drawn face of a cube: level, cube indices, direction (0 +x, 1 -x, 2 +y, 3 -y, 4 +z, 5 -z) and colour style.
    /// Round 32 (the owner: the local area "doesn't reach all the way to the edges of the view frustum ... there's a hard cut to a
    /// coarser density cube"): how one ring of the scaled body's drawn ground is chosen, beyond round 30's plain annulus.
    public sealed class RingOptions
    {
        /// The ring's OUTER edge is decided by each column's parent (the level-(k+1) column holding it) and its inner edge by the
        /// column itself - the very quantity the next ring out tests for ITS inner edge, computed the same way - so consecutive rings
        /// partition the ground: no place that neither ring draws (a hole) and none that both draw.
        public bool ParentEdge;
        /// Walls of this ring's own column cubes down to the neighbouring ring's ground where this ring's ground is higher (the
        /// two levels' grounds differ by up to a cube at a seam; without the wall the gap shows).
        public bool Skirts;
        /// World point (metres) -> worth drawing (inside the camera's view, with a margin); null: everything.
        public Func<double, double, double, bool> Visible;
        /// Filled by the scan: columns left out because they were outside the view.
        public int Culled;
    }

    public readonly struct VoxelFace
    {
        public readonly int Level, X, Y, Z;
        public readonly byte Dir;
        public readonly byte Style;
        public VoxelFace(int level, int x, int y, int z, byte dir, byte style) { Level = level; X = x; Y = y; Z = z; Dir = dir; Style = style; }
    }

    public sealed class VoxelPlanet
    {
        public const int Radius = 240;              // PILOT size, metres (cubes)
        public const int HalfBox = 256;             // the root box [-256, 256)^3
        public const int TopLevel = 8;              // coarsest cubes: 256 m; the whole box is one chunk (2 x 2 x 2) of them
        public const int Levels = TopLevel + 1;
        public const int BoardShiftX = -8, BoardShiftZ = -4;
        public const int BoardColumnShift = BoardShiftX / 2, BoardRowShift = BoardShiftZ / 2;
        public const int BoardBaseY = Radius - 3;   // board layer 0; its open ground (floor 3) is the planet's floor 240 at the pole
        public const double InnerBand = Radius - 4.0, OuterBand = Radius + 8.0;
        public const int Headroom = BrickWalkGrid.Headroom; // 2, round 24's
        public const double MaxRise = 1.5;          // PROVISIONAL: a step's rise along the local down, metres
        public const double ClearLift = 1.0;        // the step's path, lifted along the local up, must be air
        public const double SeamReach = 3.4;        // metres between floor centres for a link across views
        public const double SeamZone = 3.0;         // metres from a pyramid edge inside which seam links are looked for
        public const double DomainMargin0 = 6.0;    // metres a level-0 view's cells may reach past its pyramid edge (seam coverage)
        public const int NoColumn = int.MinValue;
        public const string PilotLabel = "PILOT size: a sphere of radius 240 m (cubes 1 m at x1), not your planet";

        // ---- round 30: the SCALED body (owner: "we need to get all the way ... beyond 2 to the 24th ... level 24, which is where we
        //      want the planet-sized outline to be ... a few scales above that"), made of the same 1 m cubes on one planet-fixed
        //      lattice, levels 0..30. Nothing is stored: every cube of every level is computed where it is asked for (sparse,
        //      procedural), from one rule. Round 33: its SHAPE is the Astronomical Model's lens (two domed faces meeting at a sharp rim),
        //      every size read from VoxelAstronomy's data (Resources/LedgeRPG/round33-*.csv); no size is typed here. PROVISIONAL.
        public const int ScaledTop = 30;
        /// Procedural occupancy (see ShapeSolid): a cube this many of its own edges inside the surface is solid without asking the
        /// columns; this many outside is air; a domain column is solid this many cubes down from its floor.
        public const int InteriorCubes = 3, ExteriorCubes = 3, ColumnDepthCubes = 9;
        /// Procedural: over the round 24 board's box, levels 1..BoardMergeTopScaled are the exact majority of their 8 children
        /// (as the pilot's whole lattice is), so the board's bridge, road and mesas merge exactly as they do on the pilot.
        public const int BoardMergeTopScaled = 12;
        /// Procedural: the cell and link caches are cleared when they pass this many entries (a bounded working set).
        public const int CacheBound = 400_000;

        /// False: round 29's pilot ball (dense bits, every coarse cube the exact majority of its 8 children). True: the scaled body.
        public bool Procedural { get; }
        /// The coarsest octree level (pilot 8; scaled 30). The octree spans [-2^Top, 2^Top)^3 metres: 2 x 2 x 2 cubes of level Top.
        public int Top { get; }
        /// The body's semi-axes in metres (radii, not diameters): x and z (equatorial), y (polar). The pilot: both 240. The scaled
        /// body (round 33): the lens's rim radius (axis to rim) and its polar half-height (centre to pole), both from the data.
        public double EqRadius { get; }
        public double PolarRadius { get; }
        /// Round 33: the scaled body's lens profile (null on the pilot) and the astronomy data it came from.
        public LensProfile Lens { get; }
        public VoxelAstronomy.Data Astronomy { get; }
        /// The radius (metres) of the smallest sphere about the centre that holds the body.
        public double BoundingRadius { get; }
        /// Round 33 r2: the radius the whole-world view frames - the body's bounding radius, or the Ring's outer edge where the Ring is
        /// drawn, the larger (from the data). The pilot: its radius.
        public double FrameRadius { get; }
        /// The smallest m with 2^m >= the body's widest diameter: the body-enclosing box, 2^m on a side (pilot 9; scaled: derived
        /// from the data, see SmallestEnclosingExp).
        public int EnclosingExp { get; }
        /// The board's layer 0 (world y of its base): its open ground (board floor 3) is the body's floor at the north pole.
        public int BoardBase { get; }
        public string BodyLabel { get; }
        public double HeuristicDmPerMetre { get; }

        public BrickTerrain Board { get; }
        public BrickWalkGrid BoardGrid { get; }
        private readonly int[] _height;             // floor u of the column at (c + 128, r + 128), or NoColumn
        private readonly int[] _uMin;
        private readonly ulong[][] _bits;
        private readonly Dictionary<long, int[]> _floors = new Dictionary<long, int[]>();
        private readonly Dictionary<VoxelCellId, VoxelLink[]> _links = new Dictionary<VoxelCellId, VoxelLink[]>();
        // procedural only: the board's box (level-0 cube indices, inclusive) and the memo of the exact merges over it
        private readonly int _bx0, _bx1, _by0, _by1, _bz0, _bz1;
        private readonly Dictionary<(int, int, int, int), bool> _boardMerged = new Dictionary<(int, int, int, int), bool>();
        public double BuildMs { get; }
        public int FloorsCached => _floors.Count;
        public int LinksCached => _links.Count;
        public int BoardMergesCached => _boardMerged.Count;
        public int CacheClears { get; private set; }

        /// Round 30: the scaled body (procedural; levels 0..30). Round 33: its shape and size are the astronomy data's lens - the
        /// player reads the data from Resources, the .NET tests from the same files on disk.
        public static VoxelPlanet Scaled(VoxelAstronomy.Data astronomy) => new VoxelPlanet(astronomy, false);

        /// Round 37: the scaled body with (true) or without (false: the round 36 body, the trial lens alone) the Wheel-driven
        /// geography (PlanetGeography: an ocean baseline at the lens's own surface, continents and islands raised along its normal on
        /// the northern face, natural materials). The plain overload keeps the round 36 body, so every earlier test and digest stands.
        public static VoxelPlanet Scaled(VoxelAstronomy.Data astronomy, bool geography) => new VoxelPlanet(astronomy, geography);

        /// Round 37: the Wheel-driven geography (null: none, the round 36 body).
        public PlanetGeography Geo { get; }

        private VoxelPlanet(VoxelAstronomy.Data astronomy, bool geography)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Board = BrickTerrain.Round10Board();
            BoardGrid = new BrickWalkGrid(Board, BrickTerrain.Round10ColumnsList());
            Procedural = true;
            Top = ScaledTop;
            Astronomy = astronomy ?? throw new ArgumentNullException(nameof(astronomy));
            Lens = astronomy.Profile ?? throw new ArgumentException("the astronomy data has no world profile");
            EqRadius = Lens.RimRadius;        // a semi-axis: axis to rim
            PolarRadius = Lens.PoleHeight;    // a semi-axis: centre to pole
            BoundingRadius = Lens.BoundingRadius;
            FrameRadius = Math.Max(BoundingRadius, astronomy.TorusDrawn ? astronomy.TorusOuterRadius : 0.0);
            EnclosingExp = SmallestEnclosingExp(2 * Math.Max(EqRadius, PolarRadius));
            BoardBase = (int)Math.Floor(PolarRadius + 0.5) - 3;
            BodyLabel = $"PROVISIONAL scaled body: {SizeText} (the Astronomical Model's working values, not canon), 1 m cubes at x1";
            HeuristicDmPerMetre = 9.8;
            _bx0 = Board.MinX + BoardShiftX; _bx1 = Board.MaxX + BoardShiftX;
            _by0 = Board.MinY + BoardBase; _by1 = Board.MaxY + BoardBase;
            _bz0 = Board.MinZ + BoardShiftZ; _bz1 = Board.MaxZ + BoardShiftZ;
            if (geography) Geo = new PlanetGeography();
            BuildMs = watch.Elapsed.TotalMilliseconds;
        }

        /// Round 37: how far the geography lifts the surface (metres, along the outward normal) over a level-k plan point of the northern
        /// face (y > 0); 0 on the southern face, at sea, without geography. A POINT sample: the smooth true surface (the shaped meshes'
        /// guide, the camera's clearance). The cubes themselves use GeoColumn.
        public double GeoLift(int k, double px, double py, double pz) => Geo == null || py <= 0.0 ? 0.0 : Geo.Cell(k, px, pz).Height;

        /// Round 37 review: the geography a level-k cube takes - the sample at its top-view FOOTPRINT's centre, the very point its
        /// column's floor is set from (ShapeFloor reads SurfaceAlong there), so all four cubes of a footprint share one lift and one
        /// biome and the occupancy (ShapeSolid) can never disagree with the drawn floor. b6 lifted each cube by its own centre's sample:
        /// where the lift fell by more than ~3 cubes inside one footprint (cliffs, lake edges) the column's drawn top stood on an AIR
        /// cube, the round 36 guard then (rightly) dropped its walls, and the shell's inside showed through.
        public PlanetGeography.Cached GeoColumn(int k, int x, int y, int z)
        {
            if (Geo == null || y < 0) return default;
            VoxelViews.ToView(VoxelView.Top, x, y, z, out int a, out int b, out int _);
            VoxelViews.ColumnOf(a, b, out int c, out int r);
            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
            double s = CubeEdge(k);
            return Geo.Cell(k, ac * s, bc * s);
        }

        public double GeoLiftColumn(int k, int x, int y, int z) => Geo == null || y < 0 ? 0.0 : GeoColumn(k, x, y, z).Height;

        /// Round 37 review: the most cubes a side wall may hang below its column's floor toward a neighbour's lower floor (or a ring
        /// seam's other ground) on the geography's body - its cliffs and seams can step far more than ColumnDepthCubes (b6 left the
        /// rest of such a wall undrawn and the inside showed). Round 36's body keeps ColumnDepthCubes exactly.
        public const int MaxWallCubes = 512;

        /// Round 37 review: the height (metres above the equator plane) of the drawn ground over plan point (x, z) at level k, by the
        /// floors' own rule - the Top view column's footprint centre, SurfaceAlong at level k - without the rounding to whole cubes.
        /// NaN where the Top view has no column there (off the body, or where another view's domain holds the surface).
        public double GroundOver(int k, double x, double z)
        {
            double s = CubeEdge(k);
            VoxelViews.ToView(VoxelView.Top, (int)Math.Floor(x / s), 0, (int)Math.Floor(z / s), out int a, out int b, out int _);
            VoxelViews.ColumnOf(a, b, out int c, out int r);
            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
            if (!SurfaceAlong(VoxelView.Top, ac * s, bc * s, out double U, out double nx, out double ny, out double nz, k)) return double.NaN;
            if (VoxelViews.PyramidOf(nx, ny, nz) != VoxelView.Top) return double.NaN;
            return U;
        }

        public static int SmallestEnclosingExp(double diameter)
        {
            int m = 0;
            while ((double)(1L << m) < diameter) m++;
            return m;
        }

        /// Round 33: the body's size in words, computed from its semi-axes (never typed): the pilot "a sphere of radius 240 m"; the
        /// scaled body "a lens 32,000 km across the rim and 20,141 km pole to pole" (from the data).
        public string SizeText => Lens == null
            ? $"a sphere of radius {EqRadius.ToString("0", CultureInfo.InvariantCulture)} m"
            : $"a lens {(2 * EqRadius / 1000).ToString("#,0", CultureInfo.InvariantCulture)} km across the rim and {(2 * PolarRadius / 1000).ToString("#,0", CultureInfo.InvariantCulture)} km pole to pole";

        public VoxelPlanet()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Board = BrickTerrain.Round10Board();
            BoardGrid = new BrickWalkGrid(Board, BrickTerrain.Round10ColumnsList());
            Procedural = false;
            Top = TopLevel;
            EqRadius = PolarRadius = Radius;
            BoundingRadius = Radius;
            FrameRadius = Radius;
            EnclosingExp = SmallestEnclosingExp(2.0 * Radius);
            BoardBase = BoardBaseY;
            BodyLabel = PilotLabel;
            HeuristicDmPerMetre = 7.0;
            _height = new int[256 * 256];
            _uMin = new int[256 * 256];
            for (int c = -128; c < 128; c++)
                for (int r = -128; r < 128; r++)
                {
                    VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
                    double h2 = (double)Radius * Radius - (double)ac * ac - (double)bc * bc;
                    int idx = (c + 128) * 256 + (r + 128);
                    _height[idx] = NoColumn;
                    if (h2 <= 0) continue;
                    double h = Math.Sqrt(h2);
                    if (Math.Abs(ac) < h && Math.Abs(bc) < h)
                    {
                        _height[idx] = (int)Math.Floor(h + 0.5);
                        _uMin[idx] = Math.Max(Math.Abs(ac), Math.Abs(bc)) - 2;
                    }
                }
            _bits = new ulong[Levels][];
            for (int k = 0; k < Levels; k++)
            {
                long n = Side(k);
                _bits[k] = new ulong[(n * n * n + 63) / 64];
            }
            FillLevel0();
            for (int k = 1; k < Levels; k++) FillCoarse(k);
            BuildMs = watch.Elapsed.TotalMilliseconds;
        }

        // ------------------------------------------------------------------ the lattice

        public static int Side(int k) => (2 * HalfBox) >> k;
        public static int Offset(int k) => HalfBox >> k;
        public static double CubeEdge(int k) => (double)(1L << k);
        /// Round 30: this body's half extent in level-k cubes (the octree box is [-OffsetOf(k), OffsetOf(k)) on each axis).
        public int OffsetOf(int k) => Procedural ? (int)(1L << (Top - k)) : Offset(k);

        private static long Index(int k, int x, int y, int z)
        {
            int o = Offset(k), n = Side(k);
            return ((long)(x + o) * n + (z + o)) * n + (y + o);
        }

        public static bool InBox(int k, int x, int y, int z)
        {
            int o = Offset(k);
            return x >= -o && x < o && y >= -o && y < o && z >= -o && z < o;
        }

        /// Occupancy of a level-k cube (indices in level-k units); outside the root box: air.
        public bool Solid(int k, int x, int y, int z)
        {
            if (Procedural) return SolidProc(k, x, y, z);
            if (!InBox(k, x, y, z)) return false;
            long i = Index(k, x, y, z);
            return (_bits[k][i >> 6] & (1UL << (int)(i & 63))) != 0;
        }

        private void Set(int k, int x, int y, int z)
        {
            long i = Index(k, x, y, z);
            _bits[k][i >> 6] |= 1UL << (int)(i & 63);
        }

        private void SetRun(int k, int x, int z, int y0, int y1) // inclusive
        {
            if (y1 < y0) return;
            long a = Index(k, x, y0, z), b = Index(k, x, y1, z);
            var bits = _bits[k];
            for (long i = a; i <= b;)
            {
                if ((i & 63) == 0 && i + 63 <= b) { bits[i >> 6] = ulong.MaxValue; i += 64; }
                else { bits[i >> 6] |= 1UL << (int)(i & 63); i++; }
            }
        }

        // ------------------------------------------------------------------ round 30: the scaled body's procedural occupancy

        /// THE scaled body's rule for a cube of any level k (nothing stored): the board's own cubes over its columns at level 0;
        /// over the board's box at levels 1..BoardMergeTopScaled the exact majority of the 8 children (as the pilot); elsewhere
        /// ShapeSolid, the body's shape sampled at level k itself.
        private bool SolidProc(int k, int x, int y, int z)
        {
            if (k < 0 || k > Top) return false;
            long o = 1L << (Top - k);
            if (x < -o || x >= o || y < -o || y >= o || z < -o || z >= o) return false;
            if (k == 0)
            {
                if (y >= BoardBase && IsBoardColumnOfCube(x, z)) return Board.IsSolid(x - BoardShiftX, y - BoardBase, z - BoardShiftZ);
                return ShapeSolid(0, x, y, z);
            }
            if (k <= BoardMergeTopScaled && TouchesBoardBox(k, x, y, z))
            {
                var key = (k, x, y, z);
                if (_boardMerged.TryGetValue(key, out bool m)) return m;
                int n = 0;
                for (int i = 0; i < 8; i++)
                {
                    Child(x, y, z, i, out int cx, out int cy, out int cz);
                    if (SolidProc(k - 1, cx, cy, cz)) n++;
                }
                m = n >= 4;
                _boardMerged[key] = m;
                return m;
            }
            return ShapeSolid(k, x, y, z);
        }

        /// Round 31: a level-k column (x, z) over the board's box footprint, at any height.
        private bool ColumnTouchesBoardXZ(int k, int x, int z)
        {
            long s = 1L << k;
            return (long)x * s <= _bx1 && ((long)x + 1) * s > _bx0 && (long)z * s <= _bz1 && ((long)z + 1) * s > _bz0;
        }

        /// Round 31, EVIDENCE ONLY: b6's board test and outline rule, so the self-test can render matched before/after frames of
        /// the overlay fix in one session. Never set by play; the default (false) is the fix.
        public static bool LegacyB6Overlay;

        /// Round 36 (the owner: "Let's try to fix those wall issues"): the ring path drew the side faces of a column's cubes below its
        /// floor without asking whether those cubes exist; at the sharp rim (camera levels 20 to 22) they hung outside the body as
        /// walls 8 or 9 cubes tall. True restores that old rule for this body (a comparison switch for the tests and the player's
        /// probe; never set by play). False (the default): a side face is drawn only on a cube the body contains.
        public bool LegacyAirSideFaces { get; set; }

        private bool TouchesBoardBox(int k, int x, int y, int z)
        {
            long s = 1L << k;
            return (long)x * s <= _bx1 && ((long)x + 1) * s > _bx0 && (long)y * s <= _by1 && ((long)y + 1) * s > _by0 && (long)z * s <= _bz1 && ((long)z + 1) * s > _bz0;
        }

        /// The body's shape at level k: a cube more than InteriorCubes of its own edges inside the surface is solid, more than
        /// ExteriorCubes outside is air; in the shell between, it is solid when some view's DOMAIN COLUMN holds it (the pilot's
        /// round 29 construction, generalised: a view's column over a footprint stands where the surface's normal points most along
        /// that view's axis; its floor is the surface height at the footprint centre, rounded to the level's cubes; it is solid for
        /// ColumnDepthCubes below that floor). Footprints are flat, so every footprint in a domain can be stood on.
        public bool ShapeSolid(int k, int x, int y, int z)
        {
            double s = CubeEdge(k);
            double px = (x + 0.5) * s, py = (y + 0.5) * s, pz = (z + 0.5) * s;
            double d = Depth(px, py, pz, out double gx, out double gy, out double gz) + GeoLiftColumn(k, x, y, z);   // round 37: the geography, by the column
            if (d > InteriorCubes * s) return true;
            if (d < -ExteriorCubes * s) return false;
            double gmax = Math.Max(Math.Abs(gx), Math.Max(Math.Abs(gy), Math.Abs(gz)));
            for (int vi = 0; vi < VoxelViews.Count; vi++)
            {
                var v = (VoxelView)vi;
                int axis = VoxelViews.Axis(v), sign = VoxelViews.Sign(v);
                double gv = axis == 0 ? gx : axis == 1 ? gy : gz;
                if (gv * sign <= 0 || Math.Abs(gv) < 0.45 * gmax) continue; // a view the surface here cannot belong to
                VoxelViews.ToView(v, x, y, z, out int a, out int b, out int u);
                VoxelViews.ColumnOf(a, b, out int c, out int r);
                int f = ShapeFloor(k, v, c, r);
                if (f == NoColumn) continue;
                if (u < f && u >= f - ColumnDepthCubes) return true;
            }
            return false;
        }

        /// Round 33: the approximate signed depth (metres, positive inside) of a point below the LENS's surface, and the outward unit
        /// normal there (gx, gy, gz: see SurfaceNormal). With r the distance from the spin axis and h = |y|:
        ///  - within the rim's cylinder (r <= rim): (Z(r) - h) n_z(r), the distance to the surface's tangent plane over r (Z the
        ///    profile's height, n_z the axial part of its unit normal; n_z >= 0.679 everywhere on the supplied profile, whose faces are
    ///    steepest, 47.2 degrees, about 14,000 km out, and 45.1 degrees at the rim);
        ///  - beyond it: within the wedge between the two faces' rim normals, minus the distance to the rim edge; outside the wedge,
        ///    minus the distance to that face's tangent plane at the rim (the two agree on the wedge's boundary).
        /// Round 30's oblate spheroid used (1 - F) / |grad F| of its quadric; a lens is not a quadric (it is not smooth at the rim).
        public double Depth(double px, double py, double pz, out double gx, out double gy, out double gz)
        {
            SurfaceNormal(px, py, pz, out gx, out gy, out gz);
            double r = Math.Sqrt(px * px + pz * pz), h = Math.Abs(py), R = Lens.RimRadius;
            if (r <= R)
            {
                Lens.NormalAt(r, out double _, out double nz);
                return (Lens.HeightAt(r) - h) * nz;
            }
            Lens.NormalAt(R, out double nrR, out double nzR);
            double dr = r - R;
            if (h * nrR <= dr * nzR) return -Math.Sqrt(dr * dr + h * h);
            return -(dr * nrR + h * nzR);
        }

        /// Round 33: the lens's OUTWARD UNIT NORMAL field, defined everywhere and never zero (the sole source of the scaled body's
        /// local up, through LocalUp). The rim is a crease: the faces meet the equator plane at 45 degrees, so the normal jumps by
        /// about 90 degrees across it, and every case is pinned:
        ///  - within the rim's cylinder (r <= rim): the profile's normal at r (interpolated between rows, unit), its axial part signed
        ///    by the side of the equator plane: y > 0 the northern face's, y < 0 the southern face's (the mirror);
        ///  - exactly on the equator plane (y == 0): the outward RADIAL direction, the bisector of the two faces' normals - so at the
        ///    rim edge itself the normal is radial; at the centre (r == 0, y == 0), +Y;
        ///  - beyond the rim's cylinder: inside the wedge between the two faces' rim normals, the direction from the rim edge to the
        ///    point (turning smoothly from one face's normal to the other's through the radial); outside the wedge, that face's rim
        ///    normal. Continuous everywhere off the equator plane's disc and off the axis.
        public void SurfaceNormal(double px, double py, double pz, out double nx, out double ny, out double nz)
        {
            if (Lens == null)
            {
                double l = Math.Sqrt(px * px + py * py + pz * pz);
                if (l < 1e-300) { nx = 0; ny = 1; nz = 0; return; }
                nx = px / l; ny = py / l; nz = pz / l;
                return;
            }
            double r = Math.Sqrt(px * px + pz * pz), R = Lens.RimRadius;
            double ux = r > 0 ? px / r : 1.0, uz = r > 0 ? pz / r : 0.0; // the outward radial (any one on the axis)
            double radial, axial;
            if (r <= R)
            {
                if (py == 0) { if (r == 0) { nx = 0; ny = 1; nz = 0; return; } radial = 1; axial = 0; }
                else
                {
                    Lens.NormalAt(r, out radial, out axial);
                    if (py < 0) axial = -axial;
                }
            }
            else
            {
                Lens.NormalAt(R, out double nrR, out double nzR);
                double dr = r - R, h = Math.Abs(py);
                if (h * nrR <= dr * nzR) { double l = Math.Sqrt(dr * dr + h * h); radial = dr / l; axial = py / l; }
                else { radial = nrR; axial = py < 0 ? -nzR : nzR; }
            }
            if (r == 0 && radial > 0) { radial = 0; axial = axial >= 0 ? 1 : -1; } // on the axis the profile's normal is axial anyway
            nx = radial * ux; ny = axial; nz = radial * uz;
        }

        /// Round 33: the lens surface's height above the equator plane at distance r (metres) from the spin axis: the profile's Z(r),
        /// linear between rows (NaN beyond the rim). The southern face is its mirror.
        public double SurfaceHeight(double r) => Lens.HeightAt(r);

        /// Round 33: where a ray (world metres; unit direction) first meets the IDEAL lens - the profile itself, not its cubes - and
        /// the surface normal there. Exact: each profile segment (linear between two rows, as HeightAt) is a cone frustum on each face,
        /// and the first crossing of any of them is the entry. Round 33 adjudication: b3 assumed the lens convex and searched its
        /// inside-ness for one maximum; the supplied profile steepens and then flattens toward the rim (not convex there), and a ray
        /// through that zone could be reported as a miss (a reviewer's ray from (17,000, -1,078, 0) km entered at 1,470.2 km). A point
        /// already inside answers t = 0. Used by the camera clearance rule (VoxelZoom.ClearDistance) and the self-test's ideal lens.
        public bool RayHitsBody(double ox, double oy, double oz, double dx, double dy, double dz, out double t, out double nx, out double ny, out double nz)
        {
            t = 0; nx = ny = nz = 0;
            double b = ox * dx + oy * dy + oz * dz, c = ox * ox + oy * oy + oz * oz - BoundingRadius * BoundingRadius, disc = b * b - c;
            if (disc < 0 || -b + Math.Sqrt(disc) < 0) return false;
            var L = Lens;
            double r0 = Math.Sqrt(ox * ox + oz * oz);
            if (r0 <= L.RimRadius && Math.Abs(oy) <= L.HeightAt(r0)) { SurfaceNormal(ox, oy, oz, out nx, out ny, out nz); return true; }
            double best = double.PositiveInfinity;
            for (int i = 0; i + 1 < L.Rows; i++)
            {
                double ra = L.R[i], rb = L.R[i + 1], s = (L.Z[i + 1] - L.Z[i]) / (rb - ra), cc = L.Z[i] - s * ra; // the face: y = cc + s r
                double tol = 1e-6 * Math.Max(1.0, rb);
                for (int face = 0; face < 2; face++)
                {
                    double sy = face == 0 ? 1.0 : -1.0, a0 = sy * oy - cc, a1 = sy * dy;               // a0 + a1 t = s r(t)
                    double qa = a1 * a1 - s * s * (dx * dx + dz * dz), qb = 2 * (a0 * a1 - s * s * (ox * dx + oz * dz)), qc = a0 * a0 - s * s * (ox * ox + oz * oz);
                    double t1, t2;
                    if (Math.Abs(qa) < 1e-14) // the ray parallel to the cone's side: one crossing (qa is dimensionless, of order 1)
                    {
                        if (Math.Abs(qb) < 1e-300) continue;
                        t1 = t2 = -qc / qb;
                    }
                    else
                    {
                        double dq = qb * qb - 4 * qa * qc;
                        if (dq < 0) { if (dq < -1e-9 * qb * qb) continue; dq = 0; }
                        double sq = Math.Sqrt(dq), q = -0.5 * (qb + (qb >= 0 ? sq : -sq));
                        t1 = q / qa; t2 = Math.Abs(q) > 0 ? qc / q : t1;
                    }
                    foreach (double tc in new[] { t1, t2 })
                    {
                        if (!(tc >= 0) || tc >= best) continue;
                        double x = ox + dx * tc, z = oz + dz * tc, r = Math.Sqrt(x * x + z * z);
                        if (r < ra - tol || r > rb + tol) continue;
                        if (Math.Abs((a0 + a1 * tc) - s * r) > tol * (1 + Math.Abs(s))) continue;   // the cone's own nappe, not its mirror
                        best = tc;
                    }
                }
            }
            if (double.IsPositiveInfinity(best)) return false;
            t = best;
            SurfaceNormal(ox + dx * t, oy + dy * t, oz + dz * t, out nx, out ny, out nz);
            return true;
        }

        /// The view whose domain a world point's surface normal belongs to (its dominant component; ties: y, then x, then z).
        public VoxelView NormalViewOf(double px, double py, double pz)
        {
            if (!Procedural) return VoxelViews.PyramidOf(px, py, pz);
            Depth(px, py, pz, out double gx, out double gy, out double gz);
            return VoxelViews.PyramidOf(gx, gy, gz);
        }

        /// The surface along view v's outward axis over the in-plane point (A, B) (metres): its height U >= 0 and the outward normal
        /// there (unnormalised). False where the body does not reach (A, B).
        public bool SurfaceAlong(VoxelView v, double A, double B, out double U, out double nx, out double ny, out double nz) =>
            SurfaceAlong(v, A, B, out U, out nx, out ny, out nz, -1);

        /// Round 37: the same at level k (k >= 0): the surface lifted by the geography along its normal (on the northern face), so the
        /// lift along the view's own axis is the lift over that axis's share of the unit normal (a domain column's axis is the normal's
        /// dominant one: the share is at least 1/sqrt 3). The domain columns' floors, the walk cells' floors and the drawn shell all
        /// read the surface here, so the drawn cubes, the hits and the hex grounding agree with the geography.
        public bool SurfaceAlong(VoxelView v, double A, double B, out double U, out double nx, out double ny, out double nz, int level)
        {
            VoxelViews.PointFromView(v, A, B, 0.0, out double x0, out double y0, out double z0);
            int axis = VoxelViews.Axis(v);
            U = 0; nx = ny = nz = 0;
            // Round 33, the lens: along the spin axis (top, bottom) the height is the profile's Z(r); along a side axis it is the
            // horizontal reach of the surface at that height: the largest r with Z(r) >= |y| (the profile inverted), less the other
            // horizontal coordinate. Both mirror the faces: the sign of the side is the view's own.
            if (axis == 1)
            {
                double r = Math.Sqrt(x0 * x0 + z0 * z0);
                if (r >= Lens.RimRadius) return false;
                U = Lens.HeightAt(r);
                if (U <= 0) return false;
            }
            else
            {
                double other = axis == 0 ? z0 : x0, reach = Lens.RadiusAtHeight(Math.Abs(y0));
                double q = reach * reach - other * other;
                if (q <= 0) return false;
                U = Math.Sqrt(q);
            }
            VoxelViews.PointFromView(v, A, B, U, out double px, out double py, out double pz);
            SurfaceNormal(px, py, pz, out nx, out ny, out nz);
            if (level >= 0 && Geo != null && py > 0.0)
            {
                double lift = Geo.Cell(level, px, pz).Height;
                if (lift > 0.0)
                {
                    double share = Math.Abs(axis == 0 ? nx : axis == 1 ? ny : nz) / Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    U += lift / Math.Max(0.5, share);
                }
            }
            return true;
        }

        /// The floor (u, in level-k cubes) of view v's domain column over footprint (c, r): the surface height along v at the
        /// footprint centre, rounded; NoColumn where that surface point's normal is not in v's domain or the body is not there.
        public int ShapeFloor(int k, VoxelView v, int c, int r)
        {
            double s = CubeEdge(k);
            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
            if (!SurfaceAlong(v, ac * s, bc * s, out double U, out double nx, out double ny, out double nz, k)) return NoColumn;
            if (VoxelViews.PyramidOf(nx, ny, nz) != v) return NoColumn;
            return (int)Math.Floor(U / s + 0.5);
        }

        /// A deterministic fingerprint of the procedural rule: occupancy at fixed sample cubes near the surface of every level.
        private string ProceduralDigest()
        {
            ulong h = 1469598103934665603UL;
            var rng = new Random(2430);
            for (int k = 0; k <= Top; k++)
            {
                double s = CubeEdge(k);
                for (int i = 0; i < 512; i++)
                {
                    // round 33: points of the lens (r = rim sin(th) out, the northern face for th < pi/2), moved dr along the normal
                    double th = rng.NextDouble() * Math.PI, ph = rng.NextDouble() * 2 * Math.PI, dr = (rng.NextDouble() - 0.5) * 12 * s;
                    double rr = Lens.RimRadius * Math.Sin(th), yy = (th < Math.PI / 2 ? 1 : -1) * Lens.HeightAt(rr);
                    double sx0 = rr * Math.Cos(ph), sz0 = rr * Math.Sin(ph);
                    SurfaceNormal(sx0, yy, sz0, out double gx, out double gy, out double gz);
                    double px = sx0 + gx * dr, py = yy + gy * dr, pz = sz0 + gz * dr;
                    bool solid = Solid(k, (int)Math.Floor(px / s), (int)Math.Floor(py / s), (int)Math.Floor(pz / s));
                    h ^= solid ? 0x9e3779b97f4a7c15UL : 0x632be59bd9b4e019UL; h *= 1099511628211UL;
                }
            }
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }

        public long SolidCount(int k)
        {
            if (Procedural) return -1; // nothing is stored: a count would be the whole body's (about 10^20 cubes at level 0)
            long n = 0;
            foreach (var w in _bits[k]) n += PopCount(w);
            return n;
        }

        private static int PopCount(ulong w)
        {
            int c = 0;
            while (w != 0) { w &= w - 1; c++; }
            return c;
        }

        /// The canonical octree parent (floor division on every axis, negatives included).
        public static void Parent(int x, int y, int z, out int px, out int py, out int pz) { px = x >> 1; py = y >> 1; pz = z >> 1; }

        public static void Child(int px, int py, int pz, int i, out int x, out int y, out int z)
        {
            x = 2 * px + (i & 1); y = 2 * py + ((i >> 1) & 1); z = 2 * pz + ((i >> 2) & 1);
        }

        public int SolidChildren(int k, int x, int y, int z)
        {
            int n = 0;
            for (int i = 0; i < 8; i++)
            {
                Child(x, y, z, i, out int cx, out int cy, out int cz);
                if (Solid(k - 1, cx, cy, cz)) n++;
            }
            return n;
        }

        // ------------------------------------------------------------------ the terrain rule (level 0) and the merges

        public int Height(int c, int r)
        {
            if (c < -128 || c >= 128 || r < -128 || r >= 128) return NoColumn;
            return _height[(c + 128) * 256 + (r + 128)];
        }

        public int UMin(int c, int r) => _uMin[(c + 128) * 256 + (r + 128)];

        /// Whether a TOP-view column is one of round 24's board columns.
        public bool IsBoardColumn(int c, int r) =>
            c - BoardColumnShift >= BrickTerrain.Round10MinColumn && c - BoardColumnShift <= BrickTerrain.Round10MaxColumn &&
            r - BoardRowShift >= BrickTerrain.Round10MinRow && r - BoardRowShift <= BrickTerrain.Round10MaxRow;

        public bool IsBoardColumnOfCube(int x, int z)
        {
            VoxelViews.ColumnOf(x, z, out int c, out int r);
            return IsBoardColumn(c, r);
        }

        public static BrickChunk BoardColumnOf(int c, int r) => new BrickChunk(c - BoardColumnShift, r - BoardRowShift);
        public static void PlanetColumnOf(BrickChunk board, out int c, out int r) { c = board.Column + BoardColumnShift; r = board.Row + BoardRowShift; }

        /// THE level-0 rule (also used to fill the stored grid): the board's own cubes above its base inside board columns,
        /// otherwise solid where some view's domain column holds the cube (uMin <= u < floor).
        public bool ExactSolid0(int x, int y, int z)
        {
            if (Procedural) return SolidProc(0, x, y, z);
            if (y >= BoardBaseY && IsBoardColumnOfCube(x, z))
                return Board.IsSolid(x - BoardShiftX, y - BoardBaseY, z - BoardShiftZ);
            for (int vi = 0; vi < VoxelViews.Count; vi++)
            {
                var v = (VoxelView)vi;
                VoxelViews.ToView(v, x, y, z, out int a, out int b, out int u);
                if (u < -3) continue;
                VoxelViews.ColumnOf(a, b, out int c, out int r);
                int h = Height(c, r);
                if (h == NoColumn) continue;
                if (u >= UMin(c, r) && u < h) return true;
            }
            return false;
        }

        private static double Near(int i, double s) => i >= 0 ? i * s : (-i - 1) * s;
        private static double Far(int i, double s) => i >= 0 ? (i + 1) * s : -i * s;

        /// For one y-line of level k at (x, z): the j range that is surely inside InnerBand, and the j range not surely outside OuterBand.
        private static void LineRanges(int k, int x, int z, out int iLo, out int iHi, out int cLo, out int cHi)
        {
            double s = CubeEdge(k);
            int o = Offset(k);
            iLo = 1; iHi = 0; cLo = 1; cHi = 0;
            double fx = Far(x, s), fz = Far(z, s), nx = Near(x, s), nz = Near(z, s);
            double q2 = InnerBand * InnerBand - fx * fx - fz * fz;
            if (q2 > 0)
            {
                int cq = (int)Math.Ceiling(Math.Sqrt(q2) / s);
                iLo = 1 - cq; iHi = cq - 2;
            }
            double w2 = OuterBand * OuterBand - nx * nx - nz * nz;
            if (w2 >= 0)
            {
                int fw = (int)Math.Floor(Math.Sqrt(w2) / s);
                cLo = Math.Max(-o, -fw - 1); cHi = Math.Min(o - 1, fw);
            }
            iLo = Math.Max(iLo, -o); iHi = Math.Min(iHi, o - 1);
        }

        private void FillLevel0()
        {
            int o = Offset(0);
            for (int x = -o; x < o; x++)
                for (int z = -o; z < o; z++)
                {
                    LineRanges(0, x, z, out int iLo, out int iHi, out int cLo, out int cHi);
                    if (iLo <= iHi) SetRun(0, x, z, iLo, iHi);
                    for (int y = cLo; y <= cHi; y++)
                    {
                        if (y >= iLo && y <= iHi) continue;
                        if (ExactSolid0(x, y, z)) Set(0, x, y, z);
                    }
                }
        }

        private void FillCoarse(int k)
        {
            int o = Offset(k);
            for (int x = -o; x < o; x++)
                for (int z = -o; z < o; z++)
                {
                    LineRanges(k, x, z, out int iLo, out int iHi, out int cLo, out int cHi);
                    if (iLo <= iHi) SetRun(k, x, z, iLo, iHi);
                    for (int y = cLo; y <= cHi; y++)
                    {
                        if (y >= iLo && y <= iHi) continue;
                        if (SolidChildren(k, x, y, z) >= 4) Set(k, x, y, z);
                    }
                }
        }

        /// The terrain kind of a level-0 cube (the board's own kinds; planet cubes are open ground on top, rock below).
        public BrickTerrainKind KindOf0(int x, int y, int z)
        {
            if (y >= BoardBase && IsBoardColumnOfCube(x, z) && Board.TryGetKind(new BrickCube(x - BoardShiftX, y - BoardBase, z - BoardShiftZ), out var kind))
                return kind;
            return BrickTerrainKind.Ground;
        }

        // ------------------------------------------------------------------ cells

        /// Round 30: 28 bits each for column and row (round 29's 13 would collide millions of cubes out on the scaled body).
        private static long ColumnKey(int k, VoxelView v, int c, int r) =>
            ((long)k << 59) | ((long)v << 56) | ((long)(c + (1 << 27)) << 28) | (long)(r + (1 << 27));

        /// The floors (u of the faces a hex stands on) of one column of one view at level k, lowest first. Level 0: walk cells
        /// (round 24's rule; on the board round 24's own cells). Level 1+: the coarse hex over the footprint, if any (one floor).
        public int[] FloorsOf(int k, VoxelView v, int c, int r)
        {
            long key = ColumnKey(k, v, c, r);
            if (_floors.TryGetValue(key, out var f)) return f;
            f = ComputeFloors(k, v, c, r);
            if (Procedural && _floors.Count >= CacheBound) { _floors.Clear(); _links.Clear(); CacheClears++; }
            _floors[key] = f;
            return f;
        }

        public bool IsCell(VoxelCellId id)
        {
            foreach (int f in FloorsOf(id.Level, id.View, id.Column, id.Row)) if (f == id.Floor) return true;
            return false;
        }

        private static readonly int[] NoFloors = new int[0];

        private int[] ComputeFloors(int k, VoxelView v, int c, int r)
        {
            if (k == 0 && v == VoxelView.Top && IsBoardColumn(c, r))
            {
                var cells = BoardGrid.CellsIn(BoardColumnOf(c, r));
                var list = new int[cells.Count];
                for (int i = 0; i < cells.Count; i++) list[i] = cells[i].Floor + BoardBase;
                return list;
            }
            if (Procedural) return ComputeFloorsProc(k, v, c, r);
            double s = CubeEdge(k);
            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
            double A = ac * s, B = bc * s;
            double h2 = (double)Radius * Radius - A * A - B * B;
            if (h2 <= 0) return NoFloors;
            double H = Math.Sqrt(h2);
            // Level 0 reaches DomainMargin0 past the view's pyramid edge (walk cells on both sides of a seam); coarse hexes keep to it.
            double margin = k == 0 ? DomainMargin0 : 0.0;
            if (Math.Abs(A) > H + margin || Math.Abs(B) > H + margin) return NoFloors;
            int guess = (int)Math.Floor(H / s);
            int hi = guess + 6, lo = guess - 9;
            if (k == 0)
            {
                var found = new List<int>();
                for (int fl = lo; fl <= hi; fl++) if (Standable0(v, c, r, fl)) found.Add(fl);
                return found.Count == 0 ? NoFloors : found.ToArray();
            }
            // Coarse: each column's top (highest solid with air above) in the window; the floor is the highest top.
            int top = int.MinValue, low = int.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                VoxelViews.FootprintCube(c, r, i, out int a, out int b);
                int t = ColumnTop(k, v, a, b, lo - 1, hi);
                if (t == int.MinValue) return NoFloors;
                top = Math.Max(top, t); low = Math.Min(low, t);
            }
            if (top - low > 2) return NoFloors;
            return new[] { top + 1 };
        }

        /// Round 30, the scaled body: the walk cells (level 0) or the coarse hex (level k) over a footprint, searched around the
        /// body's surface height along the view; a view's cells are looked for only where the surface faces it within ~63 degrees.
        private int[] ComputeFloorsProc(int k, VoxelView v, int c, int r)
        {
            double s = CubeEdge(k);
            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
            if (!SurfaceAlong(v, ac * s, bc * s, out double U, out double nx, out double ny, out double nz, k)) return NoFloors;
            int axis = VoxelViews.Axis(v);
            double nv = Math.Abs(axis == 0 ? nx : axis == 1 ? ny : nz), nn = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nv < 0.45 * nn) return NoFloors;
            int guess = (int)Math.Floor(U / s + 0.5);
            bool nearBoard = k <= BoardMergeTopScaled && FootprintNearBoard(k, v, c, r);
            int lo = guess - (nearBoard ? 9 : 4), hi = guess + (nearBoard ? 9 : 4);
            if (k == 0)
            {
                var found = new List<int>();
                for (int fl = lo; fl <= hi; fl++) if (Standable0(v, c, r, fl)) found.Add(fl);
                return found.Count == 0 ? NoFloors : found.ToArray();
            }
            int top = int.MinValue, low = int.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                VoxelViews.FootprintCube(c, r, i, out int a, out int b);
                int t = ColumnTop(k, v, a, b, lo - 1, hi);
                if (t == int.MinValue) return NoFloors;
                top = Math.Max(top, t); low = Math.Min(low, t);
            }
            if (top - low > 2) return NoFloors;
            return new[] { top + 1 };
        }

        private bool FootprintNearBoard(int k, VoxelView v, int c, int r)
        {
            if (v != VoxelView.Top) return false;
            double s = CubeEdge(k);
            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
            double x = ac * s, z = bc * s;
            return x >= _bx0 - 4 * s && x <= _bx1 + 4 * s && z >= _bz0 - 4 * s && z <= _bz1 + 4 * s;
        }

        /// Round 31: the exposed top (a solid cube with air right above it) of one column nearest u0 within +-window cubes; the
        /// nearer wins, the lower on a tie; MinValue if none. `hidden` (the cutaway, a view) counts as air, as in the drawn ground.
        public int ColumnTopNear(int k, VoxelView v, int a, int b, int u0, int window, Func<int, int, int, bool> hidden = null)
        {
            bool S(int u)
            {
                VoxelViews.FromView(v, a, b, u, out int x, out int y, out int z);
                return Solid(k, x, y, z) && (hidden == null || !hidden(x, y, z));
            }
            for (int d = 0; d <= window; d++)
            {
                for (int side = 0; side < (d == 0 ? 1 : 2); side++)
                {
                    int u = side == 0 ? u0 - d : u0 + d;
                    if (!S(u) || S(u + 1)) continue;
                    return u;
                }
            }
            return int.MinValue;
        }

        public const int OutlineWindow = 8;

        /// Round 31 (the owner: "the hex grid ... floating above ... one block higher"): a hex's outline laid on the cubes under
        /// it. Each hexagon edge is split exactly where it crosses a cube-column boundary of the hex's level, so every piece lies
        /// over ONE column and sits on that column's exposed top nearest the hex's floor (ColumnTopNear, +-OutlineWindow): it
        /// follows the terrain's steps without floating over a lower column or cutting into a higher one. A column with no exposed
        /// top in the window gets no piece (a gap, never a float). b6 drew 6 equal pieces per edge, each at the top found under
        /// its midpoint in [Floor - 6, Floor + 2] (and level 0 flat on the floor).
        public void HexOutlinePieces(VoxelCellId id, List<VoxelOutlinePiece> pieces, Func<int, int, int, bool> hidden = null)
        {
            VoxelViews.FootprintCentre(id.Column, id.Row, out int ac, out int bc);
            double[] da = VoxelViews.HexCornerA, db = VoxelViews.HexCornerB;
            var cuts = new List<double>(10);
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                double a0 = ac + da[i], b0 = bc + db[i], a1 = ac + da[j], b1 = bc + db[j];
                cuts.Clear(); cuts.Add(0.0); cuts.Add(1.0);
                AddCuts(a0, a1, cuts); AddCuts(b0, b1, cuts);
                cuts.Sort();
                for (int q = 0; q + 1 < cuts.Count; q++)
                {
                    double t0 = cuts[q], t1 = cuts[q + 1];
                    if (t1 - t0 < 1e-9) continue;
                    double tm = 0.5 * (t0 + t1);
                    int ca = (int)Math.Floor(a0 + (a1 - a0) * tm), cb = (int)Math.Floor(b0 + (b1 - b0) * tm);
                    int top = ColumnTopNear(id.Level, id.View, ca, cb, id.Floor - 1, OutlineWindow, hidden);
                    if (top == int.MinValue) continue;
                    pieces.Add(new VoxelOutlinePiece(a0 + (a1 - a0) * t0, b0 + (b1 - b0) * t0, a0 + (a1 - a0) * t1, b0 + (b1 - b0) * t1, top));
                }
            }
        }

        private static void AddCuts(double v0, double v1, List<double> cuts)
        {
            if (Math.Abs(v1 - v0) < 1e-12) return;
            int lo = (int)Math.Ceiling(Math.Min(v0, v1)), hi = (int)Math.Floor(Math.Max(v0, v1));
            for (int m = lo; m <= hi; m++)
            {
                double t = (m - v0) / (v1 - v0);
                if (t > 1e-9 && t < 1 - 1e-9) cuts.Add(t);
            }
        }

        /// Round 31: whether a hex lies inside the finest drawn ring round (cx, cy, cz): its four footprint cubes at its floor
        /// within (ringCubes - marginCubes) of its level's cubes of the centre. The scaled body's grid outlines are drawn only
        /// there, so a hex is never laid over a coarser ring's cubes (b6 drew them up to 12 cubes past it after a pan).
        public bool HexInRing(VoxelCellId id, double cx, double cy, double cz, double ringCubes, double marginCubes = 2.0)
        {
            double s = CubeEdge(id.Level), r = (ringCubes - marginCubes) * s;
            for (int i = 0; i < 4; i++)
            {
                VoxelViews.FootprintCube(id.Column, id.Row, i, out int a, out int b);
                VoxelViews.PointFromView(id.View, (a + 0.5) * s, (b + 0.5) * s, (id.Floor - 0.5) * s, out double x, out double y, out double z);
                double dx = x - cx, dy = y - cy, dz = z - cz;
                if (dx * dx + dy * dy + dz * dz > r * r) return false;
            }
            return true;
        }

        /// The highest solid cube (u) with air right above it in one cube column of a view, within [lo, hi]; MinValue if none.
        public int ColumnTop(int k, VoxelView v, int a, int b, int lo, int hi)
        {
            for (int u = hi; u >= lo; u--)
            {
                VoxelViews.FromView(v, a, b, u, out int x, out int y, out int z);
                if (!Solid(k, x, y, z)) continue;
                VoxelViews.FromView(v, a, b, u + 1, out int x2, out int y2, out int z2);
                return Solid(k, x2, y2, z2) ? int.MinValue : u;
            }
            return int.MinValue;
        }

        private bool SolidInView(int k, VoxelView v, int a, int b, int u)
        {
            VoxelViews.FromView(v, a, b, u, out int x, out int y, out int z);
            return Solid(k, x, y, z);
        }

        /// Round 24's IsStandable, in a view: all four footprint columns solid at u = f - 1 and Headroom air from f up.
        public bool Standable0(VoxelView v, int c, int r, int f)
        {
            for (int i = 0; i < 4; i++)
            {
                VoxelViews.FootprintCube(c, r, i, out int a, out int b);
                if (!SolidInView(0, v, a, b, f - 1)) return false;
                for (int u = f; u < f + Headroom; u++) if (SolidInView(0, v, a, b, u)) return false;
            }
            return true;
        }

        public bool IsBoardCell(VoxelCellId id) => id.Level == 0 && id.View == VoxelView.Top && IsBoardColumn(id.Column, id.Row);

        public static VoxelCellId FromBoard(WalkCell cell)
        {
            PlanetColumnOf(cell.Column, out int c, out int r);
            return new VoxelCellId(0, VoxelView.Top, c, r, cell.Floor + BoardBaseY);
        }

        public static WalkCell ToBoard(VoxelCellId id) => new WalkCell(BoardColumnOf(id.Column, id.Row), id.Floor - BoardBaseY);

        /// Round 30: the board cell <-> this body's cell (the board sits at this body's north pole, BoardBase).
        public VoxelCellId FromBoardCell(WalkCell cell)
        {
            PlanetColumnOf(cell.Column, out int c, out int r);
            return new VoxelCellId(0, VoxelView.Top, c, r, cell.Floor + BoardBase);
        }

        public WalkCell ToBoardCell(VoxelCellId id) => new WalkCell(BoardColumnOf(id.Column, id.Row), id.Floor - BoardBase);

        /// The floor centre of a hex, in world metres.
        public static void FloorPoint(VoxelCellId id, out double x, out double y, out double z)
        {
            double s = CubeEdge(id.Level);
            VoxelViews.FootprintCentre(id.Column, id.Row, out int ac, out int bc);
            VoxelViews.PointFromView(id.View, ac * s, bc * s, id.Floor * s, out x, out y, out z);
        }

        /// The chunk under a hex: the top two cubes of each of its four columns (level-k cube indices), up to 8, all solid.
        public List<(int x, int y, int z)> ChunkCubes(VoxelCellId id)
        {
            var list = new List<(int, int, int)>(8);
            int k = id.Level;
            for (int i = 0; i < 4; i++)
            {
                VoxelViews.FootprintCube(id.Column, id.Row, i, out int a, out int b);
                int top;
                if (k == 0) top = id.Floor - 1;
                else top = ColumnTop(k, id.View, a, b, id.Floor - 5, id.Floor - 1);
                if (top == int.MinValue) continue;
                for (int u = top; u >= top - 1; u--)
                {
                    VoxelViews.FromView(id.View, a, b, u, out int x, out int y, out int z);
                    if (Solid(k, x, y, z)) list.Add((x, y, z));
                    else break;
                }
            }
            return list;
        }

        /// OWNERSHIP of a level-k surface cube: the hex whose chunk holds it, looked for in the cube's own pyramid view first, then
        /// Top, Bottom, X+, X-, Z+, Z-; failing that, the hex standing over its column. Null: no hex owns it.
        public VoxelCellId? CellOfCube(int k, int x, int y, int z)
        {
            if (!Solid(k, x, y, z)) return null;
            double s = CubeEdge(k);
            var first = NormalViewOf((x + 0.5) * s, (y + 0.5) * s, (z + 0.5) * s);
            for (int pass = 0; pass < 2; pass++)
                for (int vi = -1; vi < VoxelViews.Count; vi++)
                {
                    var v = vi < 0 ? first : (VoxelView)vi;
                    if (vi >= 0 && v == first) continue;
                    VoxelViews.ToView(v, x, y, z, out int a, out int b, out int u);
                    if (Procedural && u < -3) continue; // a view on the cube's far side of the body (its columns are the body's width away)
                    VoxelViews.ColumnOf(a, b, out int c, out int r);
                    var floors = FloorsOf(k, v, c, r);
                    if (pass == 0)
                    {
                        foreach (int f in floors)
                        {
                            var id = new VoxelCellId(k, v, c, r, f);
                            foreach (var q in ChunkCubes(id)) if (q.x == x && q.y == y && q.z == z) return id;
                        }
                    }
                    else
                    {
                        foreach (int f in floors)
                        {
                            if (f - 1 < u) continue;
                            bool run = true;
                            for (int w = u; w <= f - 1 && run; w++) run = SolidInView(k, v, a, b, w);
                            if (run) return new VoxelCellId(k, v, c, r, f);
                        }
                    }
                }
            return null;
        }

        /// POINTING: the hex lying on one face of a cube (the face's outward axis is a view's up, the cube the top of that hex's
        /// column there). At a seam corner one 2 x 2 x 2 chunk can carry two hexes, one on its top faces and one on its side faces;
        /// the face pointed at says which. Null when no hex lies on that face (then CellOfCube, the owner, answers).
        public VoxelCellId? HexOnFace(int k, int x, int y, int z, int nx, int ny, int nz)
        {
            if (!Solid(k, x, y, z)) return null;
            int axis = nx != 0 ? 0 : ny != 0 ? 1 : nz != 0 ? 2 : -1;
            if (axis < 0) return null;
            var v = VoxelViews.Of(axis, nx + ny + nz);
            VoxelViews.ToView(v, x, y, z, out int a, out int b, out int u);
            VoxelViews.ColumnOf(a, b, out int c, out int r);
            foreach (int f in FloorsOf(k, v, c, r))
            {
                int top = k == 0 ? f - 1 : ColumnTop(k, v, a, b, f - 5, f - 1);
                if (top == u) return new VoxelCellId(k, v, c, r, f);
            }
            return null;
        }

        /// ACROSS SCALES: the level-(k+1) hex that owns the level-(k+1) cube holding this hex's floor centre (taken half a level-k
        /// cube below the floor, along the hex's own view). Floor division settles a centre on a shared face: the +a side.
        public VoxelCellId? CoarseOwner(VoxelCellId id)
        {
            if (id.Level >= Top) return null;
            double s = CubeEdge(id.Level);
            VoxelViews.FootprintCentre(id.Column, id.Row, out int ac, out int bc);
            VoxelViews.PointFromView(id.View, ac * s, bc * s, (id.Floor - 0.5) * s, out double x, out double y, out double z);
            double S = CubeEdge(id.Level + 1);
            int cx = (int)Math.Floor(x / S), cy = (int)Math.Floor(y / S), cz = (int)Math.Floor(z / S);
            // The majority merge can leave the level-(k+1) cube there air (the fine top layer was the thin part): then the solid one
            // below it along the hex's own view (at most two steps).
            VoxelViews.Up(id.View, out int ux, out int uy, out int uz);
            for (int i = 0; i < 3; i++)
            {
                if (Solid(id.Level + 1, cx - ux * i, cy - uy * i, cz - uz * i)) return CellOfCube(id.Level + 1, cx - ux * i, cy - uy * i, cz - uz * i);
            }
            return null;
        }

        /// Whether a level-k hex's footprint straddles two level-(k+1) cubes: every hex of an odd row does (its footprint starts one
        /// cube into a level-(k+1) cube), and its centre then lies exactly on their shared face (an even corner coordinate).
        public static bool StraddlesCoarseCubes(VoxelCellId id)
        {
            VoxelViews.FootprintCentre(id.Column, id.Row, out int ac, out int _);
            return (ac & 1) == 0;
        }

        // ------------------------------------------------------------------ links (level 0)

        public IReadOnlyList<VoxelLink> LinksFrom(VoxelCellId id)
        {
            if (id.Level != 0) throw new ArgumentException("walk links are level 0 only");
            var key = id;
            if (_links.TryGetValue(key, out var cached)) return cached;
            var list = new List<VoxelLink>();
            if (IsCell(id))
            {
                foreach (var n in VoxelViews.Neighbours(id.Column, id.Row))
                    foreach (int f in FloorsOf(0, id.View, n.Column, n.Row))
                    {
                        var to = new VoxelCellId(0, id.View, n.Column, n.Row, f);
                        if (TryLink(id, to, false, out var link)) list.Add(link);
                    }
                FloorPoint(id, out double px, out double py, out double pz);
                int axis = VoxelViews.Axis(id.View);
                double[] p = { px, py, pz };
                for (int other = 0; other < 3; other++)
                {
                    if (other == axis) continue;
                    double d = SeamDistance(p, axis, other);
                    if (d > SeamZone + SeamReach) continue;
                    var v2 = VoxelViews.Of(other, p[other] >= 0 ? 1 : -1);
                    VoxelViews.PointToView(v2, px, py, pz, out double A, out double B, out double U);
                    VoxelViews.ColumnOf((int)Math.Floor(A), (int)Math.Floor(B), out int c0, out int r0);
                    for (int dc = -2; dc <= 2; dc++)
                        for (int dr = -2; dr <= 2; dr++)
                            foreach (int f in FloorsOf(0, v2, c0 + dc, r0 + dr))
                            {
                                if (Math.Abs(f - U) > 4.5) continue;
                                var to = new VoxelCellId(0, v2, c0 + dc, r0 + dr, f);
                                if (TryLink(id, to, true, out var link)) list.Add(link);
                            }
                }
                list.Sort((x, y) => x.To.CompareTo(y.To));
            }
            var result = list.ToArray();
            if (Procedural && _links.Count >= CacheBound) { _links.Clear(); CacheClears++; }
            _links[key] = result;
            return result;
        }

        /// The distance (metres) of a point from the seam between the views of two axes. The pilot (a sphere): round 29's
        /// (| |p_i| - |p_j| |) / sqrt 2. The scaled body: the same seam generalised to the spheroid, where the surface normal's
        /// two components are equal: | |p_i|/S_i^2 - |p_j|/S_j^2 | / sqrt(1/S_i^4 + 1/S_j^4) (S the semi-axes).
        public double SeamDistance(double[] p, int i, int j)
        {
            if (!Procedural) return Math.Abs(Math.Abs(p[i]) - Math.Abs(p[j])) / Math.Sqrt(2.0);
            // Round 33, the lens (round 30's spheroid formula does not apply): the seam between two views is where the surface
            // normal's components along their axes are equal in size.
            //  - two side views (x and z): the normal's horizontal part is radial, so the seam is the vertical plane |x| = |z|;
            //  - the top and the bottom (one axis): they meet at the rim's crease, so the distance to the rim's circle;
            //  - the top or bottom against a side view: |n_y| = |n_x| holds only from about 74 percent of the way out (where the faces
            //    pass 45 degrees; at most 47.2), within some 22 degrees of that side's axis: |g| / |grad g| for g = |n_y| - |n_side|
            //    (central differences of the normal field over a step of max(1 m, 1e-6 r)).
            double r = Math.Sqrt(p[0] * p[0] + p[2] * p[2]);
            if (i == j) return i == 1 ? Math.Sqrt((r - Lens.RimRadius) * (r - Lens.RimRadius) + p[1] * p[1]) : Math.Abs(p[i]);
            if (i != 1 && j != 1) return Math.Abs(Math.Abs(p[i]) - Math.Abs(p[j])) / Math.Sqrt(2.0);
            int side = i == 1 ? j : i;
            double G(double qx, double qy, double qz)
            {
                SurfaceNormal(qx, qy, qz, out double nx, out double ny, out double nz);
                return Math.Abs(ny) - Math.Abs(side == 0 ? nx : nz);
            }
            double step = Math.Max(1.0, 1e-6 * r), g0 = G(p[0], p[1], p[2]);
            double gx = (G(p[0] + step, p[1], p[2]) - G(p[0] - step, p[1], p[2])) / (2 * step);
            double gy = (G(p[0], p[1] + step, p[2]) - G(p[0], p[1] - step, p[2])) / (2 * step);
            double gz = (G(p[0], p[1], p[2] + step) - G(p[0], p[1], p[2] - step)) / (2 * step);
            double grad = Math.Sqrt(gx * gx + gy * gy + gz * gz);
            return grad < 1e-300 ? double.MaxValue : Math.Abs(g0) / grad;
        }

        /// The local up (unit) and the height above the surface (metres) at a point: the pilot measures both along the radius
        /// (round 29); the scaled body along the lens's surface normal (round 33: SurfaceNormal, defined and unit everywhere,
        /// including on and beyond the rim), the height from Depth.
        public void LocalUp(double x, double y, double z, out double ux, out double uy, out double uz, out double height)
        {
            if (!Procedural)
            {
                double r = Math.Sqrt(x * x + y * y + z * z);
                ux = x / r; uy = y / r; uz = z / r; height = r;
                return;
            }
            double d = Depth(x, y, z, out double gx, out double gy, out double gz);
            double g = Math.Sqrt(gx * gx + gy * gy + gz * gz);
            ux = gx / g; uy = gy / g; uz = gz / g; height = -d;
        }

        public static double Dist(VoxelCellId a, VoxelCellId b)
        {
            FloorPoint(a, out double ax, out double ay, out double az);
            FloorPoint(b, out double bx, out double by, out double bz);
            return Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by) + (az - bz) * (az - bz));
        }

        /// THE link rule (symmetric in its two cells; the cost is the destination's terrain rate times the step's length).
        public bool TryLink(VoxelCellId a, VoxelCellId b, bool crossView, out VoxelLink link)
        {
            link = default;
            if (a == b || !IsCell(a) || !IsCell(b)) return false;
            if (IsBoardCell(a) && IsBoardCell(b))
            {
                var w = BoardGrid.Classify(ToBoardCell(a), ToBoardCell(b));
                if (!w.IsWalk) return false;
                link = new VoxelLink(b, w.CostTenths * 2, false, true);
                return true;
            }
            FloorPoint(a, out double ax, out double ay, out double az);
            FloorPoint(b, out double bx, out double by, out double bz);
            double dx = bx - ax, dy = by - ay, dz = bz - az;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (d > (crossView ? SeamReach : 3.5)) return false;
            // rise along the local down: the pilot's radius (round 29); the scaled body's surface normal (round 29's F6 list)
            LocalUp(ax, ay, az, out double uax, out double uay, out double uaz, out double ra);
            LocalUp(bx, by, bz, out double ubx, out double uby, out double ubz, out double rb);
            if (Math.Abs(rb - ra) > MaxRise) return false;
            if (crossView)
            {
                int ia = VoxelViews.Axis(a.View), ib = VoxelViews.Axis(b.View);
                double[] pa = { ax, ay, az }, pb = { bx, by, bz };
                double da = SeamDistance(pa, ia, ib);
                double db = SeamDistance(pb, ia, ib);
                if (Math.Min(da, db) > SeamZone) return false;
            }
            // The step's path, lifted along the local up at each end, through air only.
            double sx = ax + uax * ClearLift, sy = ay + uay * ClearLift, sz = az + uaz * ClearLift;
            double ex = bx + ubx * ClearLift, ey = by + uby * ClearLift, ez = bz + ubz * ClearLift;
            int samples = Math.Max(4, (int)Math.Ceiling(d / 0.2));
            for (int i = 0; i <= samples; i++)
            {
                double t = (double)i / samples;
                int qx = (int)Math.Floor(sx + (ex - sx) * t), qy = (int)Math.Floor(sy + (ey - sy) * t), qz = (int)Math.Floor(sz + (ez - sz) * t);
                if (Solid(0, qx, qy, qz)) return false;
            }
            int tenths = BrickTerrainCosts.TenthsFor(TerrainOf(b));
            link = new VoxelLink(b, (int)Math.Round(tenths * Math.Max(2.0, d)), a.View != b.View, false);
            return true;
        }

        /// The terrain a level-0 cell stands on (round 24's TerrainOf on the board; open ground elsewhere).
        public BrickTerrainKind TerrainOf(VoxelCellId id) => IsBoardCell(id) ? BoardGrid.TerrainOf(ToBoardCell(id)) : BrickTerrainKind.Ground;

        public int CostDm(VoxelCellId from, VoxelCellId to)
        {
            foreach (var l in LinksFrom(from)) if (l.To == to) return l.CostDm;
            return -1;
        }

        /// Whether a level-0 cell is a SEAM cell: it has a link to a cell of another view.
        public bool OnSeam(VoxelCellId id)
        {
            if (id.Level != 0) return false;
            foreach (var l in LinksFrom(id)) if (l.CrossView) return true;
            return false;
        }

        /// The level-0 walk cell nearest a world point (searching the point's view first, then the others), within maxDist.
        public VoxelCellId? NearestCell0(double x, double y, double z, double maxDist = 8.0)
        {
            VoxelCellId? best = null;
            double bestD = maxDist;
            foreach (var v in VoxelViews.All)
            {
                VoxelViews.PointToView(v, x, y, z, out double A, out double B, out double U);
                if (U < 0) continue;
                VoxelViews.ColumnOf((int)Math.Floor(A), (int)Math.Floor(B), out int c0, out int r0);
                for (int dc = -3; dc <= 3; dc++)
                    for (int dr = -3; dr <= 3; dr++)
                        foreach (int f in FloorsOf(0, v, c0 + dc, r0 + dr))
                        {
                            var id = new VoxelCellId(0, v, c0 + dc, r0 + dr, f);
                            FloorPoint(id, out double px, out double py, out double pz);
                            double d = Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y) + (pz - z) * (pz - z));
                            if (d < bestD - 1e-9 || (Math.Abs(d - bestD) <= 1e-9 && best.HasValue && id.CompareTo(best.Value) < 0)) { bestD = d; best = id; }
                        }
            }
            return best;
        }

        /// Round 31: the cell of level L (L = 0: NearestCell0) nearest a world point, searched in the views facing it, within maxDist.
        public VoxelCellId? NearestCellAt(int L, double x, double y, double z, double maxDist)
        {
            if (L == 0) return NearestCell0(x, y, z, maxDist);
            double s = CubeEdge(L);
            VoxelCellId? best = null;
            double bestD = maxDist;
            foreach (var v in VoxelViews.All)
            {
                VoxelViews.PointToView(v, x, y, z, out double A, out double B, out double U);
                if (U < 0) continue;
                VoxelViews.ColumnOf((int)Math.Floor(A / s), (int)Math.Floor(B / s), out int c0, out int r0);
                for (int dc = -2; dc <= 2; dc++)
                    for (int dr = -2; dr <= 2; dr++)
                        foreach (int f in FloorsOf(L, v, c0 + dc, r0 + dr))
                        {
                            var id = new VoxelCellId(L, v, c0 + dc, r0 + dr, f);
                            FloorPoint(id, out double px, out double py, out double pz);
                            double d = Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y) + (pz - z) * (pz - z));
                            if (d < bestD - 1e-9 || (Math.Abs(d - bestD) <= 1e-9 && best.HasValue && id.CompareTo(best.Value) < 0)) { bestD = d; best = id; }
                        }
            }
            return best;
        }

        /// Round 31: the walk cell (level 0) a coarse cell is stood on: the level-0 cell of its view whose footprint holds the coarse
        /// cell's centre, on the floor nearest the coarse floor (the true ground under the coarse cube's top); failing that, the
        /// nearest walk cell within 4 of the coarse level's cubes.
        public VoxelCellId? AnchorOf(VoxelCellId coarse)
        {
            if (coarse.Level == 0) return coarse;
            FloorPoint(coarse, out double x, out double y, out double z);
            VoxelViews.PointToView(coarse.View, x, y, z, out double A, out double B, out double U);
            VoxelViews.ColumnOf((int)Math.Floor(A), (int)Math.Floor(B), out int c, out int r);
            int best = int.MinValue;
            double bestD = double.MaxValue;
            foreach (int f in FloorsOf(0, coarse.View, c, r))
            {
                double dd = Math.Abs(f - U);
                if (dd < bestD) { bestD = dd; best = f; }
            }
            if (best != int.MinValue) return new VoxelCellId(0, coarse.View, c, r, best);
            return NearestCell0(x, y, z, 4.0 * CubeEdge(coarse.Level));
        }

        private readonly Dictionary<VoxelCellId, VoxelLink[]> _coarseLinks = new Dictionary<VoxelCellId, VoxelLink[]>();
        public int CoarseLinksCached => _coarseLinks.Count;

        /// Round 31 (the owner: "every power of 10 ... increase ... what a single turn's distance represents, so that we can
        /// correctly move between tiles ... all the way up to like level 23 or level 24"): walk links between coarse cells of
        /// level L >= 1. The same rule as level 0, scaled by the level's cube edge s: a neighbour within 3.5 s, a rise along the
        /// local down within MaxRise s, the step's path lifted ClearLift s at each end through air at level L; seam links to the
        /// next view's cells within SeamReach s near the seam. The cost is the centre-to-centre distance in decimetres, used only
        /// to SEARCH: an order pays the real metres between the walk cells it actually stands on (VoxelRoute.FindCoarse).
        public IReadOnlyList<VoxelLink> CoarseLinksFrom(VoxelCellId id)
        {
            if (id.Level < 1) throw new ArgumentException("coarse links are level 1 and up");
            if (_coarseLinks.TryGetValue(id, out var cached)) return cached;
            var list = new List<VoxelLink>();
            if (IsCell(id))
            {
                foreach (var n in VoxelViews.Neighbours(id.Column, id.Row))
                    foreach (int f in FloorsOf(id.Level, id.View, n.Column, n.Row))
                    {
                        var to = new VoxelCellId(id.Level, id.View, n.Column, n.Row, f);
                        if (TryCoarseLink(id, to, false, out var link)) list.Add(link);
                    }
                double s = CubeEdge(id.Level);
                FloorPoint(id, out double px, out double py, out double pz);
                int axis = VoxelViews.Axis(id.View);
                double[] p = { px, py, pz };
                for (int other = 0; other < 3; other++)
                {
                    if (other == axis) continue;
                    double d = SeamDistance(p, axis, other);
                    if (d > (SeamZone + SeamReach) * s) continue;
                    var v2 = VoxelViews.Of(other, p[other] >= 0 ? 1 : -1);
                    VoxelViews.PointToView(v2, px / s, py / s, pz / s, out double A, out double B, out double U);
                    VoxelViews.ColumnOf((int)Math.Floor(A), (int)Math.Floor(B), out int c0, out int r0);
                    for (int dc = -2; dc <= 2; dc++)
                        for (int dr = -2; dr <= 2; dr++)
                            foreach (int f in FloorsOf(id.Level, v2, c0 + dc, r0 + dr))
                            {
                                if (Math.Abs(f - U) > 4.5) continue;
                                var to = new VoxelCellId(id.Level, v2, c0 + dc, r0 + dr, f);
                                if (TryCoarseLink(id, to, true, out var link)) list.Add(link);
                            }
                }
                list.Sort((x, y) => x.To.CompareTo(y.To));
            }
            var result = list.ToArray();
            if (_coarseLinks.Count >= CacheBound) { _coarseLinks.Clear(); CacheClears++; }
            _coarseLinks[id] = result;
            return result;
        }

        private bool TryCoarseLink(VoxelCellId a, VoxelCellId b, bool crossView, out VoxelLink link)
        {
            link = default;
            if (a == b || !IsCell(b)) return false;
            double s = CubeEdge(a.Level);
            FloorPoint(a, out double ax, out double ay, out double az);
            FloorPoint(b, out double bx, out double by, out double bz);
            double dx = bx - ax, dy = by - ay, dz = bz - az;
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (d > (crossView ? SeamReach : 3.5) * s) return false;
            LocalUp(ax, ay, az, out double uax, out double uay, out double uaz, out double ra);
            LocalUp(bx, by, bz, out double ubx, out double uby, out double ubz, out double rb);
            if (Math.Abs(rb - ra) > MaxRise * s) return false;
            if (crossView)
            {
                int ia = VoxelViews.Axis(a.View), ib = VoxelViews.Axis(b.View);
                double[] pa = { ax, ay, az }, pb = { bx, by, bz };
                if (Math.Min(SeamDistance(pa, ia, ib), SeamDistance(pb, ia, ib)) > SeamZone * s) return false;
            }
            double lift = ClearLift * s;
            double sx = ax + uax * lift, sy = ay + uay * lift, sz = az + uaz * lift;
            double ex = bx + ubx * lift, ey = by + uby * lift, ez = bz + ubz * lift;
            int samples = Math.Max(4, (int)Math.Ceiling(d / (0.2 * s)));
            for (int i = 0; i <= samples; i++)
            {
                double t = (double)i / samples;
                int qx = (int)Math.Floor((sx + (ex - sx) * t) / s), qy = (int)Math.Floor((sy + (ey - sy) * t) / s), qz = (int)Math.Floor((sz + (ez - sz) * t) / s);
                if (Solid(a.Level, qx, qy, qz)) return false;
            }
            link = new VoxelLink(b, (int)Math.Min(int.MaxValue, Math.Round(10.0 * d)), a.View != b.View, false);
            return true;
        }

        /// Where an order to a hex of level k goes: the walk cell nearest that hex's floor centre.
        public VoxelCellId? WalkTargetOf(VoxelCellId hex)
        {
            if (hex.Level == 0) return IsCell(hex) ? hex : (VoxelCellId?)null;
            FloorPoint(hex, out double x, out double y, out double z);
            return NearestCell0(x, y, z, 4.0 * CubeEdge(hex.Level));
        }

        // ------------------------------------------------------------------ drawing data

        /// The colour style of a cube: family (0-4 the board's kinds, 5 top, 6 bottom, 7 X sides, 8 Z sides, 9 seam) x 6 +
        /// chunk shade (3, by its column's hex colouring) x 2 + cube parity, so a chunk and its cubes both show.
        public byte StyleOf(int k, int x, int y, int z)
        {
            double s = CubeEdge(k);
            double px = (x + 0.5) * s, py = (y + 0.5) * s, pz = (z + 0.5) * s;
            if (Geo != null && !(k == 0 && y >= BoardBase && IsBoardColumnOfCube(x, z))) return NaturalStyle(k, x, y, z, px, py, pz, s);
            var view = NormalViewOf(px, py, pz);
            int family;
            if (k == 0 && y >= BoardBase && IsBoardColumnOfCube(x, z)) family = (int)KindOf0(x, y, z);
            else
            {
                bool seam;
                if (!Procedural)
                {
                    double ax = Math.Abs(px), ay = Math.Abs(py), az = Math.Abs(pz);
                    double dom = Math.Max(ax, Math.Max(ay, az));
                    double second = ax + ay + az - dom - Math.Min(ax, Math.Min(ay, az));
                    seam = dom - second < s;
                }
                else
                {
                    // the body's seam: within one cube of the place where the normal's two largest components are equal (round 33: the lens)
                    Depth(px, py, pz, out double gx, out double gy, out double gz);
                    double[] g = { Math.Abs(gx), Math.Abs(gy), Math.Abs(gz) }, p = { px, py, pz };
                    int i1 = g[1] >= g[0] && g[1] >= g[2] ? 1 : g[0] >= g[2] ? 0 : 2; // PyramidOf's order: y, then x, then z
                    int i2 = -1;
                    for (int i = 0; i < 3; i++) if (i != i1 && (i2 < 0 || g[i] > g[i2])) i2 = i;
                    seam = SeamDistance(p, i1, i2) < s;
                }
                if (k <= 3 && seam) family = 9;
                else family = view == VoxelView.Top ? 5 : view == VoxelView.Bottom ? 6 : (view == VoxelView.XPlus || view == VoxelView.XMinus) ? 7 : 8;
            }
            VoxelViews.ToView(view, x, y, z, out int a, out int b, out int _);
            VoxelViews.ColumnOf(a, b, out int c, out int r);
            int q = c - (r - (r & 1)) / 2;
            int shade = (((q - r) % 3) + 3) % 3;
            int parity = (x + y + z) & 1;
            return (byte)(family * 6 + shade * 2 + parity);
        }

        /// Round 37: the natural families (with the geography): the sea, lakes, the land's biomes, the exposed earth below the land's
        /// surface (cliffs and risers) and the deep sea below the sea's; index NaturalFamily0 + PlanetGeography.Biome, then Cliff and
        /// DeepSea. The demo's FamilyColors holds their colours.
        public const int NaturalFamily0 = 10, CliffFamily = 18, DeepSeaFamily = 19;

        /// Round 37: a cube's natural style: its family from the geography at its plan point (its biome; deeper than about a cube below
        /// the lifted surface, the exposed earth or the deep sea), its shade and parity from fractal noise fixed in plan coordinates (so
        /// the mottling is the same place's at every zoom, finer as the cubes get smaller) instead of the hex and cube checker.
        private byte NaturalStyle(int k, int x, int y, int z, double px, double py, double pz, double s)
        {
            double d = Depth(px, py, pz, out double _, out double _, out double _);
            var g = GeoColumn(k, x, y, z);                       // round 37 review: the column's sample, as its floor and occupancy
            d += g.Height;
            int family;
            // the start board (round 24's, at the pole) is land: its merged coarse cubes read as grass, not the calm sea round it
            if (k <= BoardMergeTopScaled && py > 0.0 && ColumnTouchesBoardXZ(k, x, z) && d < 1.2 * s) family = NaturalFamily0 + PlanetGeography.Biome.Grass;
            else if (g.Biome == PlanetGeography.Biome.Ocean || g.Biome == PlanetGeography.Biome.Lake)
                family = d > 1.2 * s ? DeepSeaFamily : NaturalFamily0 + g.Biome;
            else family = d > 1.2 * s ? CliffFamily : NaturalFamily0 + g.Biome;
            double n1 = PlanetGeography.Fbm(px, pz + py, s, 600e3, 91, false), n2 = PlanetGeography.Fbm(px + py, pz, s, 300e3, 93, false);
            int shade = n1 < -0.22 ? 2 : n1 > 0.22 ? 0 : 1;
            int parity = n2 > 0 ? 1 : 0;
            return (byte)(family * 6 + shade * 2 + parity);
        }

        /// Collects the exposed faces of level-k cubes whose (x, z) is in [x0, x1] x [z0, z1], filtered by `include` (cube kept) and
        /// `hidden` (cube treated as air: the cutaway); faces between two kept cubes are never drawn.
        public void CollectFaces(int k, int x0, int x1, int z0, int z1, Func<int, int, int, bool> include, Func<int, int, int, bool> hidden, List<VoxelFace> faces)
        {
            if (Procedural) { CollectFacesBox(k, x0, x1, int.MinValue / 2, int.MaxValue / 2, z0, z1, include, hidden, faces); return; }
            int o = Offset(k);
            x0 = Math.Max(x0, -o); x1 = Math.Min(x1, o - 1); z0 = Math.Max(z0, -o); z1 = Math.Min(z1, o - 1);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    LineRanges(k, x, z, out int iLo, out int iHi, out int cLo, out int cHi);
                    for (int y = cLo; y <= cHi; y++)
                    {
                        if (y > iLo + 1 && y < iHi - 1) continue; // deep inside: every neighbour solid
                        if (!Solid(k, x, y, z)) continue;
                        if (include != null && !include(x, y, z)) continue;
                        if (hidden != null && hidden(x, y, z)) continue;
                        byte style = 255;
                        for (byte dir = 0; dir < 6; dir++)
                        {
                            int nx = x, ny = y, nz = z;
                            switch (dir) { case 0: nx++; break; case 1: nx--; break; case 2: ny++; break; case 3: ny--; break; case 4: nz++; break; default: nz--; break; }
                            bool open = !Solid(k, nx, ny, nz) || (hidden != null && hidden(nx, ny, nz));
                            if (!open) continue;
                            if (style == 255) style = StyleOf(k, x, y, z);
                            faces.Add(new VoxelFace(k, x, y, z, dir, style));
                        }
                    }
                }
        }

        // ------------------------------------------------------------------ round 30: the scaled body's faces (nothing stored)

        /// The scaled body's generic face scan: every exposed face of the level-k cubes in the box [x0,x1] x [y0,y1] x [z0,z1] whose
        /// cube passes `include`, scanning in each (x, z) column only the spheroid's thin shell (the deep inside and the sky skipped).
        public void CollectFacesBox(int k, int x0, int x1, int y0, int y1, int z0, int z1, Func<int, int, int, bool> include, Func<int, int, int, bool> hidden, List<VoxelFace> faces)
        {
            int o = OffsetOf(k);
            x0 = Math.Max(x0, -o); x1 = Math.Min(x1, o - 1); z0 = Math.Max(z0, -o); z1 = Math.Min(z1, o - 1); y0 = Math.Max(y0, -o); y1 = Math.Min(y1, o - 1);
            double s = CubeEdge(k);
            double mOut = (ExteriorCubes + 3) * s + 12.0, mIn = (InteriorCubes + ColumnDepthCubes + 3) * s;
            // Round 33, the lens: over a column (x, z) of the scan, the surface's highest point is at its nearest distance from the
            // axis and its lowest at its farthest (Z falls monotonically to the rim). The margins are perpendicular in round 30's
            // rule; the lens's faces reach 47.2 degrees, so they are taken 1.5 times along y (1 / cos 47.2 is 1.47).
            double R = Lens.RimRadius, rimOut = R + mOut;
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    double nxm = Near(x, s), nzm = Near(z, s), fxm = Far(x, s), fzm = Far(z, s);
                    double rhoMin = Math.Sqrt(nxm * nxm + nzm * nzm), rhoMax = Math.Sqrt(fxm * fxm + fzm * fzm);
                    if (rhoMin >= rimOut) continue;
                    double yOut = (rhoMin < R ? Lens.HeightAt(rhoMin) : 0) + 1.5 * mOut;
                    int top = (int)Math.Floor(yOut / s) + 1, bottom = -top - 1;
                    int innerLo = 1, innerHi = 0;
                    if (rhoMax < R)
                    {
                        double yIn = Lens.HeightAt(rhoMax) - 1.5 * mIn;
                        if (yIn > 0) { innerLo = (int)Math.Ceiling(-yIn / s) + 2; innerHi = (int)Math.Floor(yIn / s) - 2; }
                    }
                    for (int seg = 0; seg < 2; seg++)
                    {
                        int lo = seg == 0 ? bottom : (innerLo <= innerHi ? innerHi : int.MaxValue);
                        int hi = seg == 0 ? (innerLo <= innerHi ? innerLo : top) : top;
                        lo = Math.Max(lo, y0); hi = Math.Min(hi, y1);
                        for (int y = lo; y <= hi; y++) AddExposedFaces(k, x, y, z, include, hidden, faces);
                    }
                }
        }

        public void AddExposedFaces(int k, int x, int y, int z, Func<int, int, int, bool> include, Func<int, int, int, bool> hidden, List<VoxelFace> faces)
        {
            if (!Solid(k, x, y, z)) return;
            if (include != null && !include(x, y, z)) return;
            if (hidden != null && hidden(x, y, z)) return;
            byte style = 255;
            for (byte dir = 0; dir < 6; dir++)
            {
                int nx = x, ny = y, nz = z;
                switch (dir) { case 0: nx++; break; case 1: nx--; break; case 2: ny++; break; case 3: ny--; break; case 4: nz++; break; default: nz--; break; }
                bool open = !Solid(k, nx, ny, nz) || (hidden != null && hidden(nx, ny, nz));
                if (!open) continue;
                if (style == 255) style = StyleOf(k, x, y, z);
                faces.Add(new VoxelFace(k, x, y, z, dir, style));
            }
        }

        /// The face direction (0 +x, 1 -x, 2 +y, 3 -y, 4 +z, 5 -z) of a world axis step.
        private static byte DirOf(int dx, int dy, int dz) => (byte)(dx > 0 ? 0 : dx < 0 ? 1 : dy > 0 ? 2 : dy < 0 ? 3 : dz > 0 ? 4 : 5);

        /// The scaled body's fast path for the drawn ground: in view v's plane, the columns whose centre lies between rIn and rOut
        /// (level-k cubes) of (a0, b0): each column's top face at its footprint's floor and its side faces down to each lower
        /// neighbour - exactly the faces the cube rule exposes where the ground is view v's domain. Columns that are not (another
        /// view's domain, the board's box, a cutaway) are returned in `others` for CollectFacesBox.
        public void CollectFacesHeightfield(int k, VoxelView v, double a0, double b0, double rIn, double rOut, Func<int, int, int, bool> hidden,
                                            List<VoxelFace> faces, List<(int a, int b)> others)
            => HeightfieldFaces(k, v, a0, b0, rIn, rOut, false, 0, 0, 0, hidden, faces, others);

        /// The heightfield path. ball = false: the annulus is in the view's plane around (a0, b0), and every column it cannot do is
        /// returned in `others`. ball = true (CollectFacesRing): the annulus is in 3D around (cx, cy, cz) (level-k cube units),
        /// measured to each column's top cube; other views' columns are left to those views; only the board's box and cutaway
        /// columns are returned in `others`. Returns the number of columns looked at.
        private int HeightfieldFaces(int k, VoxelView v, double a0, double b0, double rIn, double rOut, bool ball, double cx, double cy, double cz,
                                     Func<int, int, int, bool> hidden, List<VoxelFace> faces, List<(int a, int b)> others, RingOptions opt = null)
        {
            const int Board = int.MinValue + 1;
            int looked = 0;
            var floors = new Dictionary<long, int>();
            int FloorAt(int a, int b)
            {
                VoxelViews.ColumnOf(a, b, out int c, out int r);
                long key = ((long)c << 32) ^ (uint)r;
                if (floors.TryGetValue(key, out int f)) return f;
                f = ShapeFloor(k, v, c, r);
                if (f != NoColumn && k <= BoardMergeTopScaled)
                {
                    VoxelViews.FromView(v, a, b, f - 1, out int x, out int y, out int z);
                    // Round 31 (the owner: "the hex grid ... floating ... one block higher" at k = 6, 9, 10): b6 asked whether the
                    // SHAPE top cube touches the board's box. At levels 6 and 8 that cube lies just below the box, while the box's
                    // exactly merged cube above it is solid (a half-solid cube's tie rounds up), so the terrain skipped a cube the
                    // occupancy (and so the pick and the grid) still had. Every Top column over the box's footprint now goes through
                    // the cube rule, so the drawn terrain is exactly the occupancy there.
                    bool boardCol = false;
                    if (LegacyB6Overlay) boardCol = k > 0 && TouchesBoardBox(k, x, y, z);
                    else if (k > 0 && v == VoxelView.Top)
                        for (int i = 0; i < 4 && !boardCol; i++)
                        {
                            // the decision is cached per FOOTPRINT, so any of its four columns over the box decides it
                            VoxelViews.FootprintCube(c, r, i, out int fa, out int fb);
                            VoxelViews.FromView(v, fa, fb, f - 1, out int qx, out int qy, out int qz);
                            if (ColumnTouchesBoardXZ(k, qx, qz)) boardCol = true;
                        }
                    if ((k == 0 && v == VoxelView.Top && IsBoardColumn(c, r)) || boardCol ||
                        (k == 0 && x >= _bx0 - 2 && x <= _bx1 + 2 && z >= _bz0 - 2 && z <= _bz1 + 2 && v == VoxelView.Top)) f = Board;
                }
                floors[key] = f;
                return f;
            }
            VoxelViews.Up(v, out int ux, out int uy, out int uz);
            byte up = DirOf(ux, uy, uz);
            // Round 32: with the parent edge a child column can lie up to a parent's half-diagonal past rOut, so the scan reaches 2 cubes further
            double rScan = ball && opt != null && opt.ParentEdge ? rOut + 2 : rOut;
            int aLo = (int)Math.Floor(a0 - rScan), aHi = (int)Math.Ceiling(a0 + rScan), bLo = (int)Math.Floor(b0 - rScan), bHi = (int)Math.Ceiling(b0 + rScan);
            double rIn2 = rIn * rIn, rOut2 = rOut * rOut, rScan2 = rScan * rScan;
            // Round 32: ring membership (see RingOptions). The parent's test is done in the parent's own units, exactly as the next
            // ring out does it for its inner edge (halving is exact in binary), so the two rings agree bit for bit.
            bool parentEdge = ball && opt != null && opt.ParentEdge, skirts = parentEdge && opt.Skirts;
            double cxp = cx / 2, cyp = cy / 2, czp = cz / 2, rOutP = rOut / 2, rOutP2 = rOutP * rOutP;
            int TopOf(int a, int b, int f) => f == Board ? ShapeFloorRaw(k, v, a, b) : f;
            bool InnerOk(int a, int b, int f)
            {
                VoxelViews.PointFromView(v, a + 0.5, b + 0.5, TopOf(a, b, f) - 0.5, out double tx, out double ty, out double tz);
                return (tx - cx) * (tx - cx) + (ty - cy) * (ty - cy) + (tz - cz) * (tz - cz) >= rIn2;
            }
            bool OuterOk(int a, int b, int f)
            {
                if (parentEdge)
                {
                    int pa = VoxelViews.FloorDiv(a, 2), pb = VoxelViews.FloorDiv(b, 2);
                    VoxelViews.ColumnOf(pa, pb, out int pc, out int pr);
                    int fp = ShapeFloor(k + 1, v, pc, pr);
                    if (fp != NoColumn)
                    {
                        VoxelViews.PointFromView(v, pa + 0.5, pb + 0.5, fp - 0.5, out double px, out double py, out double pz);
                        return (px - cxp) * (px - cxp) + (py - cyp) * (py - cyp) + (pz - czp) * (pz - czp) < rOutP2;
                    }
                }
                VoxelViews.PointFromView(v, a + 0.5, b + 0.5, TopOf(a, b, f) - 0.5, out double tx, out double ty, out double tz);
                return (tx - cx) * (tx - cx) + (ty - cy) * (ty - cy) + (tz - cz) * (tz - cz) < rOut2;
            }
            // the neighbouring ring's ground over this level's cube column (a, b), in this level's cubes (rounded down)
            int OtherGround(int a, int b, int f)
            {
                if (!InnerOk(a, b, f) && k > 0)
                {
                    int lo = int.MaxValue;
                    for (int i = 0; i < 4; i++)
                    {
                        VoxelViews.ColumnOf(2 * a + (i & 1), 2 * b + (i >> 1), out int cc, out int rr);
                        int fc = ShapeFloor(k - 1, v, cc, rr);
                        if (fc != NoColumn) lo = Math.Min(lo, VoxelViews.FloorDiv(fc, 2));
                    }
                    return lo == int.MaxValue ? f : lo;
                }
                int qa = VoxelViews.FloorDiv(a, 2), qb = VoxelViews.FloorDiv(b, 2);
                VoxelViews.ColumnOf(qa, qb, out int qc, out int qr);
                int fq = ShapeFloor(k + 1, v, qc, qr);
                return fq == NoColumn ? f : 2 * fq;
            }
            int[] na = { 1, -1, 0, 0 }, nb = { 0, 0, 1, -1 };
            for (int a = aLo; a <= aHi; a++)
                for (int b = bLo; b <= bHi; b++)
                {
                    double da = a + 0.5 - a0, db = b + 0.5 - b0, dd = da * da + db * db;
                    if (dd >= rScan2 || (!ball && dd < rIn2)) continue;
                    looked++;
                    int f = FloorAt(a, b);
                    if (f == NoColumn) { if (!ball) others.Add((a, b)); continue; }
                    if (ball)
                    {
                        // the column's top cube (its centre) against the ball's annulus (round 32: the outer edge by the parent column)
                        if (!InnerOk(a, b, f) || !OuterOk(a, b, f)) continue;
                        if (opt?.Visible != null)
                        {
                            VoxelViews.PointFromView(v, a + 0.5, b + 0.5, TopOf(a, b, f) - 0.5, out double vx, out double vy, out double vz);
                            double sk = CubeEdge(k);
                            if (!opt.Visible(vx * sk, vy * sk, vz * sk)) { opt.Culled++; continue; }
                        }
                    }
                    if (f == Board) { others.Add((a, b)); continue; }
                    VoxelViews.FromView(v, a, b, f - 1, out int x, out int y, out int z);
                    if (hidden != null && hidden(x, y, z)) { others.Add((a, b)); continue; }
                    byte style = StyleOf(k, x, y, z);
                    faces.Add(new VoxelFace(k, x, y, z, up, style));
                    for (int i = 0; i < 4; i++)
                    {
                        int fn = FloorAt(a + na[i], b + nb[i]);
                        VoxelViews.FromView(v, a + na[i], b + nb[i], f - 1, out int qx, out int qy, out int qz);
                        byte dir = DirOf(qx - x, qy - y, qz - z);
                        if (fn == NoColumn || fn == Board)
                        {
                            // the neighbour is not this view's plain ground: ask the cube rule cube by cube
                            for (int u = f - 1; u >= f - ColumnDepthCubes; u--)
                            {
                                VoxelViews.FromView(v, a + na[i], b + nb[i], u, out int mx, out int my, out int mz);
                                if (Solid(k, mx, my, mz)) break;
                                VoxelViews.FromView(v, a, b, u, out int hx, out int hy, out int hz);
                                // round 36: only on a cube the body contains (at the sharp rim the column's cubes below its floor lie
                                // outside the lens, and this curtain hung there as a wall 8 or 9 cubes tall)
                                if (!LegacyAirSideFaces && !Solid(k, hx, hy, hz)) continue;
                                faces.Add(new VoxelFace(k, hx, hy, hz, dir, u == f - 1 ? style : StyleOf(k, hx, hy, hz)));
                            }
                            continue;
                        }
                        int bottom = fn;
                        if (skirts && !(InnerOk(a + na[i], b + nb[i], fn) && OuterOk(a + na[i], b + nb[i], fn)))
                            bottom = Math.Min(fn, OtherGround(a + na[i], b + nb[i], fn)); // round 32: a skirt down to the other ring's ground
                        for (int u = Math.Max(bottom, f - (Geo != null ? MaxWallCubes : ColumnDepthCubes)); u <= f - 1; u++)
                        {
                            VoxelViews.FromView(v, a, b, u, out int ex, out int ey, out int ez);
                            if (!LegacyAirSideFaces && !Solid(k, ex, ey, ez)) continue; // round 36: the same rule for the side down to the neighbour's floor or the skirt
                            faces.Add(new VoxelFace(k, ex, ey, ez, dir, u == f - 1 ? style : StyleOf(k, ex, ey, ez)));
                        }
                    }
                }
            return looked;
        }

        /// The shape's floor over the column holding view point (a, b) (level-k cubes), ignoring the board: for distances only.
        private int ShapeFloorRaw(int k, VoxelView v, int a, int b)
        {
            VoxelViews.ColumnOf(a, b, out int c, out int r);
            int f = ShapeFloor(k, v, c, r);
            return f == NoColumn ? 0 : f;
        }

        /// Round 30: the scaled body's drawn ground in one RING round a point (fx, fy, fz, metres): every exposed face of the level-k
        /// cubes whose column top lies between rIn and rOut metres of it in 3D. Each of the six views does its own domain's columns
        /// by the heightfield path (a view whose half of the body the ring cannot reach is skipped); the board's box and the
        /// cutaway's columns go cube by cube (CollectFacesColumn). Returns the number of columns looked at, all views together.
        public int CollectFacesRing(int k, double fx, double fy, double fz, double rIn, double rOut, Func<int, int, int, bool> hidden, List<VoxelFace> faces)
            => CollectFacesRing(k, fx, fy, fz, rIn, rOut, hidden, faces, null);

        /// Round 32: the same with RingOptions (null: round 30's annulus exactly).
        public int CollectFacesRing(int k, double fx, double fy, double fz, double rIn, double rOut, Func<int, int, int, bool> hidden, List<VoxelFace> faces, RingOptions opt)
        {
            double s = CubeEdge(k);
            double cx = fx / s, cy = fy / s, cz = fz / s, ri = rIn / s, ro = rOut / s;
            int looked = 0, start = faces.Count;
            var others = new List<(int a, int b)>();
            foreach (var v in VoxelViews.All)
            {
                VoxelViews.PointToView(v, cx, cy, cz, out double a0, out double b0, out double u0);
                if (u0 < -ro - 16) continue; // a view's domain lies where its outward coordinate is positive
                others.Clear();
                looked += HeightfieldFaces(k, v, a0, b0, ri, ro, true, cx, cy, cz, hidden, faces, others, opt);
                foreach (var (a, b) in others) CollectFacesColumn(k, v, a, b, hidden, faces);
            }
            // where two views' columns meet, a cube both hold can be given the same face by each: keep one
            var seen = new HashSet<(int, int, int, byte)>();
            int w = start;
            for (int i = start; i < faces.Count; i++)
                if (seen.Add((faces[i].X, faces[i].Y, faces[i].Z, faces[i].Dir))) faces[w++] = faces[i];
            faces.RemoveRange(w, faces.Count - w);
            return looked;
        }

        /// The cube rule over one column of view v at level k: every exposed face of its cubes through the body's shell there (the
        /// shell's depth along the view, widened where the ground is steep to it; on the board's box the board's whole height).
        public void CollectFacesColumn(int k, VoxelView v, int a, int b, Func<int, int, int, bool> hidden, List<VoxelFace> faces)
        {
            double s = CubeEdge(k);
            if (!SurfaceAlong(v, (a + 0.5) * s, (b + 0.5) * s, out double U, out double nx, out double ny, out double nz, k)) return;
            double n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            int axis = VoxelViews.Axis(v);
            double cos = Math.Max(0.25, Math.Abs(axis == 0 ? nx : axis == 1 ? ny : nz) / n);
            int u0 = (int)Math.Floor(U / s);
            int lo = u0 - (int)Math.Ceiling((InteriorCubes + ColumnDepthCubes + 3) / cos) - 1;
            int hi = u0 + (int)Math.Ceiling((ExteriorCubes + 3) / cos) + 1;
            if (v == VoxelView.Top && k <= BoardMergeTopScaled)
            {
                long sk = 1L << k;
                if ((long)a * sk <= _bx1 + 4 && ((long)a + 1) * sk > _bx0 - 4 && (long)b * sk <= _bz1 + 4 && ((long)b + 1) * sk > _bz0 - 4)
                {
                    lo = Math.Min(lo, (int)(_by0 / sk) - ColumnDepthCubes - 2);
                    hi = Math.Max(hi, (int)(_by1 / sk) + 2);
                }
            }
            for (int u = lo; u <= hi; u++)
            {
                VoxelViews.FromView(v, a, b, u, out int x, out int y, out int z);
                AddExposedFaces(k, x, y, z, null, hidden, faces);
            }
        }

        /// Round 30: a ray against the cubes of level k, but only within maxDist metres of its origin (the scaled body is 2^31 m
        /// across: an unbounded level-0 march into the sky would take billions of steps).
        public bool RaycastBounded(int k, double ox, double oy, double oz, double dx, double dy, double dz, double maxDist, Func<int, int, int, bool> solid,
                                   out BrickRayHit hit, out double wx, out double wy, out double wz)
        {
            double s = CubeEdge(k);
            int o = OffsetOf(k);
            double ex = ox + dx * maxDist, ey = oy + dy * maxDist, ez = oz + dz * maxDist;
            int[] lo = { Clamp((int)Math.Floor(Math.Min(ox, ex) / s) - 1, -o, o), Clamp((int)Math.Floor(Math.Min(oy, ey) / s) - 1, -o, o), Clamp((int)Math.Floor(Math.Min(oz, ez) / s) - 1, -o, o) };
            int[] hi = { Clamp((int)Math.Floor(Math.Max(ox, ex) / s) + 2, -o, o), Clamp((int)Math.Floor(Math.Max(oy, ey) / s) + 2, -o, o), Clamp((int)Math.Floor(Math.Max(oz, ez) / s) + 2, -o, o) };
            bool ok = BrickTerrain.RaycastGrid(ox / s, oy / s, oz / s, dx, dy, dz, lo, hi, solid, out hit);
            wx = hit.PointX * s; wy = hit.PointY * s; wz = hit.PointZ * s;
            if (ok && ((wx - ox) * (wx - ox) + (wy - oy) * (wy - oy) + (wz - oz) * (wz - oz)) > maxDist * maxDist * 1.0001) ok = false;
            return ok;
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// Ray against the cubes of one level (world origin and direction; `solid` decides what is drawn there). The hit is in
        /// level-k cube indices; the point in world metres.
        public static bool Raycast(int k, double ox, double oy, double oz, double dx, double dy, double dz, Func<int, int, int, bool> solid,
                                   out BrickRayHit hit, out double wx, out double wy, out double wz)
        {
            double s = CubeEdge(k);
            int o = Offset(k);
            bool ok = BrickTerrain.RaycastGrid(ox / s, oy / s, oz / s, dx, dy, dz, new[] { -o, -o, -o }, new[] { o, o, o }, solid, out hit);
            wx = hit.PointX * s; wy = hit.PointY * s; wz = hit.PointZ * s;
            return ok;
        }

        /// A short, stable fingerprint of the stored lattice (every level's bits), for the player and the tests to agree on.
        public string Digest()
        {
            if (Procedural) return ProceduralDigest();
            ulong h = 1469598103934665603UL;
            for (int k = 0; k < Levels; k++)
                foreach (var w in _bits[k]) { h ^= w; h *= 1099511628211UL; }
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }
    }

    // ---------------------------------------------------------------------- picking (round 30)

    /// Round 30, the owner's answer: "the chunk whose cubes the ray hits ... more exact, especially with complex 3D environments
    /// where there may be overhangs ... the hex are mostly like a visual aid, not like directing your selection or the cursor".
    /// THE PICK: the first drawn, occupied cube the ray meets, the face it enters by, and the chunk (hex) that face belongs to
    /// (HexOnFace; failing that the cube's owner, CellOfCube). The hexagon DRAWN around the hit point is reported separately as
    /// the GUIDE: decoration, never the selection. A ray that meets nothing is a miss, never a stale target.
    public readonly struct VoxelPickResult
    {
        public readonly bool Hit;
        public readonly int Level, X, Y, Z;
        public readonly int NX, NY, NZ;
        public readonly double PX, PY, PZ;
        public readonly VoxelCellId? Chunk;
        public readonly VoxelView? GuideView;
        public readonly int GuideColumn, GuideRow;
        public readonly bool GuideAgrees;

        public VoxelPickResult(bool hit, int level, int x, int y, int z, int nx, int ny, int nz, double px, double py, double pz,
                               VoxelCellId? chunk, VoxelView? guideView, int guideColumn, int guideRow, bool guideAgrees)
        {
            Hit = hit; Level = level; X = x; Y = y; Z = z; NX = nx; NY = ny; NZ = nz; PX = px; PY = py; PZ = pz;
            Chunk = chunk; GuideView = guideView; GuideColumn = guideColumn; GuideRow = guideRow; GuideAgrees = guideAgrees;
        }

        public static readonly VoxelPickResult Miss = new VoxelPickResult(false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, null, 0, 0, false);

        public string FaceName => VoxelPick.FaceName(NX, NY, NZ);

        /// "T[3,-1]": the drawn hexagon around the pointer (no floor: it is a drawing on the face, not a place).
        public string GuideText => GuideView.HasValue
            ? (Level > 0 ? "L" + Level.ToString(CultureInfo.InvariantCulture) + " " : "") + VoxelViews.Short(GuideView.Value) + "[" +
              GuideColumn.ToString(CultureInfo.InvariantCulture) + "," + GuideRow.ToString(CultureInfo.InvariantCulture) + "]"
            : "none (no hex is drawn on this face)";
    }

    public static class VoxelPick
    {
        public static string FaceName(int nx, int ny, int nz) =>
            ny > 0 ? "+Y (top) face" : ny < 0 ? "-Y (bottom) face" : nx > 0 ? "+X face" : nx < 0 ? "-X face" : nz > 0 ? "+Z face" : nz < 0 ? "-Z face" : "inside";

        /// The pick for one ray hit on level-k cubes: `hit` in level-k indices (its normal the face entered), the point in world metres.
        public static VoxelPickResult Resolve(VoxelPlanet p, int k, BrickRayHit hit, double wx, double wy, double wz)
        {
            var c = hit.Cube;
            int nx = hit.NormalX, ny = hit.NormalY, nz = hit.NormalZ;
            // SEAM (not built): a smart-snapping or fuzzy chooser, or a toggle back to the drawn-hexagon rule, would replace this one choice.
            var chunk = p.HexOnFace(k, c.X, c.Y, c.Z, nx, ny, nz) ?? p.CellOfCube(k, c.X, c.Y, c.Z);
            int axis = nx != 0 ? 0 : ny != 0 ? 1 : nz != 0 ? 2 : -1;
            VoxelView? gv = null;
            int gc = 0, gr = 0;
            bool agrees = false;
            if (axis >= 0)
            {
                var v = VoxelViews.Of(axis, nx + ny + nz);
                // A guide hexagon is drawn on this face only where the face is a floor of this view (the chunk's own view).
                if (chunk.HasValue && chunk.Value.View == v)
                {
                    double s = VoxelPlanet.CubeEdge(k);
                    VoxelViews.PointToView(v, wx / s, wy / s, wz / s, out double A, out double B, out double _);
                    VoxelViews.GuideColumnOf(A, B, out gc, out gr);
                    gv = v;
                    agrees = gc == chunk.Value.Column && gr == chunk.Value.Row;
                }
            }
            return new VoxelPickResult(true, k, c.X, c.Y, c.Z, nx, ny, nz, wx, wy, wz, chunk, gv, gc, gr, agrees);
        }
    }

    // ---------------------------------------------------------------------- routes, the walker, the forecast

    public sealed class VoxelPlan
    {
        public VoxelCellId From { get; }
        public VoxelCellId To { get; }
        public IReadOnlyList<VoxelCellId> Path { get; }
        public IReadOnlyList<int> StepCosts { get; }
        public long CostDm { get; }
        public string Refusal { get; }
        public bool Ok => Refusal == null;
        public int StepCount => Path.Count - 1;
        /// Round 31: a coarse order's cells (level RouteLevel), the unit's own coarse cell first; null for a level-0 (1 m) plan.
        public IReadOnlyList<VoxelCellId> CoarsePath { get; }
        public int RouteLevel { get; }
        public int Expanded { get; }

        public VoxelPlan(VoxelCellId from, VoxelCellId to, IReadOnlyList<VoxelCellId> path, IReadOnlyList<int> costs, long cost, string refusal,
                         IReadOnlyList<VoxelCellId> coarsePath, int routeLevel, int expanded)
            : this(from, to, path, costs, cost, refusal)
        {
            CoarsePath = coarsePath; RouteLevel = routeLevel; Expanded = expanded;
        }

        public VoxelPlan(VoxelCellId from, VoxelCellId to, IReadOnlyList<VoxelCellId> path, IReadOnlyList<int> costs, long cost, string refusal)
        {
            From = from; To = to; Path = path; StepCosts = costs; CostDm = cost; Refusal = refusal;
        }
    }

    public static class VoxelRoute
    {
        public const int MaxExpanded = 300000;

        /// Round 31: the scaled body's 1 m search stops here, and so does a coarse one (FindCoarse). Measured in the player (b1,
        /// Mono): bounds of 12,000 and 100,000 cells let one hover preview take 2.2 s at x64 and 1.9 s at x1024 (a freeze); about
        /// 20 us a cell there, so 3,000 keeps a preview near a few tens of milliseconds. The routes the views offer need far fewer
        /// (.NET: 1 m to 150 m from the board 1,984 cells; coarse orders at k = 7..24 15 to 84).
        public const int MaxExpandedScaled = 3000;
        public const int MaxExpandedCoarse = 3000;
        /// The level an order routes over: up to x64 the 1 m walk cells (round 24's walk); from x128 on the scaled body the drawn
        /// level, but never so coarse that one step (a seam link spans up to SeamReach cubes, 3.6 with the anchors' slack) could
        /// cost more than a whole turn at that zoom's tier (6 x 10^n m): x512 (drawn level 8, tier 2) routes over level-7 cells.
        public static int RouteLevel(VoxelPlanet p, int k)
        {
            if (!p.Procedural || k <= 6) return 0;
            return Math.Max(1, Math.Min(VoxelZoom.DrawnLevel(p, k), CoarsestFitting(VoxelLedger.TierAt(k))));
        }

        /// The coarsest level whose steps (up to 3.6 of its cubes) fit a turn of tier n (6 x 10^n m): tier 0 none (0), tier 1
        /// level 4, tier 2 level 7, tier 3 level 10, ...
        public static int CoarsestFitting(int n) => Math.Max(0, (int)Math.Floor(Math.Log(VoxelLedger.TurnSeconds(n) / 3.6, 2.0)));

        /// Round 31: on the scaled body at x1..x64 the unit walks 1 m cells up to this far (straight line; the search refuses at
        /// once past 1.5 times it); beyond it, x16..x64 step between level-4 cells (a step up to 58 m fits a 60 m turn) and
        /// x1..x8 refuse (a 6 m turn fits no coarser step). 200 m keeps the 1 m search inside MaxExpandedScaled.
        public const double FineReachMetres = 200.0;

        /// The level an order to a target `metres` away (straight line) routes over at camera level k.
        public static int RouteLevelFor(VoxelPlanet p, int k, double metres)
        {
            if (!p.Procedural) return 0;
            if (k <= 6)
            {
                if (metres <= FineReachMetres) return 0;
                return Math.Min(VoxelZoom.DrawnLevel(p, k), CoarsestFitting(VoxelLedger.TierAt(k)));
            }
            return RouteLevel(p, k);
        }

        /// Cheapest route (A*), ties to fewer steps, then the lower cell (lexicographic). Deterministic.
        /// The pilot (round 29, unchanged): 7 dm per metre of straight distance as the heuristic, no reopening.
        /// The scaled body (round 30): the heuristic is 9.8 dm per metre (off the board every metre costs at least 9.84 dm); it is
        /// not exact over the board's timber deck, so a cheaper way to an already-closed cell reopens it. Either way the zoom is not
        /// an input: the same two cells give the same route at any zoom, and an order is charged the route's own step costs.
        public static VoxelPlan Find(VoxelPlanet p, VoxelCellId from, VoxelCellId to)
        {
            var none = new VoxelCellId[0];
            if (from == to) return new VoxelPlan(from, to, new[] { from }, new int[0], 0, "already there");
            if (!p.IsCell(from)) return new VoxelPlan(from, to, none, new int[0], -1, "the unit is not on a walk cell");
            if (!p.IsCell(to)) return new VoxelPlan(from, to, none, new int[0], -1, "not a walk cell");
            VoxelPlanet.FloorPoint(to, out double tx, out double ty, out double tz);
            if (p.Procedural)
            {
                VoxelPlanet.FloorPoint(from, out double qx, out double qy, out double qz);
                if (Math.Sqrt((tx - qx) * (tx - qx) + (ty - qy) * (ty - qy) + (tz - qz) * (tz - qz)) > 1.5 * FineReachMetres)
                    return new VoxelPlan(from, to, none, new int[0], -1, "too far to plan in 1 m steps from here (zoom out: from x16 longer orders step between coarser cells)", null, 0, 0);
            }
            double rate = p.HeuristicDmPerMetre;
            bool reopen = p.Procedural;
            long H(VoxelCellId c)
            {
                VoxelPlanet.FloorPoint(c, out double x, out double y, out double z);
                return (long)Math.Floor(rate * Math.Sqrt((x - tx) * (x - tx) + (y - ty) * (y - ty) + (z - tz) * (z - tz)));
            }
            var g = new Dictionary<VoxelCellId, long>();
            var steps = new Dictionary<VoxelCellId, int>();
            var prev = new Dictionary<VoxelCellId, VoxelCellId>();
            var closed = new HashSet<VoxelCellId>();
            var open = new SortedSet<(long f, int steps, VoxelCellId id)>();
            g[from] = 0; steps[from] = 0;
            open.Add((H(from), 0, from));
            int expanded = 0, limit = p.Procedural ? MaxExpandedScaled : MaxExpanded;
            while (open.Count > 0)
            {
                var top = open.Min;
                open.Remove(top);
                var cur = top.id;
                if (closed.Contains(cur)) continue;
                closed.Add(cur);
                if (cur == to) break;
                if (++expanded > limit) return new VoxelPlan(from, to, none, new int[0], -1, p.Procedural
                    ? "too far to plan in 1 m steps from here (zoom out to x128 or further: orders there plan in coarser steps)"
                    : "the search gave up (too far)");
                long gc = g[cur];
                int sc = steps[cur];
                foreach (var link in p.LinksFrom(cur))
                {
                    var n = link.To;
                    long ng = gc + link.CostDm;
                    int ns = sc + 1;
                    if (closed.Contains(n))
                    {
                        if (!reopen || ng >= g[n]) continue;
                        closed.Remove(n); // the scaled body only: a cheaper way to a closed cell
                    }
                    else if (g.TryGetValue(n, out long old))
                    {
                        if (ng > old) continue;
                        if (ng == old && ns > steps[n]) continue;
                        if (ng == old && ns == steps[n] && cur.CompareTo(prev[n]) >= 0) continue;
                        open.Remove((old + H(n), steps[n], n));
                    }
                    g[n] = ng; steps[n] = ns; prev[n] = cur;
                    open.Add((ng + H(n), ns, n));
                }
            }
            if (!closed.Contains(to)) return new VoxelPlan(from, to, none, new int[0], -1, "no path");
            var path = new List<VoxelCellId> { to };
            while (path[path.Count - 1] != from) path.Add(prev[path[path.Count - 1]]);
            path.Reverse();
            var costs = new int[path.Count - 1];
            for (int i = 0; i + 1 < path.Count; i++) costs[i] = p.CostDm(path[i], path[i + 1]);
            return new VoxelPlan(from, to, path, costs, g[to], null, null, 0, expanded);
        }

        /// Round 31: an order to a coarse cell (level L >= 1). The route is searched over level-L cells (CoarseLinksFrom, A* on
        /// their centre-to-centre metres, bounded by MaxExpandedCoarse), never over 1 m cells. The unit then STANDS on real walk
        /// cells: from where it is, to the walk cell of each later coarse cell (AnchorOf: the true ground under that cell's
        /// middle). Each step costs the real metres between the two walk cells it joins (decimetres, at least 1), so the route's
        /// cost is its real length on the body; zooming is not an input; and the preview and the commit are this same plan.
        public static VoxelPlan FindCoarse(VoxelPlanet p, VoxelCellId from, VoxelCellId to)
        {
            var none = new VoxelCellId[0];
            int L = to.Level;
            if (L < 1) return Find(p, from, to);
            if (!p.IsCell(from)) return new VoxelPlan(from, to, none, new int[0], -1, "the unit is not on a walk cell", null, L, 0);
            if (!p.IsCell(to)) return new VoxelPlan(from, to, none, new int[0], -1, "not a cell at this level", null, L, 0);
            double s = VoxelPlanet.CubeEdge(L);
            VoxelPlanet.FloorPoint(from, out double fx, out double fy, out double fz);
            var startC = p.NearestCellAt(L, fx, fy, fz, 4.0 * s);
            if (!startC.HasValue) return new VoxelPlan(from, to, none, new int[0], -1, $"no level-{L} cell under the unit", null, L, 0);
            var start = startC.Value;
            VoxelPlanet.FloorPoint(to, out double tx, out double ty, out double tz);
            long H(VoxelCellId c)
            {
                VoxelPlanet.FloorPoint(c, out double x, out double y, out double z);
                return (long)Math.Floor(10.0 * Math.Sqrt((x - tx) * (x - tx) + (y - ty) * (y - ty) + (z - tz) * (z - tz)));
            }
            var coarse = new List<VoxelCellId> { start };
            int expanded = 0;
            if (start != to)
            {
                var g = new Dictionary<VoxelCellId, long>();
                var steps = new Dictionary<VoxelCellId, int>();
                var prev = new Dictionary<VoxelCellId, VoxelCellId>();
                var closed = new HashSet<VoxelCellId>();
                var open = new SortedSet<(long f, int steps, VoxelCellId id)>();
                g[start] = 0; steps[start] = 0;
                open.Add((H(start), 0, start));
                while (open.Count > 0)
                {
                    var top = open.Min;
                    open.Remove(top);
                    var cur = top.id;
                    if (closed.Contains(cur)) continue;
                    closed.Add(cur);
                    if (cur == to) break;
                    if (++expanded > MaxExpandedCoarse) return new VoxelPlan(from, to, none, new int[0], -1, "the search gave up (too far at this level)", null, L, expanded);
                    long gc = g[cur];
                    int sc = steps[cur];
                    foreach (var link in p.CoarseLinksFrom(cur))
                    {
                        var n = link.To;
                        long ng = gc + link.CostDm;
                        int ns = sc + 1;
                        if (closed.Contains(n)) continue;
                        if (g.TryGetValue(n, out long old))
                        {
                            if (ng > old) continue;
                            if (ng == old && ns > steps[n]) continue;
                            if (ng == old && ns == steps[n] && cur.CompareTo(prev[n]) >= 0) continue;
                            open.Remove((old + H(n), steps[n], n));
                        }
                        g[n] = ng; steps[n] = ns; prev[n] = cur;
                        open.Add((ng + H(n), ns, n));
                    }
                }
                if (!closed.Contains(to)) return new VoxelPlan(from, to, none, new int[0], -1, $"no path over level-{L} cells", null, L, expanded);
                coarse = new List<VoxelCellId> { to };
                while (coarse[coarse.Count - 1] != start) coarse.Add(prev[coarse[coarse.Count - 1]]);
                coarse.Reverse();
            }
            var walk = new List<VoxelCellId> { from };
            var costs = new List<int>();
            long total = 0;
            for (int i = 1; i < coarse.Count || (i == 1 && coarse.Count == 1); i++)
            {
                var cell = coarse.Count == 1 ? coarse[0] : coarse[i];
                var an = p.AnchorOf(cell);
                if (!an.HasValue) return new VoxelPlan(from, to, none, new int[0], -1, $"no walk cell to stand on in {cell}", coarse, L, expanded);
                var last = walk[walk.Count - 1];
                if (an.Value != last)
                {
                    VoxelPlanet.FloorPoint(last, out double ax, out double ay, out double az);
                    VoxelPlanet.FloorPoint(an.Value, out double bx, out double by, out double bz);
                    double d = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay) + (bz - az) * (bz - az));
                    int c = (int)Math.Max(1, Math.Min(int.MaxValue, Math.Round(10.0 * d)));
                    walk.Add(an.Value); costs.Add(c); total += c;
                }
                if (coarse.Count == 1) break;
            }
            if (walk.Count == 1) return new VoxelPlan(from, to, walk, new int[0], 0, "already there", coarse, L, expanded);
            return new VoxelPlan(from, to, walk, costs, total, null, coarse, L, expanded);
        }
    }

    // ---------------------------------------------------------------------- round 30: the camera ladder and the drawn level

    /// Round 30: the four numbers the ledger keeps apart (design/round28-scale-ledger.md), per camera level k:
    ///   1. the OCTREE BOX: VoxelPlanet.Top (the scaled body: levels 0..30, the box 2^31 m) and the BODY-ENCLOSING box 2^EnclosingExp;
    ///   2. the DRAWN level d (cube edge 2^d m) and how it is drawn - DrawnLevel;
    ///   3. the CAMERA level k itself (the zoom index; its distance from the target - CameraDistance);
    ///   4. the decimal TIER n = floor(log10 2^k) of a turn ended at k (VoxelLedger.TierAt), which orders use up to x64 only.
    /// The pilot keeps round 29's ladder exactly (distance 18 x 2^min(k, 6) m; d = k). The scaled body: x1..x64 the same; from
    /// x64 the distance grows by a constant factor per level so that camera level 24 is the WHOLE-WORLD view (the body fills the
    /// view), then doubles per level up to 30 (headroom: the body shrinks to a dot); the drawn level keeps the cubes a sensible
    /// size on screen and never exceeds 20 (coarser cubes would no longer show the body's shape).
    public static class VoxelZoom
    {
        public const double BaseDistance = 18.0;
        public const int LocalTop = 6;
        public const int WholeWorldLevel = 24;
        public const int MaxDrawnLevel = 20;
        /// Round 33: the camera's vertical field of view (degrees). The demo sets its camera from this, and the drawn level and the
        /// whole-world distance read it (round 30-32 typed 60 at the camera and 30 at the drawn level: equal by coincidence).
        public const double FovDeg = 60.0;
        /// Round 33: the whole-world view (camera level 24) frames its sphere (FrameRadius) in the view's height with this much to
        /// spare. Round 30's whole-world distance for its spheroid was exactly 1.1 x its radius / sin 30 degrees.
        public const double WholeWorldFramingMargin = 1.1;

        /// Round 33: the camera's distance at the whole-world view, from the data and the field of view (never typed): margin x the
        /// framed radius / sin(half the field of view), so the framed sphere fits the view's height. Round 33 r2: the framed radius is
        /// VoxelPlanet.FrameRadius - the body and, where it is drawn, the Ring (whose outer edge lies about twice as far out as the rim),
        /// so that the whole-world view holds the lens AND the Ring (round 33 b1 framed the body alone and the frame cut the Ring).
        public static double WholeWorldDistance(VoxelPlanet p) => WholeWorldFramingMargin * p.FrameRadius / Math.Sin(FovDeg * 0.5 * Math.PI / 180.0);

        /// The camera's distance from its target (metres) at a (possibly fractional, gliding) camera level.
        public static double CameraDistance(VoxelPlanet p, double k)
        {
            if (!p.Procedural) return BaseDistance * Math.Pow(2.0, Math.Min(k, 6.0));
            if (k <= LocalTop) return BaseDistance * Math.Pow(2.0, k);
            double d6 = BaseDistance * Math.Pow(2.0, LocalTop), whole = WholeWorldDistance(p);
            if (k <= WholeWorldLevel) return d6 * Math.Pow(whole / d6, (k - LocalTop) / (double)(WholeWorldLevel - LocalTop));
            return whole * Math.Pow(2.0, k - WholeWorldLevel);
        }

        /// The cubes drawn at camera level k: the pilot draws level k. The scaled body: level k up to x64; above, the level whose
        /// cubes span about 1/N of the view's height, N rising from 21 (x64) to 84 (the whole-world view); above 24 one level
        /// coarser per camera level, never past MaxDrawnLevel.
        public static int DrawnLevel(VoxelPlanet p, int k)
        {
            if (!p.Procedural || k <= LocalTop) return k;
            if (k > WholeWorldLevel) return Math.Min(MaxDrawnLevel, DrawnLevel(p, WholeWorldLevel) + (k - WholeWorldLevel));
            double n = 21.0 * Math.Pow(4.0, (k - LocalTop) / (double)(WholeWorldLevel - LocalTop));
            double viewHeight = 2.0 * Math.Tan(FovDeg * 0.5 * Math.PI / 180.0) * CameraDistance(p, k);
            int d = (int)Math.Round(Math.Log(viewHeight / n, 2.0));
            return Math.Max(0, Math.Min(MaxDrawnLevel, Math.Min(k, d)));
        }

        /// How much of the way the camera's target has moved from the focus to the body's centre (0 near the ground, 1 at the
        /// whole-world view and above). The pilot: round 29's x16 -> x32.
        public static double CentreBlend(VoxelPlanet p, double k)
        {
            double a = p.Procedural ? 18.0 : 4.0, b = p.Procedural ? 23.0 : 5.0;
            double t = Math.Max(0, Math.Min(1, (k - a) / (b - a)));
            return t * t * (3 - 2 * t);
        }

        /// Round 33: the share of the ladder's distance the camera keeps beyond the body's surface along its line of sight, where
        /// the ladder alone would leave it inside or nearer (ClearDistance).
        public const double BodyClearanceShare = 0.25;

        /// Round 33: the camera never stands inside the body. The ladder (CameraDistance, with the target blending from the focus to
        /// the centre, CentreBlend) was set for rounds 30 to 32's thin spheroid; the lens is far thicker, and at camera levels 19 to
        /// 22 the ladder's distance alone put the camera INSIDE it (a probe: up to 878 km at the default tilt and 3,479 km at the
        /// lowest, at k = 21 over the pole). So: the ladder's distance where the camera then stands outside the ideal body with
        /// BodyClearanceShare of that distance to spare along its line of sight (every such pose is unchanged); otherwise just
        /// beyond - the body's last crossing along the line of sight from the target, plus that share. Continuous in the target and
        /// the direction (the lens is convex). The pilot: the ladder's distance.
        public static double ClearDistance(VoxelPlanet p, OVec target, OVec dir, double ladder) => ClearDistance(p, target, dir, ladder, -1);

        /// Round 37 review: raised land pushes the camera out at most this many ladder distances beyond the body's own clearance (the
        /// rings are sized from the camera's distance: a focus left deep inside raised land would otherwise send them out by
        /// thousands of cubes; the focus is kept on the drawn ground instead).
        public const double GeoPushLadders = 4.0;

        /// Round 37 review: the same, and with the geography (level >= 0, the drawn level) the line of sight must also leave the LIFTED
        /// terrain: the bare lens test cannot see land standing above it, so a close camera over raised land could stand inside it.
        /// The segment from the target to the eye is sampled; any sample below the lifted surface (its height above the lens under the
        /// land's lift there, the drawn cubes' column lift) pushes the eye past it by the clearance share.
        public static double ClearDistance(VoxelPlanet p, OVec target, OVec dir, double ladder, int level)
        {
            if (!p.Procedural || p.Lens == null) return ladder;
            double d = ladder;
            double far = target.Length + 2 * p.BoundingRadius + ladder;
            var o = target + dir * far;
            if (p.RayHitsBody(o.X, o.Y, o.Z, -dir.X, -dir.Y, -dir.Z, out double t, out _, out _, out _))
            {
                double exit = far - t; // where the line of sight last leaves the body, from the target (negative: behind the target)
                d = Math.Max(ladder, exit + BodyClearanceShare * ladder);
            }
            if (level < 0 || p.Geo == null) return d;
            double s = VoxelPlanet.CubeEdge(level), cap = d + GeoPushLadders * ladder;
            for (int pass = 0; pass < 4; pass++)
            {
                double need = d;
                for (int i = 1; i <= 32; i++)
                {
                    double tt = d * i / 32.0;
                    var q = target + dir * tt;
                    if (q.Y <= 0) continue;
                    p.LocalUp(q.X, q.Y, q.Z, out double ux, out double uy, out double uz, out double h);
                    double lift = p.GeoLiftColumn(level, (int)Math.Floor(q.X / s), (int)Math.Floor(q.Y / s), (int)Math.Floor(q.Z / s));
                    if (lift <= 0 || h >= lift + 0.5 * s) continue;
                    double up = Math.Max(0.2, dir.X * ux + dir.Y * uy + dir.Z * uz);   // how fast the line rises above the ground
                    need = Math.Max(need, tt + (lift + 0.5 * s - h) / up + BodyClearanceShare * ladder);
                }
                need = Math.Min(need, cap);
                if (need <= d * (1 + 1e-9)) break;
                d = need;
            }
            return d;
        }
    }

    public readonly struct VoxelTurnStop
    {
        public readonly int Turn, PathIndex;
        public readonly VoxelCellId Cell;
        public readonly long SpentDm, LeftDm, BudgetDm;
        /// Lane 3, travel mode only: how far along the step from Cell (the path's cell PathIndex) to the next the turn ends, 0 to 1. Every
        /// stop of the default rules ends on its cell: 0.
        public readonly double Along;
        public VoxelTurnStop(int turn, int index, VoxelCellId cell, long spent, long left, long budget)
        {
            Turn = turn; PathIndex = index; Cell = cell; SpentDm = spent; LeftDm = left; BudgetDm = budget; Along = 0;
        }
        public VoxelTurnStop(int turn, int index, VoxelCellId cell, long spent, long left, long budget, double along) : this(turn, index, cell, spent, left, budget)
        {
            Along = along;
        }

        /// The world point the turn ends at, on the path the forecast was made on: Cell's floor centre, or Along of the way from it to the
        /// next cell (VoxelWalker.TryTravelPoint's own arithmetic, so a label drawn here is where the unit really stops).
        public void Point(IReadOnlyList<VoxelCellId> path, out double x, out double y, out double z)
        {
            VoxelPlanet.FloorPoint(Cell, out x, out y, out z);
            if (Along <= 0 || path == null || PathIndex + 1 >= path.Count) return;
            VoxelPlanet.FloorPoint(path[PathIndex + 1], out double bx, out double by, out double bz);
            x += (bx - x) * Along; y += (by - y) * Along; z += (bz - z) * Along;
        }
    }

    /// Round 24's TurnForecast.Split, in decimetres: turn 1 takes steps while the movement left pays for the next one (steps
    /// indivisible, an exact fit taken), each later turn starts with a whole turn's allowance; one stop per turn.
    public static class VoxelForecast
    {
        public static List<VoxelTurnStop> Split(IReadOnlyList<VoxelCellId> path, IReadOnlyList<int> costs, long remainingDm, long allowanceDm, out string none)
        {
            none = null;
            var stops = new List<VoxelTurnStop>();
            if (path == null || path.Count < 2) { none = "already there"; return stops; }
            for (int i = 0; i < costs.Count; i++)
                if (costs[i] > allowanceDm) { none = "a step costs more than a whole turn"; return stops; }
            int turn = 1;
            long budget = remainingDm, left = remainingDm, spent = 0;
            for (int i = 0; i < costs.Count; i++)
            {
                if (costs[i] > left)
                {
                    stops.Add(new VoxelTurnStop(turn, i, path[i], spent, left, budget));
                    turn++;
                    budget = left = allowanceDm;
                    spent = 0;
                }
                left -= costs[i];
                spent += costs[i];
            }
            stops.Add(new VoxelTurnStop(turn, path.Count - 1, path[path.Count - 1], spent, left, budget));
            return stops;
        }
    }

    public sealed class VoxelStep
    {
        public List<VoxelCellId> Walked { get; } = new List<VoxelCellId>();
        public List<int> Costs { get; } = new List<int>();
        public long SpentDm { get; set; }
        public bool Arrived { get; set; }
        public bool Accepted { get; set; }
        public string Note { get; set; } = "";
        public int StepsWalked => Math.Max(0, Walked.Count - 1);
        /// Lane 3, travel mode only: decimetres walked this turn into a step that is not finished yet (always 0 with travel mode off).
        public long PartialDm { get; set; }
        /// Lane 3, travel mode only: how far into its next step the unit already was when this walk began (0: it began on a cell).
        public long StartIntoDm { get; set; }
    }

    /// The unit's movement (round 24's BrickWalker semantics in metres): an order commits the whole route and walks this turn's
    /// part now (steps indivisible); each new turn (the player's end of turn, or live mode) refreshes the movement at the tier of the
    /// zoom it was ended at and walks the next part; a cancel drops what is left, nothing refunded or spent. Nothing else changes
    /// the position, the turn, the tier or the movement: the view never reaches it.
    public sealed class VoxelWalker
    {
        private readonly VoxelPlanet _p;
        private readonly List<VoxelCellId> _order = new List<VoxelCellId>(); // cells still to walk, the next one first
        private readonly List<int> _orderCosts = new List<int>();              // round 31: each step's cost, from the plan
        /// Round 31: the level the committed order was routed over (0: 1 m walk cells; L >= 1: a coarse order).
        public int OrderLevel { get; private set; }
        public VoxelCellId Position { get; private set; }
        public int Turn { get; private set; } = 1;
        public int TurnTier { get; private set; }
        public long BudgetDm { get; private set; }
        public long SpentDm { get; private set; }
        public long RemainingDm => BudgetDm - SpentDm;
        public long TotalSpentDm { get; private set; }
        /// Round 34 B: THE simulation clock - the simulated seconds elapsed before the current turn began. Every turn that ends adds
        /// its whole length (6 x 10^n s at its tier n) here, in AdvanceTurn, the one place a turn ends, so the clock can never disagree
        /// with the turn accounting; nothing else writes it (the view never reaches the walker: zooming grants and refunds nothing).
        /// One clock, built to be, later, the sole source of the sky's motion (the 28-day circuit, the 24 h day and the 23.1724 h spin
        /// are data in the constants file; nothing in the sky moves yet). Whole seconds in a long: every turn is a whole number of
        /// seconds, and at the scaled body's order cap (camera level 24, tier 7: 6 x 10^7 s a turn) it holds 1.5 x 10^11 turns.
        public long SimulatedSeconds { get; private set; }
        public int Steps { get; private set; }
        public int OrdersIssued { get; private set; }
        public int OrdersArrived { get; private set; }
        public int OrdersCancelled { get; private set; }
        public VoxelCellId? Destination => _order.Count > 0 ? _order[_order.Count - 1] : (VoxelCellId?)null;
        public IReadOnlyList<VoxelCellId> Order => _order;
        public bool HasOrder => _order.Count > 0;

        // ---- Lane 3: distance-invariant travel. OPT-IN: off unless UseTravelSeconds is called (VoxelTravelSwitch does, for the launch
        //      switch --lane3-travel SECONDS). With it off nothing below runs and every other member behaves exactly as before. The owner
        //      (2026-12-18): a route's distance is fixed and only the time it takes changes. In travel mode every turn lasts
        //      TravelTurnSeconds simulated seconds whatever the zoom; the unit covers TravelDmPerSecond x that of its order, stopping
        //      mid-step where the time runs out (IntoStepDm into the next step; Position stays the last cell reached) and exactly at the
        //      end; the clock adds each turn's own seconds. The pure rule this follows, and is tested against, is VoxelTravel.cs.
        public const long TravelDmPerSecond = 10; // 1 m/s, as the ledger's turns
        private long _turnSeconds;                // travel mode: the length of the turn in progress
        public bool TravelMode { get; private set; }
        /// Travel mode: the length of every turn that BEGINS from now on (the turn in progress keeps its own).
        public long TravelTurnSeconds { get; private set; }
        /// The length of the turn in progress: travel mode's own, or the ledger's for the turn's tier.
        public long CurrentTurnSeconds => TravelMode ? _turnSeconds : VoxelLedger.TurnSeconds(TurnTier);
        /// Travel mode: decimetres already walked along the next step of the order (0: standing on Position).
        public long IntoStepDm { get; private set; }
        /// Travel mode: the last walk made (by Issue or a turn's end), for the picture of it; null with travel mode off.
        public VoxelStep LastTravelStep { get; private set; }

        /// Switches travel mode on, or changes its turn length. The first call also makes the turn in progress that long (its budget
        /// becomes speed x seconds; what was spent stays spent); later calls change only the turns that begin afterwards.
        public void UseTravelSeconds(long seconds)
        {
            if (seconds < 1) throw new ArgumentOutOfRangeException(nameof(seconds));
            long budget = checked(TravelDmPerSecond * seconds);
            if (!TravelMode)
            {
                TravelMode = true;
                _turnSeconds = seconds;
                TurnTier = TravelTier(seconds);
                BudgetDm = budget;
            }
            TravelTurnSeconds = seconds;
        }

        /// The ledger tier a travel turn's PICTURE is paced at (presentation only, VoxelPace): the largest tier whose 6 x 10^n s fits in it.
        public static int TravelTier(long seconds)
        {
            int n = 0;
            while (n < VoxelLedger.MaxTier && VoxelLedger.TurnSeconds(n + 1) <= seconds) n++;
            return n;
        }

        /// Travel mode's end of turn: the turn in progress ends (the clock adds its own seconds), the next lasts TravelTurnSeconds, and
        /// the order walks on. No zoom, tier or view is an input. If the turn in progress still has time an order under way has not
        /// walked (only after RetimeTurnInProgress lengthened it: otherwise an order under way has always walked all of its turn), that
        /// time is walked first, so the unit ends the turn where the forecast put it; the two walks come back as one.
        public VoxelStep AdvanceTurnSeconds()
        {
            if (!TravelMode) throw new InvalidOperationException("travel mode is off: UseTravelSeconds first");
            VoxelStep rest = _order.Count > 0 && RemainingDm > 0 ? ContinueTravel() : null;
            SimulatedSeconds = checked(SimulatedSeconds + _turnSeconds);
            Turn++;
            _turnSeconds = TravelTurnSeconds;
            TurnTier = TravelTier(_turnSeconds);
            BudgetDm = checked(TravelDmPerSecond * _turnSeconds);
            SpentDm = 0;
            var step = ContinueOrder();
            return rest == null ? step : Joined(rest, step);
        }

        /// Travel mode, the scale bars (VoxelScaleBar, --lane3-scales): the turn IN PROGRESS lasts `seconds` as well - the TIME in force -
        /// so its movement follows TIME both ways, as the next turns' does (the owner, 2026-12-20: "it needs to go back down as we're going
        /// back down, zooming back in, so that we keep the turn length consistent throughout"). Never shorter than the time the unit has
        /// already walked in it at TravelDmPerSecond, so the metres walked and the seconds the clock adds stay one rate; what was spent
        /// stays spent. It walks nothing: time a turn gains while an order is under way is walked when the turn ends (AdvanceTurnSeconds).
        /// Nothing else calls it: with the switch --lane3-travel alone a turn keeps the length it began with, as before.
        public void RetimeTurnInProgress(long seconds)
        {
            if (!TravelMode) throw new InvalidOperationException("travel mode is off: UseTravelSeconds first");
            if (seconds < 1) throw new ArgumentOutOfRangeException(nameof(seconds));
            long walked = (SpentDm + TravelDmPerSecond - 1) / TravelDmPerSecond;
            long length = Math.Max(seconds, walked);
            if (length == _turnSeconds) return;
            _turnSeconds = length;
            TurnTier = TravelTier(length);
            BudgetDm = checked(TravelDmPerSecond * length);
        }

        /// Two walks one after the other, as one: the end of a lengthened turn, then the next turn's (the cells and costs of both, the
        /// first's start into its step, the second's end into its step).
        private VoxelStep Joined(VoxelStep a, VoxelStep b)
        {
            var j = new VoxelStep
            {
                Accepted = true, StartIntoDm = a.StartIntoDm, PartialDm = b.PartialDm, SpentDm = a.SpentDm + b.SpentDm, Arrived = a.Arrived || b.Arrived,
                Note = b.Note.Length > 0 && b.Note != "no order" ? b.Note : a.Note,
            };
            j.Walked.AddRange(a.Walked);
            for (int i = 1; i < b.Walked.Count; i++) j.Walked.Add(b.Walked[i]);
            j.Costs.AddRange(a.Costs);
            j.Costs.AddRange(b.Costs);
            // the step the first walk ended inside, and the second went on along, is ONE leg of the picture: the first walk's part of it
            // counts in that leg, so the costs and the end's part add up to the decimetres walked and one rate holds along the whole walk
            if (a.PartialDm > 0)
            {
                if (b.Walked.Count > 1) j.Costs[a.Costs.Count] = checked(j.Costs[a.Costs.Count] + (int)a.PartialDm);
                else j.PartialDm = a.PartialDm + b.PartialDm;
            }
            LastTravelStep = j;
            return j;
        }

        /// Travel mode, mid-step: the world point reached, IntoStepDm along the straight line from Position's floor centre to the next
        /// cell's (at the step's own fraction). False when the unit stands on a cell.
        public bool TryTravelPoint(out double x, out double y, out double z)
        {
            x = y = z = 0;
            if (!TravelMode || IntoStepDm <= 0 || _order.Count == 0) return false;
            VoxelPlanet.FloorPoint(Position, out double ax, out double ay, out double az);
            VoxelPlanet.FloorPoint(_order[0], out double bx, out double by, out double bz);
            double t = IntoStepDm / (double)_orderCosts[0];
            x = ax + (bx - ax) * t; y = ay + (by - ay) * t; z = az + (bz - az) * t;
            return true;
        }

        /// Travel mode's walk: whole steps while what is left of each fits the turn, then the rest of the turn into the next step.
        private VoxelStep ContinueTravel()
        {
            var step = new VoxelStep { Accepted = true, StartIntoDm = IntoStepDm };
            LastTravelStep = step;
            step.Walked.Add(Position);
            if (_order.Count == 0) { step.Note = "no order"; return step; }
            while (_order.Count > 0)
            {
                int cost = _orderCosts[0];
                if (cost < 0) { step.Note = "the route is broken"; _order.Clear(); _orderCosts.Clear(); IntoStepDm = 0; break; }
                long need = cost - IntoStepDm;
                if (need > RemainingDm)
                {
                    long part = RemainingDm;
                    if (part > 0) { IntoStepDm += part; SpentDm += part; TotalSpentDm += part; step.SpentDm += part; step.PartialDm = part; }
                    step.Note = $"stopped for the turn {VoxelLedger.Metres(IntoStepDm)} into a {VoxelLedger.Metres(cost)} step";
                    break;
                }
                Position = _order[0];
                _order.RemoveAt(0);
                _orderCosts.RemoveAt(0);
                IntoStepDm = 0;
                SpentDm += need; TotalSpentDm += need; Steps++;
                step.SpentDm += need;
                step.Walked.Add(Position);
                step.Costs.Add((int)need);
            }
            if (_order.Count == 0 && step.StepsWalked > 0) { step.Arrived = true; OrdersArrived++; step.Note = "arrived"; }
            return step;
        }

        /// Travel mode: the most turn stops a forecast lists. Past it the turns are counted, not listed, and the last stop (the arrival)
        /// keeps its true turn number. The demo rebuilds the order's forecast and its labels every frame, and short turns on a long route
        /// could otherwise ask for hundreds of thousands of them.
        public const int MaxTravelStops = 1000;

        /// Travel mode's forecast: a turn ends where its time runs out, mid-step or not; each stop names the last cell reached by then.
        private static List<VoxelTurnStop> TravelSplit(IReadOnlyList<VoxelCellId> path, IReadOnlyList<int> costs, long firstIntoDm, long remainingDm, long allowanceDm, out string none)
        {
            none = null;
            var stops = new List<VoxelTurnStop>();
            if (path == null || path.Count < 2) { none = "already there"; return stops; }
            if (allowanceDm < 1) { none = "a turn moves nothing"; return stops; }
            int turn = 1;
            long budget = remainingDm, left = remainingDm, spent = 0;
            for (int i = 0; i < costs.Count; i++)
            {
                long need = costs[i] - (i == 0 ? firstIntoDm : 0);
                while (need > left)
                {
                    if (stops.Count >= MaxTravelStops - 1)
                    {
                        // past the cap: the turns that end inside this step are counted, not listed (the same arithmetic, all at once)
                        long ends = 1 + (need - left - 1) / allowanceDm;
                        need -= left + (ends - 1) * allowanceDm;
                        turn = (int)Math.Min(int.MaxValue, turn + ends);
                        budget = left = allowanceDm;
                        spent = 0;
                        break;
                    }
                    need -= left; spent += left;
                    stops.Add(new VoxelTurnStop(turn, i, path[i], spent, 0, budget, (costs[i] - need) / (double)costs[i])); // ends this far into step i
                    turn++;
                    budget = left = allowanceDm;
                    spent = 0;
                }
                left -= need;
                spent += need;
            }
            stops.Add(new VoxelTurnStop(turn, path.Count - 1, path[path.Count - 1], spent, left, budget));
            return stops;
        }

        public VoxelWalker(VoxelPlanet planet, VoxelCellId start, int tier = 0)
        {
            _p = planet ?? throw new ArgumentNullException(nameof(planet));
            if (!planet.IsCell(start)) throw new ArgumentException("the start must be a walk cell");
            Position = start;
            TurnTier = tier;
            BudgetDm = VoxelLedger.TurnBudgetDm(tier);
        }

        /// Everything the view must never change, in one string (the zoom-invariance and orbit checks compare it).
        public string StateKey() =>
            $"pos {Position} turn {Turn} tier {TurnTier} budget {BudgetDm} spent {SpentDm} total {TotalSpentDm} steps {Steps} clock {SimulatedSeconds} s order {_order.Count}" +
            (_order.Count > 0 ? $" to {_order[_order.Count - 1]}" : "") +
            (TravelMode ? $" travel turn {_turnSeconds} s next {TravelTurnSeconds} s into {IntoStepDm}" : "");

        /// Round 31: a level-0 destination is walked over 1 m cells (round 24's walk); a coarse one (level >= 1) is routed over its
        /// level's cells and stood on at real walk cells (VoxelRoute.FindCoarse).
        public VoxelPlan Plan(VoxelCellId destination) => destination.Level == 0 ? VoxelRoute.Find(_p, Position, destination) : VoxelRoute.FindCoarse(_p, Position, destination);

        public VoxelStep Issue(VoxelCellId destination) => Issue(Plan(destination));

        /// Round 31: commit exactly a plan already shown (preview = commit), provided it starts where the unit stands.
        public VoxelStep Issue(VoxelPlan plan)
        {
            if (plan == null || !plan.Ok) return new VoxelStep { Accepted = false, Note = plan?.Refusal ?? "no plan", Walked = { Position } };
            if (plan.Path.Count == 0 || plan.Path[0] != Position) return new VoxelStep { Accepted = false, Note = "the plan does not start where the unit stands", Walked = { Position } };
            _order.Clear(); _orderCosts.Clear();
            IntoStepDm = 0; // travel mode: a new order starts from the cell the unit last reached (always 0 with travel mode off)
            for (int i = 1; i < plan.Path.Count; i++) { _order.Add(plan.Path[i]); _orderCosts.Add(plan.StepCosts[i - 1]); }
            OrderLevel = plan.RouteLevel;
            OrdersIssued++;
            return ContinueOrder();
        }

        public VoxelStep ContinueOrder()
        {
            if (TravelMode) return ContinueTravel(); // Lane 3: opt-in; never taken with travel mode off
            var step = new VoxelStep { Accepted = true };
            step.Walked.Add(Position);
            if (_order.Count == 0) { step.Note = "no order"; return step; }
            while (_order.Count > 0)
            {
                int cost = _orderCosts[0];
                if (cost < 0) { step.Note = "the route is broken"; _order.Clear(); _orderCosts.Clear(); break; }
                if (cost > RemainingDm)
                {
                    step.Note = step.StepsWalked == 0
                        ? $"waits: the next step costs {VoxelLedger.Metres(cost)}, {VoxelLedger.Metres(RemainingDm)} left"
                        : $"stopped for the turn: the next step costs {VoxelLedger.Metres(cost)}, {VoxelLedger.Metres(RemainingDm)} left";
                    break;
                }
                Position = _order[0];
                _order.RemoveAt(0);
                _orderCosts.RemoveAt(0);
                SpentDm += cost; TotalSpentDm += cost; Steps++;
                step.SpentDm += cost;
                step.Walked.Add(Position);
                step.Costs.Add(cost);
            }
            if (_order.Count == 0 && step.StepsWalked > 0)
            {
                step.Arrived = true;
                OrdersArrived++;
                step.Note = "arrived";
            }
            return step;
        }

        public VoxelStep AdvanceTurn(int tier)
        {
            if (TravelMode) return AdvanceTurnSeconds(); // Lane 3: opt-in; in travel mode the tier (a zoom's) is not an input
            SimulatedSeconds = checked(SimulatedSeconds + VoxelLedger.TurnSeconds(TurnTier)); // round 34 B: the turn that ends, whole
            Turn++;
            TurnTier = tier;
            BudgetDm = VoxelLedger.TurnBudgetDm(tier);
            SpentDm = 0;
            return ContinueOrder();
        }

        public bool Cancel()
        {
            if (_order.Count == 0) return false;
            _order.Clear();
            _orderCosts.Clear();
            IntoStepDm = 0; // travel mode: the unit stands on the cell it last reached (always 0 with travel mode off)
            OrdersCancelled++;
            return true;
        }

        /// The forecast of a route from where the unit stands: turn 1 from the movement left, later turns at `allowanceDm` each.
        public List<VoxelTurnStop> Forecast(VoxelPlan plan, long allowanceDm, out string none) =>
            TravelMode ? TravelSplit(plan.Path, plan.StepCosts, 0, RemainingDm, checked(TravelDmPerSecond * TravelTurnSeconds), out none) // Lane 3: opt-in
                       : VoxelForecast.Split(plan.Path, plan.StepCosts, RemainingDm, allowanceDm, out none);

        /// The forecast of the committed order (what is left of it).
        public List<VoxelTurnStop> OrderForecast(long allowanceDm, out string none)
        {
            var path = new List<VoxelCellId> { Position };
            path.AddRange(_order);
            if (TravelMode) return TravelSplit(path, _orderCosts, IntoStepDm, RemainingDm, checked(TravelDmPerSecond * TravelTurnSeconds), out none); // Lane 3: opt-in
            return VoxelForecast.Split(path, _orderCosts, RemainingDm, allowanceDm, out none);
        }
    }

    // ---------------------------------------------------------------------- the ledger

    /// Round 28's scale ledger (design/round28-scale-ledger.csv, shipped verbatim as Resources/LedgeRPG/round28-scale-ledger.csv):
    /// level k has cubes of 2^k m and hexes of 2^(k+1) m; decimal tier n = floor(log10(2^k)) (the number of digits of 2^k, less
    /// one; round 24's BrickScaleLadder.TimeTierAt, the same rule); a turn is 6 x 10^n s; at 1 m/s its movement is 6 x 10^n m.
    /// The HUD reads the CSV rows; the code's own arithmetic cross-checks every row (CrossCheck).
    /// Round 34 B (the owner: "we scale the time up when we zoom out, so that the character can move faster to their destination, but
    /// then we don't scale down as we zoom back in ... We should probably distinguish, in the code if not in the UI, the difference
    /// between the visual scale (powers of 2) and the game scale (powers of 10)"). THREE quantities, kept apart:
    ///   1. the VISUAL level k (powers of two) - the camera's distance, the drawn cubes, the pick's level: a VIEW (VoxelZoom);
    ///   2. the GAMEPLAY tier n (powers of ten) - a turn of 6 x 10^n s, 6 x 10^n m of movement at 1 m/s, set when a turn begins
    ///      from the visual level it is ended at (VoxelLedger.TierAt; VoxelWalker.TurnTier): RULES;
    ///   3. WALL-CLOCK playback - how fast a walk is SHOWN to a person (metres of walk per real second): PRESENTATION, never rules.
    /// Round 31 showed a walk at its TURN's tier (a whole turn plays in about TurnPlaySeconds); the turn's tier is set when the turn
    /// begins and the zoom never changes it, so a short local walk given after zooming back in, inside a turn begun far out, played at
    /// the far-out rate: near-instant. The playback is the presentation's own quantity here (PictureTier).
    public static class VoxelPace
    {
        /// The wall-clock seconds a whole turn of the picture's scale takes to play (round 31: about one second).
        public const double TurnPlaySeconds = 1.0;

        /// The scale (a tier, powers of ten) a NEW walk's picture plays at: the SMALLER of the turn's tier n (rules: a whole turn still
        /// plays in about TurnPlaySeconds) and the tier of the visual level k the walk starts at (the view: about 6 x 10^TierAt(k) m a
        /// second). Zooming in slows the picture of a new walk to the scale on screen; a walk given far out still plays at the far-out
        /// rate where it is watched from far out (a turn's movement committed and paid at its tier: kept). Presentation only: what a
        /// walk costs, where it goes and every turn's movement are the walker's, which never reads this. A picture already playing
        /// keeps the rate it started with (its step times are set when it starts): a zoom never makes the unit jump.
        public static int PictureTier(int turnTier, int cameraLevel) => Math.Min(turnTier, VoxelLedger.TierAt(cameraLevel));

        /// Metres of walk SHOWN per wall-clock second at a picture tier: a whole turn of that tier (6 x 10^n m at 1 m/s) in
        /// TurnPlaySeconds. With the walk's game speed 1 m/s this is also simulated seconds shown per wall-clock second.
        public static double MetresPerWallSecond(int pictureTier) => VoxelLedger.TurnSeconds(pictureTier) / TurnPlaySeconds;

        /// Lane 3, the scale bars (approved by the owner 2026-12-20: "playback speed could follow each turn's own length, instead of
        /// stepping by tens, so every turn shows in about 1 second whatever its length"): metres of walk SHOWN per wall-clock second for
        /// a walk of a turn `turnSeconds` long - that turn's reach at the walker's TravelDmPerSecond, over TurnPlaySeconds. Continuous in
        /// the turn's length (a 1 h turn and a 2 h turn both play in TurnPlaySeconds) and blind to the camera (a long turn watched from
        /// close up plays as fast as from far out). Presentation only, like the rest of VoxelPace: nothing the walker does reads it.
        public static double MetresPerWallSecondOfTurn(long turnSeconds) => Math.Max(1, turnSeconds) * (VoxelWalker.TravelDmPerSecond / 10.0) / TurnPlaySeconds;
    }

    /// Round 34 B (the packet: "No double integration of time on Enter or L"): at most ONE turn ends in a frame. The player's end of
    /// turn (Enter) and live mode's own end of turn both ran in one frame when Enter's turn walked nothing and live mode was armed -
    /// Enter pressed with L (the switch to live re-arms it), or in live mode the frame its wait for the view ended.
    public static class VoxelTurns
    {
        /// Whether live mode ends a turn by itself in this frame: BrickLive's rule (live, an order, nothing playing, not stalled), and
        /// never in a frame in which a turn has already ended.
        public static bool AutoAdvance(MoveMode mode, bool hasOrder, bool walking, bool stalled, bool turnEndedThisFrame) =>
            !turnEndedThisFrame && BrickLive.ShouldAdvance(mode, hasOrder, walking, stalled);

        /// Whether live mode waits (stalled) after an end of turn: in live mode, the order still there and nothing walked (a step no
        /// whole turn of this tier pays) - whoever ended the turn. `byLiveMode`: live mode ended it itself (not the player's Enter).
        /// Round 34 B: rounds 19 to 33 set the stall only when live mode ended the turn, so the player's Enter in live mode with live
        /// mode armed walked nothing and live mode then ended a turn of its own after it: two turns of time for one key. Enter now
        /// leaves live mode waiting exactly as its own turn would (byLiveMode is kept for the record; it no longer decides).
        public static bool StallsAfter(MoveMode mode, bool byLiveMode, bool hasOrder, int stepsWalked) => mode == MoveMode.Live && hasOrder && stepsWalked == 0;
    }

    public static class VoxelLedger
    {
        /// The documented ceiling: movement is kept in decimetres in a long; 60 x 10^17 dm fits, 60 x 10^18 would not.
        public const int MaxTier = 17;
        public const string ResourcePath = "LedgeRPG/round28-scale-ledger";

        public static int TierAt(int k)
        {
            if (k < 0 || k > 62) throw new ArgumentOutOfRangeException(nameof(k));
            return (1L << k).ToString(CultureInfo.InvariantCulture).Length - 1;
        }

        public static long Pow10(int n)
        {
            if (n < 0 || n > 18) throw new ArgumentOutOfRangeException(nameof(n));
            long v = 1;
            for (int i = 0; i < n; i++) v = checked(v * 10);
            return v;
        }

        public static long CubeEdgeM(int k) => 1L << k;
        public static long HexWidthM(int k) => 1L << (k + 1);
        public static long TurnSeconds(int tier) => checked(6 * Pow10(tier));

        public static long TurnBudgetDm(int tier)
        {
            if (tier < 0 || tier > MaxTier)
                throw new ArgumentOutOfRangeException(nameof(tier), $"tier {tier}: the documented ceiling is tier {MaxTier} (decimetres in a long)");
            return checked(60 * Pow10(tier));
        }

        public static string ZoomName(int k) => "x" + (1L << k).ToString(CultureInfo.InvariantCulture);

        /// Decimetres in plain words: "6.0 m", "60 m", "6 km", "60,000 km".
        public static string Metres(long dm)
        {
            if (dm < 1000) return (dm / 10).ToString(CultureInfo.InvariantCulture) + "." + (Math.Abs(dm) % 10).ToString(CultureInfo.InvariantCulture) + " m";
            long m = dm / 10;
            if (m < 10000) return m.ToString("#,0", CultureInfo.InvariantCulture) + " m";
            double km = m / 1000.0;
            return km.ToString(km < 100 ? "#,0.#" : "#,0", CultureInfo.InvariantCulture) + " km";
        }

        /// A turn's length in plain words, rounded honestly: exact for seconds to hours, "about" for days and longer.
        public static string TurnLabel(long seconds)
        {
            if (seconds < 60) return seconds.ToString(CultureInfo.InvariantCulture) + " s";
            if (seconds < 3600 && seconds % 60 == 0) return (seconds / 60).ToString(CultureInfo.InvariantCulture) + " min";
            if (seconds < 86400)
            {
                long h = seconds / 3600, min = (seconds % 3600) / 60;
                string exact = h.ToString(CultureInfo.InvariantCulture) + " h" + (min > 0 ? " " + min.ToString(CultureInfo.InvariantCulture) + " min" : "");
                return h >= 10 ? exact + $" (about {Math.Round(seconds / 3600.0).ToString(CultureInfo.InvariantCulture)} hours)" : exact;
            }
            double days = seconds / 86400.0;
            if (days < 30)
            {
                double weeks = days / 7.0;
                return days.ToString("0.0", CultureInfo.InvariantCulture) + " days" +
                       (weeks >= 0.75 ? $" (about {Math.Round(weeks).ToString(CultureInfo.InvariantCulture)} week{(Math.Round(weeks) == 1 ? "" : "s")})" : "");
            }
            if (days < 365.2425)
                return days.ToString("0.0", CultureInfo.InvariantCulture) + $" days (about {Math.Round(days / 7.0).ToString(CultureInfo.InvariantCulture)} weeks, roughly " +
                       (days / 30.436875).ToString("0.0", CultureInfo.InvariantCulture) + " months)";
            double years = days / 365.2425;
            return days.ToString("#,0", CultureInfo.InvariantCulture) + " days (about " + years.ToString("0.0", CultureInfo.InvariantCulture) + " years)";
        }

        public sealed class Row
        {
            public int K, Children, Tier;
            public long CubeEdgeM, HexWidthM, TurnSeconds, MoveM;
            public string MoveInCubes, MoveInHexes, Camera;
            public double MoveInCubesValue => Fraction(MoveInCubes);
            public double MoveInHexesValue => Fraction(MoveInHexes);
        }

        public static double Fraction(string s)
        {
            int slash = s.IndexOf('/');
            if (slash < 0) return double.Parse(s, CultureInfo.InvariantCulture);
            return double.Parse(s.Substring(0, slash), CultureInfo.InvariantCulture) / double.Parse(s.Substring(slash + 1), CultureInfo.InvariantCulture);
        }

        public static List<Row> Parse(string csv)
        {
            var rows = new List<Row>();
            var lines = csv.Replace("\r", "").Split('\n');
            for (int i = 1; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                var f = line.Split(',');
                if (f.Length < 10) throw new FormatException($"ledger line {i + 1}: {f.Length} fields");
                rows.Add(new Row
                {
                    K = int.Parse(f[0], CultureInfo.InvariantCulture),
                    CubeEdgeM = long.Parse(f[1], CultureInfo.InvariantCulture),
                    HexWidthM = long.Parse(f[2], CultureInfo.InvariantCulture),
                    Children = int.Parse(f[3], CultureInfo.InvariantCulture),
                    Tier = int.Parse(f[4], CultureInfo.InvariantCulture),
                    TurnSeconds = long.Parse(f[5], CultureInfo.InvariantCulture),
                    MoveM = long.Parse(f[6], CultureInfo.InvariantCulture),
                    MoveInCubes = f[7],
                    MoveInHexes = f[8],
                    Camera = f[9],
                });
            }
            return rows;
        }

        /// Every row against the code's own exact arithmetic; the mismatches (empty: the ledger and the code agree).
        public static List<string> CrossCheck(IReadOnlyList<Row> rows)
        {
            var bad = new List<string>();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.K != i) bad.Add($"row {i}: k {r.K}");
                if (r.CubeEdgeM != CubeEdgeM(r.K)) bad.Add($"k {r.K}: cube {r.CubeEdgeM}");
                if (r.HexWidthM != HexWidthM(r.K)) bad.Add($"k {r.K}: hex {r.HexWidthM}");
                if (r.Children != 8) bad.Add($"k {r.K}: children {r.Children}");
                if (r.Tier != TierAt(r.K)) bad.Add($"k {r.K}: tier {r.Tier} vs {TierAt(r.K)}");
                if (r.TurnSeconds != TurnSeconds(r.Tier)) bad.Add($"k {r.K}: turn {r.TurnSeconds}");
                if (r.MoveM != TurnSeconds(r.Tier)) bad.Add($"k {r.K}: move {r.MoveM}");
                if (Math.Abs(r.MoveInCubesValue - (double)r.MoveM / r.CubeEdgeM) > 1e-9) bad.Add($"k {r.K}: move/C {r.MoveInCubes}");
                if (Math.Abs(r.MoveInHexesValue - (double)r.MoveM / r.HexWidthM) > 1e-9) bad.Add($"k {r.K}: move/H {r.MoveInHexes}");
                if (r.Camera != ZoomName(r.K)) bad.Add($"k {r.K}: camera {r.Camera}");
            }
            return bad;
        }
    }

    // ---------------------------------------------------------------------- round 33: the Astronomical Model, as data in one place

    /// Round 33, revision 2 (the Astronomical Model of 2026-12-14; the owner: "Keep every number as data in one place"): ONE source
    /// for every astronomy number. The card's numbers are read BY JSON PATH from the supplied constants file itself, shipped as
    /// round33-stellar-system-constants.json - the supplied file with five personal names withheld (this repository is public) and
    /// nothing else changed. Track B's own rows - the choices the card leaves open (PROVISIONAL parameters), the stand-ins' drawing
    /// rules and colours, and the identity of the source (its revision and SHA-256) - are round33-astronomy.csv, which re-types no
    /// value of the constants file (CrossCheck: none of its keys is a path of the constants file). The profile is
    /// round33-world-profile.csv, the supplied file byte for byte. The player loads all three with Resources.Load; the .NET tests read
    /// the same files off disk. Data.Number(key) reads either by name. CrossCheck recomputes every derived value of the constants
    /// file from its primary ones and holds the shipped files to the identities the CSV records, as VoxelLedger does for the scale
    /// ladder. A WORKING MODEL, not canon.
    /// Round 34 A (the owner's second update of 2026-12-14, "a flatter world, on trial"): the player loads the round34-* files - the
    /// supplied files of revision "2026-12-14, second: flatter world on trial" (the pole 5,746.4 km from the centre, was 10,070.7;
    /// the Ring's tube 2,917 km, was 6,508.9), shipped the same way (the profile byte for byte; the constants file with eleven
    /// personal names withheld). The round33-* files stay beside them unchanged: round 33 r2's data (b8's lens), which the round 33
    /// tests keep testing. The code reads either revision; only these three paths choose the one the player builds.
    public static class VoxelAstronomy
    {
        public const string ResourcePath = "LedgeRPG/round34-astronomy";
        public const string ConstantsResourcePath = "LedgeRPG/round34-stellar-system-constants";
        public const string ProfileResourcePath = "LedgeRPG/round34-world-profile";

        public sealed class Entry { public string Key, Value, Unit, Source, Note; }

        public sealed class Data
        {
            /// Track B's rows (round33-astronomy.csv), in file order.
            public readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>();
            public readonly List<string> Keys = new List<string>();
            /// The constants file, parsed: objects Dictionary<string, object>, arrays List<object>, numbers double, strings, bool, null.
            public Dictionary<string, object> Constants;
            public LensProfile Profile;
            /// The SHA-256 (hex) of the constants file and of the profile AS LOADED (CrossCheck holds them to the CSV's records).
            public string ConstantsSha256, ProfileSha256;

            /// A value of the constants file by its dotted path; false where the path is not there (a JSON null is found, as null).
            public bool Find(string path, out object value)
            {
                value = null;
                object at = Constants;
                foreach (var part in path.Split('.'))
                    if (!(at is Dictionary<string, object> obj) || !obj.TryGetValue(part, out at)) return false;
                value = at;
                return true;
            }
            public bool Has(string key) => Entries.ContainsKey(key) || Find(key, out _);
            public bool IsNull(string path) => Find(path, out var v) && v == null;
            public string Text(string key)
            {
                if (Entries.TryGetValue(key, out var e)) return e.Value;
                if (Find(key, out var v) && v is string s) return s;
                throw new KeyNotFoundException("astronomy data has no text '" + key + "'");
            }
            public double Number(string key)
            {
                if (Entries.TryGetValue(key, out var e)) return double.Parse(e.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
                if (Find(key, out var v) && v is double x) return x;
                throw new KeyNotFoundException("astronomy data has no number '" + key + "'");
            }
            public List<object> List(string path) => Find(path, out var v) && v is List<object> l ? l : throw new KeyNotFoundException("the constants file has no list '" + path + "'");
            /// A length stored in km, in metres.
            public double Metres(string key) => Number(key) * 1000.0;
            public double Radians(string key) => Number(key) * Math.PI / 180.0;
            public (float r, float g, float b) Rgb(string key)
            {
                var p = Text(key).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length != 3) throw new FormatException("astronomy data '" + key + "' is not three numbers");
                float F(string q) => float.Parse(q, NumberStyles.Float, CultureInfo.InvariantCulture);
                return (F(p[0]), F(p[1]), F(p[2]));
            }
            /// The constants file's own revision field.
            public string Revision => Text("revision");
            public string Caveat => Text("caveat");
            public string CaveatUpdate => Text("caveat.update");
            public string Status => Text("status");
            public string TorusIdentifier => Text("ring.identifier");
            public bool TorusDrawn => Number("ring.drawn") != 0;
            public double TorusCentreRadius => Metres("ring.centre_line_radius_km");
            public double TorusTubeRadius => Metres("ring.tube_radius_km");
            public double TorusOuterRadius => TorusCentreRadius + TorusTubeRadius;
            /// Round 34 A: the Ring's density (kg/m3). The second revision of 2026-12-14 renamed the key: ring.density_kg_m3 (its Ring
            /// is far denser than rock); the first named it ring.rock_density_kg_m3. Read under either name, the new one first; a
            /// file with both, or neither, is refused by CrossCheck. Data only: nothing is drawn from it.
            public double RingDensity => Find("ring.density_kg_m3", out var v) && v is double x ? x : Number("ring.rock_density_kg_m3");
            /// The Sun's and the Rift's distance from the world's centre: the Sun-Rift orbit's radius.
            public double OrbitDistance => Metres("sun_rift_orbit.radius_km");
            public double TiltDeg => Number("world.tilt_deg_between_equator_and_sun_rift_orbit");
            /// The Sun stand-in's radius: the card's working radius.
            public double SunRadius => Metres("sun.radius_km_working");
            public double CircuitDays => Number("sun_rift_orbit.circuit_days");
            public double DayHours => Number("world.day_hours");
            public double SpinHoursAgainstTheStars => Number("world.spin_period_hours_against_the_stars");
            /// The Moon's loop's far point from its star (the card's placeholder rule).
            public double MoonFarPoint => Metres("moon.placeholder_rule.far_point_from_star_km");
            /// The Moon stand-in's diameter (metres): the card's yardstick, read WHOLE from the constants file's moon.size text ("not
            /// decided; yardstick 3,475 km wide") - round 33 adjudication: b3 re-typed it in the CSV and checked it by substring, which
            /// a truncated copy would also pass. PROVISIONAL: the card leaves the size undecided (Track B's moon.size_choice).
            public double MoonDiameter => YardstickKm(Text("moon.size")) * 1000.0;
        }

        /// The three files: Track B's rows (key,value,unit,source,note), the constants file (JSON) and the profile
        /// (r_km,z_km,normal_r,normal_z,weight_g).
        public static Data Parse(string astronomyCsv, string constantsJson, string profileCsv)
        {
            var d = new Data();
            var lines = astronomyCsv.Replace("\r", "").Split('\n');
            if (lines.Length == 0 || lines[0].Trim() != "key,value,unit,source,note") throw new FormatException("astronomy data: the header is not key,value,unit,source,note");
            for (int i = 1; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                var f = SplitCsv(line);
                if (f.Count != 5) throw new FormatException($"astronomy data line {i + 1}: {f.Count} fields (five; a field with commas in double quotes)");
                if (d.Entries.ContainsKey(f[0])) throw new FormatException($"astronomy data line {i + 1}: '{f[0]}' twice");
                d.Entries[f[0]] = new Entry { Key = f[0], Value = f[1], Unit = f[2], Source = f[3], Note = f[4] };
                d.Keys.Add(f[0]);
            }
            d.Constants = ParseJson(constantsJson) as Dictionary<string, object> ?? throw new FormatException("the constants file is not a JSON object");
            d.ConstantsSha256 = Sha256Hex(constantsJson);
            d.Profile = ParseProfile(profileCsv);
            d.ProfileSha256 = Sha256Hex(profileCsv);
            return d;
        }

        /// The SHA-256 (lower-case hex) of a text's UTF-8 bytes - the file's bytes for the shipped files (ASCII, no byte-order mark).
        public static string Sha256Hex(string text)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var sb = new StringBuilder(64);
                foreach (byte b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        public static LensProfile ParseProfile(string csv)
        {
            var lines = csv.Replace("\r", "").Split('\n');
            if (lines.Length == 0 || lines[0].Trim() != "r_km,z_km,normal_r,normal_z,weight_g") throw new FormatException("world profile: the header is not r_km,z_km,normal_r,normal_z,weight_g");
            var r = new List<double>(); var z = new List<double>(); var nr = new List<double>(); var nz = new List<double>(); var w = new List<double>();
            for (int i = 1; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                var f = line.Split(',');
                if (f.Length != 5) throw new FormatException($"world profile line {i + 1}: {f.Length} fields");
                double P(string q) => double.Parse(q, NumberStyles.Float, CultureInfo.InvariantCulture);
                r.Add(P(f[0]) * 1000.0); z.Add(P(f[1]) * 1000.0); nr.Add(P(f[2])); nz.Add(P(f[3])); w.Add(P(f[4]));
            }
            return new LensProfile(r.ToArray(), z.ToArray(), nr.ToArray(), nz.ToArray(), w.ToArray());
        }

        /// The yardstick in the card's moon.size text: exactly one "yardstick N km" with N a whole number (thousands may be grouped
        /// with commas); anything else throws.
        public static double YardstickKm(string size)
        {
            var m = System.Text.RegularExpressions.Regex.Matches(size ?? "", @"(?<![\w,.])yardstick (\d{1,3}(?:,\d{3})+|\d+) km\b");
            if (m.Count != 1) throw new FormatException($"moon.size: no single 'yardstick N km' in [{size}]");
            return double.Parse(m[0].Groups[1].Value.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture);
        }

        /// One CSV line split into fields: commas separate them; a field in double quotes may hold commas, and a doubled quote inside
        /// it is one quote (round 33 adjudication: the card's caveat lines carry commas).
        public static List<string> SplitCsv(string line)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else sb.Append(c);
                }
                else if (c == '"' && sb.Length == 0) quoted = true;
                else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            if (quoted) throw new FormatException("astronomy data: a quoted field is not closed");
            fields.Add(sb.ToString());
            return fields;
        }

        /// Round 34 A: the decimals a number of the file is written to (its shortest round-trip form: 2.78 -> 2, 1.589 -> 3, 25 -> 0).
        public static int DecimalsOf(double x)
        {
            string s = x.ToString("R", CultureInfo.InvariantCulture);
            if (s.IndexOfAny(new[] { 'E', 'e' }) >= 0) throw new FormatException($"{s}: a number with an exponent has no stated decimals");
            int dot = s.IndexOf('.');
            return dot < 0 ? 0 : s.Length - dot - 1;
        }

        private static bool IsSha256(string s)
        {
            if (s == null || s.Length != 64) return false;
            foreach (char c in s) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            return true;
        }

        /// Every derived value of the constants file recomputed from its primary ones, the profile held to the constants file, and the
        /// shipped files held to the identities Track B's rows record; the mismatches (empty: all agree). Fails loudly: the player
        /// logs and shows them, the tests assert none.
        public static List<string> CrossCheck(Data d)
        {
            var bad = new List<string>();
            void Need(bool ok, string what) { if (!ok) bad.Add(what); }
            var inv = CultureInfo.InvariantCulture;
            try
            {
                // the source: the files as loaded are the ones the rows record, of the revision they record
                Need(d.Text("source.revision") == d.Revision, $"the constants file is revision {d.Revision}, the data records {d.Text("source.revision")}");
                Need(d.ConstantsSha256 == d.Text("source.constants_sha256"), $"the constants file as loaded hashes to {d.ConstantsSha256}, not the recorded {d.Text("source.constants_sha256")}");
                Need(d.ProfileSha256 == d.Text("world.profile_sha256"), $"the profile as loaded hashes to {d.ProfileSha256}, not the supplied file's {d.Text("world.profile_sha256")}");
                Need(IsSha256(d.Text("source.sha256")) && IsSha256(d.Text("source.constants_sha256")), "a recorded SHA-256 is not 64 lower-case hex digits");
                // one place: no row of Track B's re-types a value of the constants file; every row has a source
                foreach (var key in d.Keys) if (d.Find(key, out _)) bad.Add($"{key}: re-types a value of the constants file");
                foreach (var key in d.Keys) if (string.IsNullOrEmpty(d.Entries[key].Source)) bad.Add($"{key}: no source");
                // the lens: the profile against the constants file
                var p = d.Profile;
                double R = d.Metres("world.rim_radius_km"), Z0 = d.Metres("world.polar_half_height_km");
                Need(p.R[0] == 0 && Math.Abs(p.RimRadius - R) < 1e-6, $"profile runs from {p.R[0]} to {p.RimRadius} m, not 0 to the rim radius {R} m");
                Need(Math.Abs(p.PoleHeight - Z0) < 1e-6, $"profile's pole height {p.PoleHeight} m vs the polar half-height {Z0} m");
                Need(p.Z[p.Rows - 1] == 0, $"profile's rim height {p.Z[p.Rows - 1]} m, not 0 (the faces meet at the rim)");
                for (int i = 1; i < p.Rows; i++)
                {
                    if (Math.Abs(p.R[i] - p.R[i - 1] - p.Step) > 1e-6) { bad.Add($"profile row {i}: r step {p.R[i] - p.R[i - 1]} m, not {p.Step} m"); break; }
                    if (p.Z[i] > p.Z[i - 1]) { bad.Add($"profile row {i}: z rises toward the rim"); break; }
                }
                for (int i = 0; i < p.Rows; i++)
                    if (Math.Abs(Math.Sqrt(p.NR[i] * p.NR[i] + p.NZ[i] * p.NZ[i]) - 1) > 2e-5) { bad.Add($"profile row {i}: the normal is not unit"); break; }
                Need(p.NR[0] == 0 && p.NZ[0] == 1, "profile's pole normal is not the axis");
                // round 34 A: to the precision the file states it (1.589 in the first revision of 2026-12-14, 2.78 in the second;
                // 16,000 / 5,746.4 = 2.7844, which three decimals would have refused)
                double wh = d.Number("world.width_over_height");
                Need(Math.Abs(Math.Round(R / Z0, DecimalsOf(wh)) - wh) < 1e-9, $"width over height {R / Z0:0.0000} vs {wh}");
                double rim = d.Number("world.faces_at_rim_deg_from_equator_plane");
                double lastSeg = Math.Atan2(p.Z[p.Rows - 2] - p.Z[p.Rows - 1], p.Step) * 180 / Math.PI, lastNormal = Math.Atan2(p.NR[p.Rows - 1], p.NZ[p.Rows - 1]) * 180 / Math.PI;
                Need(Math.Abs(lastSeg - rim) < 0.5 && Math.Abs(lastNormal - rim) < 0.5, $"faces at the rim: last segment {lastSeg:0.00} deg, last normal {lastNormal:0.00} deg, vs {rim} deg");
                int fivePc = 0;
                foreach (var row in d.List("world.profile_every_5_percent.rows"))
                {
                    var c = (List<object>)row;
                    double share = (double)c[0], rKm = (double)c[1], zKm = (double)c[2], h = p.HeightAt(rKm * 1000) / 1000;
                    Need(Math.Abs(share * R / 1000 - rKm) < 1e-6, $"profile_every_5_percent: r {rKm} km is not {share} of the rim");
                    Need(Math.Abs(h - zKm) <= 0.5 + 1e-9, $"profile_every_5_percent: the profile gives {h:0.0} km at r {rKm} km, the constants file {zKm} km");
                    fivePc++;
                }
                Need(fivePc == 21, $"profile_every_5_percent has {fivePc} rows, not 21");
                // the Ring
                double rc = d.Number("ring.centre_line_radius_km"), rt = d.Number("ring.tube_radius_km");
                Need(Math.Round(rc - rt) == d.Number("ring.inner_face_radius_km"), $"ring inner face {rc - rt:0.0} km vs {d.Number("ring.inner_face_radius_km")}");
                Need(Math.Round(rc + rt) == d.Number("ring.outer_edge_radius_km"), $"ring outer edge {rc + rt:0.0} km vs {d.Number("ring.outer_edge_radius_km")}");
                Need(rc - rt > R / 1000, "the Ring's inner face is not beyond the rim");
                // round 34 A: the Ring's density under its one name (ring.density_kg_m3 in the second revision, ring.rock_density_kg_m3
                // in the first), and the tube it gives with the Ring's mass (the torus volume 2 pi^2 rc rt^2; the Earth's mass as the
                // file's own world.mass_kg / world.mass_earths): within 0.5 % (its inputs are rounded: 11.89 Earths, 2,917 km)
                bool newKey = d.Find("ring.density_kg_m3", out _), oldKey = d.Find("ring.rock_density_kg_m3", out _);
                Need(newKey != oldKey, newKey ? "the Ring's density is under both names (density_kg_m3 and rock_density_kg_m3)" : "the Ring has no density (density_kg_m3, or rock_density_kg_m3 before the second revision of 2026-12-14)");
                if (newKey != oldKey)
                {
                    double earth = d.Number("world.mass_kg") / d.Number("world.mass_earths");
                    double rho = d.Number("ring.mass_earths") * earth / (2 * Math.PI * Math.PI * rc * 1000 * Math.Pow(rt * 1000, 2));
                    Need(Math.Abs(rho / d.RingDensity - 1) <= 0.005, $"the Ring's mass in its tube gives {rho:#,0} kg/m3, the file {d.RingDensity:#,0} kg/m3");
                }
                // the Sun and the Rift: one distance; the disc from the radius; the Rift's rule
                double D = d.Number("sun_rift_orbit.radius_km");
                Need(d.Number("sun.distance_from_world_km") == D && d.Number("rift.distance_from_world_km") == D, "the Sun's, the Rift's and the orbit's distances differ");
                Need(d.Text("rift.position") == "always exactly opposite the Sun", "rift.position is not 'always exactly opposite the Sun'");
                double disc = 2 * Math.Atan(d.Number("sun.radius_km") / D) * 180 / Math.PI;
                Need(Math.Abs(Math.Round(disc, 3) - d.Number("sun.disc_deg_across")) < 1e-9, $"sun disc {disc:0.0000} deg vs {d.Number("sun.disc_deg_across")}");
                Need(Math.Abs(d.Number("sun.radius_km_working") - d.Number("sun.radius_km")) <= 0.001 * d.Number("sun.radius_km"), "the Sun's working radius is not its radius rounded");
                // time: the circuit is the cycle of light; the spin is one turn more than the days of a circuit; the tilt holds still
                double circuit = d.CircuitDays, day = d.DayHours, turns = circuit * 24 / day + 1;
                Need(circuit == d.Number("cycle_of_light.days"), $"the circuit {circuit} d is not the cycle of light {d.Number("cycle_of_light.days")} d");
                Need(Math.Abs(Math.Round(circuit * 24 / turns, 4) - d.SpinHoursAgainstTheStars) < 1e-9, $"spin against the stars {d.SpinHoursAgainstTheStars} h vs {circuit} x 24 / {turns} = {circuit * 24 / turns:0.00000} h");
                Need(Math.Abs(Math.Round(360 / circuit, 3) - d.Number("sun_rift_orbit.sun_moves_against_the_stars_deg_per_day")) < 1e-9, "the Sun's daily motion is not 360 degrees over the circuit");
                Need(d.IsNull("world.tilt_direction_drifts_round_in_days") && d.Text("world.tilt_drift_sense") == "none", "the tilt's direction is not held still (no drift)");
                // the Moon: a static stand-in on the card's placeholder rule
                double far = d.Number("moon.placeholder_rule.far_point_from_star_km"), near = d.Number("moon.placeholder_rule.near_point_from_star_km");
                Need(near > 0 && far > near && far < D, $"the Moon's loop: near point {near} km, far point {far} km");
                double lo = double.MaxValue, hi = 0;
                foreach (var row in d.List("moon.near_passes.rows")) { double km = (double)((List<object>)row)[2]; lo = Math.Min(lo, km); hi = Math.Max(hi, km); }
                Need(D - far >= lo && D - far <= hi, $"a near pass by the rule (the far end at the world, {D - far:#,0} km) lies outside the file's own near passes ({lo:#,0} to {hi:#,0} km)");
                Need(d.Text("moon.size_choice") == "yardstick" && d.MoonDiameter > 0, "the Moon's size is not the card's yardstick read from moon.size");
                Need(d.Text("moon.star") == "Sun" || d.Text("moon.star") == "Rift", "moon.star is neither Sun nor Rift");
                Need(d.Text("moon.loop_point") == "far point", "moon.loop_point is not 'far point'");
                // Track B's own rows
                Need(d.Number("standin.draw_beyond_scene") > 1, "standin.draw_beyond_scene must exceed 1 (stand-ins drawn beyond the scene)");
                Need(d.Number("ring.drawn") == 0 || d.Number("ring.drawn") == 1, "ring.drawn is not 0 or 1");
                Need(d.Status.Contains("PROVISIONAL") && d.Status.Contains("not canon"), "the status row must say PROVISIONAL and not canon");
                // the card's two caveat lines, as the card words them with the personal names withheld (round 33 adjudication: b3 shipped
                // paraphrases and accepted any two non-empty strings)
                Need(d.Caveat.StartsWith("AI-drafted 2026-12-13 by [the assistant] from a working session with [the owner].", StringComparison.Ordinal) && d.Caveat.EndsWith(" Not reviewed by the owner.", StringComparison.Ordinal),
                     "the caveat is not the card's first line (names withheld)");
                Need(d.CaveatUpdate == "Updated 2026-12-14 by [the assistant], at [the owner]'s direction, for a Sun\u2013Rift circuit of exactly 28 days.",
                     "the caveat's update is not the card's second line (names withheld)");
                foreach (var key in new[] { "look.sun_rgb", "look.rift_rgb", "look.moon_rgb", "look.ring_rgb" }) d.Rgb(key);
            }
            catch (Exception e) { bad.Add("unreadable: " + e.Message); }
            return bad;
        }

        /// A small reader for the constants file (JSON: objects, arrays, strings with escapes, numbers, true, false, null) - code, not
        /// a package. Objects become Dictionary<string, object> (a key twice is an error), arrays List<object>, numbers double.
        public static object ParseJson(string s)
        {
            int i = 0;
            var v = JsonValue(s, ref i);
            JsonSpace(s, ref i);
            if (i != s.Length) throw new FormatException($"constants file: text after the value at {i}");
            return v;
        }

        private static void JsonSpace(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++; }

        private static object JsonValue(string s, ref int i)
        {
            JsonSpace(s, ref i);
            if (i >= s.Length) throw new FormatException("constants file: a value is missing at the end");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var obj = new Dictionary<string, object>();
                JsonSpace(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return obj; }
                while (true)
                {
                    JsonSpace(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException($"constants file: a key expected at {i}");
                    string key = JsonString(s, ref i);
                    JsonSpace(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException($"constants file: ':' expected at {i}");
                    i++;
                    if (obj.ContainsKey(key)) throw new FormatException($"constants file: the key '{key}' twice");
                    obj[key] = JsonValue(s, ref i);
                    JsonSpace(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return obj; }
                    throw new FormatException($"constants file: ',' or '}}' expected at {i}");
                }
            }
            if (c == '[')
            {
                i++;
                var list = new List<object>();
                JsonSpace(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(JsonValue(s, ref i));
                    JsonSpace(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    throw new FormatException($"constants file: ',' or ']' expected at {i}");
                }
            }
            if (c == '"') return JsonString(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            if (s[i] == '-') i++;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || s[i] == '+' || s[i] == '-')) i++;
            if (i == start) throw new FormatException($"constants file: a value expected at {i}");
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static string JsonString(string s, ref int i)
        {
            i++; // the opening quote
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("constants file: a string runs to the end");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("constants file: an escape runs to the end");
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("constants file: a \\u escape runs to the end");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException($"constants file: the escape \\{e} at {i - 1}");
                }
            }
        }
    }

    /// Round 33: the lens's dome, from the supplied profile rows (pole to rim, uniform steps in r, metres). Heights and outward unit
    /// normals (radial, axial) are INTERPOLATED LINEARLY between rows - no curve is fitted; the southern face mirrors the northern.
    public sealed class LensProfile
    {
        public readonly double[] R, Z, NR, NZ, WeightG;
        public readonly double Step;
        public int Rows => R.Length;
        public double RimRadius => R[R.Length - 1];
        public double PoleHeight => Z[0];
        /// The radius of the smallest sphere about the centre that holds the lens (the rim, for this profile).
        public double BoundingRadius { get; }
        /// The dome's radius of curvature at the pole (metres), from the first rows' normals (r / n_r): the largest on the dome.
        public double PoleCurvatureRadius { get; }

        public LensProfile(double[] r, double[] z, double[] nr, double[] nz, double[] weightG)
        {
            if (r.Length < 3 || z.Length != r.Length || nr.Length != r.Length || nz.Length != r.Length) throw new ArgumentException("a profile needs three or more rows of five numbers");
            R = r; Z = z; NR = nr; NZ = nz; WeightG = weightG;
            Step = r[1] - r[0];
            double b = 0;
            for (int i = 0; i < r.Length; i++) b = Math.Max(b, Math.Sqrt(r[i] * r[i] + z[i] * z[i]));
            BoundingRadius = b;
            double sum = 0; int n = 0;
            for (int i = 1; i < Math.Min(11, r.Length); i++) if (nr[i] > 0) { sum += r[i] / nr[i]; n++; }
            PoleCurvatureRadius = n > 0 ? sum / n : b;
        }

        private int Segment(double r, out double t)
        {
            double f = r / Step;
            int i = (int)Math.Floor(f);
            if (i < 0) { i = 0; f = 0; }
            if (i > R.Length - 2) i = R.Length - 2;
            t = f - i;
            return i;
        }

        /// The surface's height above the equator plane at distance r from the axis; 0 at the rim; NaN beyond it.
        public double HeightAt(double r)
        {
            r = Math.Abs(r);
            if (r > RimRadius) return double.NaN;
            if (r == RimRadius) return Z[Z.Length - 1];
            int i = Segment(r, out double t);
            return Z[i] + (Z[i + 1] - Z[i]) * t;
        }

        /// The outward unit normal's (radial, axial) parts at distance r (the northern face); the rim row's beyond the rim.
        public void NormalAt(double r, out double nr, out double nz)
        {
            r = Math.Abs(r);
            if (r >= RimRadius) { nr = NR[NR.Length - 1]; nz = NZ[NZ.Length - 1]; }
            else
            {
                int i = Segment(r, out double t);
                nr = NR[i] + (NR[i + 1] - NR[i]) * t; nz = NZ[i] + (NZ[i + 1] - NZ[i]) * t;
            }
            double l = Math.Sqrt(nr * nr + nz * nz);
            nr /= l; nz /= l;
        }

        /// The profile inverted: the largest r whose height is at least h (0 at and above the pole; the rim at and below 0).
        public double RadiusAtHeight(double h)
        {
            if (h >= Z[0]) return 0;
            if (h <= 0) return RimRadius;
            int lo = 0, hi = Z.Length - 1; // Z[lo] >= h > Z[hi]
            while (hi - lo > 1) { int m = (lo + hi) / 2; if (Z[m] >= h) lo = m; else hi = m; }
            return R[lo] + (h - Z[lo]) / (Z[hi] - Z[lo]) * (R[hi] - R[lo]);
        }
    }

    /// Round 33, card section 2: the stand-ins for the Sun, the Rift and the Moon, and the equatorial torus (the card's Ring), as pure
    /// geometry in the world frame (metres): the world's centre at the origin, its spin axis +Y, its equator plane XZ. The world does
    /// not turn here and nothing moves (the card allows a Moon that stands still); the starting angles the card leaves open are the
    /// data's PROVISIONAL parameters.
    public static class LedgeSky
    {
        public readonly struct Body
        {
            public readonly string Name;
            public readonly OVec Position;
            public readonly double Radius;
            /// A flattened stand-in (the Rift's disc): its thin axis and thickness over width; 1 for a ball.
            public readonly OVec ThinAxis;
            public readonly double ThinShare;
            public readonly float R, G, B;
            public Body(string name, OVec position, double radius, OVec thinAxis, double thinShare, (float r, float g, float b) colour)
            {
                Name = name; Position = position; Radius = radius; ThinAxis = thinAxis; ThinShare = thinShare; R = colour.r; G = colour.g; B = colour.b;
            }
        }

        /// The Sun-Rift orbit's frame: the ascending node (in the equator plane, at the data's azimuth, measured counter-clockwise seen
        /// from the north: from +X toward +Z), the orbit's highest point (tilt above the equator plane, 90 degrees on from the node in
        /// the direction of motion) and the orbit plane's normal on the north side.
        public static void OrbitFrame(VoxelAstronomy.Data d, out OVec node, out OVec high, out OVec normal)
        {
            // the tilt from the constants file; its direction (the node's azimuth) Track B's parameter - fixed: no drift (revision 2)
            double phi = d.Radians("orbit.node_azimuth_deg"), tilt = d.Radians("world.tilt_deg_between_equator_and_sun_rift_orbit");
            node = new OVec(Math.Cos(phi), 0, Math.Sin(phi));
            var ahead = new OVec(-Math.Sin(phi), 0, Math.Cos(phi));
            high = ahead * Math.Cos(tilt) + new OVec(0, 1, 0) * Math.Sin(tilt);
            normal = high.Cross(node).Normalized();
        }

        public static OVec SunDirection(VoxelAstronomy.Data d)
        {
            OrbitFrame(d, out var node, out var high, out var _);
            double psi = d.Radians("orbit.sun_phase_deg");
            return (node * Math.Cos(psi) + high * Math.Sin(psi)).Normalized();
        }

        /// The Sun, the Rift and the Moon at their TRUE places (metres) and sizes; nothing here depends on time - the stand-ins stand
        /// still. The Rift is the Sun's position negated: exactly opposite. The Moon stands at its loop's far point from its star (the
        /// card's placeholder rule: far_point_from_star_km), the loop's long axis turned CLOCKWISE (the way the rule turns it) from
        /// pointing at the world by Track B's PROVISIONAL angle - at no turn it would stand on the line from the world to its star.
        /// In the turning view: the Sun at -x, the Rift at +x, y 90 degrees counter-clockwise (seen from the north) from x; the Rift's
        /// year mirrors the Sun's in the line x = 0 (the rule).
        public static List<Body> Bodies(VoxelAstronomy.Data d)
        {
            OrbitFrame(d, out var node, out var high, out var normal);
            double D = d.OrbitDistance, psi = d.Radians("orbit.sun_phase_deg");
            var sunDir = SunDirection(d);
            var sun = sunDir * D;
            var rift = -sun;
            var xTv = -sunDir;                                                         // the turning view's x: towards the Rift
            var yTv = (node * Math.Sin(psi) - high * Math.Cos(psi)).Normalized();      // its y: 90 degrees counter-clockwise from x
            double far = d.MoonFarPoint, turn = d.Radians("moon.axis_turn_deg");
            bool bySun = d.Text("moon.star") == "Sun";
            double mx = bySun ? -D + far * Math.Cos(turn) : D - far * Math.Cos(turn), my = -far * Math.Sin(turn);
            var moon = xTv * mx + yTv * my;
            double sunR = d.SunRadius;
            var none = new OVec(0, 1, 0);
            return new List<Body>
            {
                new Body("Sun", sun, sunR, none, 1.0, d.Rgb("look.sun_rgb")),
                new Body("Rift", rift, sunR * d.Number("rift.standin_width_as_sun"), normal, d.Number("rift.standin_thickness_share"), d.Rgb("look.rift_rgb")),
                new Body("Moon", moon, 0.5 * d.MoonDiameter, none, 1.0, d.Rgb("look.moon_rgb")),
            };
        }

        /// The card's licence: "a stand-in may be drawn nearer than its true distance, with its size scaled to keep the right width
        /// in the sky, so long as its direction is right". From the camera, along the TRUE direction, scaled about the camera so that its
        /// NEAR SIDE stands maxDraw metres away (round 33 r2: b1 put its centre there, and far out - k = 30 - a scaled Sun's near side
        /// came inside the scene's far bound); its radius scaled by the same factor - so from the camera its direction and its angular
        /// width are exactly the true ones. Where its true near side is no farther than that, it is drawn at its true place and size.
        public static void DrawPlacement(OVec trueCentre, double radius, OVec camera, double maxDraw, out OVec drawCentre, out double drawRadius)
        {
            var dv = trueCentre - camera;
            double dist = dv.Length;
            if (dist <= 0 || dist <= radius || dist - radius <= maxDraw) { drawCentre = trueCentre; drawRadius = radius; return; }
            double f = maxDraw / (dist - radius);
            drawCentre = camera + dv * f;
            drawRadius = radius * f;
        }

        /// How far from the camera the stand-ins are drawn: beyond everything else in the scene - the camera's distance from the world's
        /// centre plus the data's multiple of the scene's radius (the torus's outer edge or the body's bounding radius, the larger).
        public static double DrawDistance(VoxelAstronomy.Data d, double bodyBoundingRadius, double cameraFromCentre)
        {
            double scene = Math.Max(bodyBoundingRadius, d.TorusOuterRadius);
            return cameraFromCentre + d.Number("standin.draw_beyond_scene") * scene;
        }

        /// Round 33 adjudication: where a ray (world metres; unit direction) first enters the equatorial torus about the world's centre,
        /// within maxT - the Ring drawn in front of the ground, for the pick. Sampled at 4,096 steps across the torus's bounding sphere
        /// and bisected: a graze shallower than a few metres of the tube can be missed (below a pixel wherever the whole Ring shows).
        public static bool RayHitsTorus(double centreRadius, double tubeRadius, OVec o, OVec d, double maxT, out double t)
        {
            t = 0;
            double R = centreRadius + tubeRadius, b = o.Dot(d), c = o.Dot(o) - R * R, disc = b * b - c;
            if (disc < 0) return false;
            double sq = Math.Sqrt(disc), t0 = Math.Max(0, -b - sq), t1 = Math.Min(maxT, -b + sq);
            if (!(t1 > t0)) return false;
            double F(double tt) { var p = o + d * tt; double q = Math.Sqrt(p.X * p.X + p.Z * p.Z) - centreRadius; return q * q + p.Y * p.Y - tubeRadius * tubeRadius; }
            if (F(t0) <= 0) { t = t0; return true; }
            const int steps = 4096;
            double h = (t1 - t0) / steps, prev = t0;
            for (int i = 1; i <= steps; i++)
            {
                double tt = t0 + i * h;
                if (F(tt) <= 0)
                {
                    double lo = prev, hi = tt;
                    for (int j = 0; j < 64; j++) { double m = 0.5 * (lo + hi); if (F(m) <= 0) hi = m; else lo = m; }
                    t = hi;
                    return true;
                }
                prev = tt;
            }
            return false;
        }

        /// The equatorial torus as a mesh about the world's centre: its centre line a circle of centreRadius in the equator plane (XZ),
        /// its tube of tubeRadius; `around` x `tube` quads, two triangles each, wound so that cross(b - a, c - a) points outward (as
        /// VoxelMesh's faces: Unity sees them from outside).
        public static void TorusMesh(double centreRadius, double tubeRadius, int around, int tube, List<OVec> positions, List<OVec> normals, List<int> triangles)
        {
            for (int i = 0; i < around; i++)
            {
                double th = 2 * Math.PI * i / around;
                var u = new OVec(Math.Cos(th), 0, Math.Sin(th));
                for (int j = 0; j < tube; j++)
                {
                    double ps = 2 * Math.PI * j / tube;
                    var n = u * Math.Cos(ps) + new OVec(0, 1, 0) * Math.Sin(ps);
                    positions.Add(u * centreRadius + n * tubeRadius);
                    normals.Add(n);
                }
            }
            for (int i = 0; i < around; i++)
                for (int j = 0; j < tube; j++)
                {
                    int a = i * tube + j, b = ((i + 1) % around) * tube + j, c = ((i + 1) % around) * tube + (j + 1) % tube, e = i * tube + (j + 1) % tube;
                    triangles.Add(a); triangles.Add(e); triangles.Add(c);
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                }
        }
    }

    /// The drawn box of each face (pure C#, so .NET checks the very geometry Unity draws): four corners on the cube's face plane,
    /// a square of the level's edge, the face's own axis normal at every corner (flat: no interpolated normals), and two triangles
    /// wound so that Unity sees them from outside (cross(b - a, c - a) along the normal).
    public static class VoxelMesh
    {
        // Per direction (0 +x, 1 -x, 2 +y, 3 -y, 4 +z, 5 -z): the normal and two in-plane unit edges with cross(e1, e2) = normal.
        private static readonly int[,] N = { { 1, 0, 0 }, { -1, 0, 0 }, { 0, 1, 0 }, { 0, -1, 0 }, { 0, 0, 1 }, { 0, 0, -1 } };
        private static readonly int[,] E1 = { { 0, 1, 0 }, { 0, 0, 1 }, { 0, 0, 1 }, { 1, 0, 0 }, { 1, 0, 0 }, { 0, 1, 0 } };
        private static readonly int[,] E2 = { { 0, 0, 1 }, { 0, 1, 0 }, { 1, 0, 0 }, { 0, 0, 1 }, { 0, 1, 0 }, { 1, 0, 0 } };

        public static void Normal(int dir, out int x, out int y, out int z) { x = N[dir, 0]; y = N[dir, 1]; z = N[dir, 2]; }

        /// Appends one face: 4 positions (x, y, z floats), 4 normals, 6 indices.
        public static void AppendFace(VoxelFace f, List<float> pos, List<float> nrm, List<int> tri) => AppendFace(f, 0, 0, 0, pos, nrm, tri);

        /// Round 30: the same face, its positions relative to an origin (world metres, subtracted in double before the floats).
        public static void AppendFace(VoxelFace f, double ox, double oy, double oz, List<float> pos, List<float> nrm, List<int> tri)
        {
            double s = VoxelPlanet.CubeEdge(f.Level);
            double x0 = f.X * s - ox, y0 = f.Y * s - oy, z0 = f.Z * s - oz;
            int d = f.Dir;
            // The base corner: on the face plane (the far side for + directions), the other two axes at the cube's low corner.
            double bx = x0 + (N[d, 0] > 0 ? s : 0), by = y0 + (N[d, 1] > 0 ? s : 0), bz = z0 + (N[d, 2] > 0 ? s : 0);
            int i0 = pos.Count / 3;
            for (int c = 0; c < 4; c++)
            {
                int a1 = c == 1 || c == 2 ? 1 : 0, a2 = c >= 2 ? 1 : 0;
                pos.Add((float)(bx + (E1[d, 0] * a1 + E2[d, 0] * a2) * s));
                pos.Add((float)(by + (E1[d, 1] * a1 + E2[d, 1] * a2) * s));
                pos.Add((float)(bz + (E1[d, 2] * a1 + E2[d, 2] * a2) * s));
                nrm.Add(N[d, 0]); nrm.Add(N[d, 1]); nrm.Add(N[d, 2]);
            }
            tri.Add(i0); tri.Add(i0 + 1); tri.Add(i0 + 2);
            tri.Add(i0); tri.Add(i0 + 2); tri.Add(i0 + 3);
        }

        /// Round 32: the lattice corners (cube units of the face's level) of a face, in AppendFace's order.
        public static void FaceCorner(VoxelFace f, int c, out int X, out int Y, out int Z)
        {
            int d = f.Dir, a1 = c == 1 || c == 2 ? 1 : 0, a2 = c >= 2 ? 1 : 0;
            X = f.X + (N[d, 0] > 0 ? 1 : 0) + E1[d, 0] * a1 + E2[d, 0] * a2;
            Y = f.Y + (N[d, 1] > 0 ? 1 : 0) + E1[d, 1] * a1 + E2[d, 1] * a2;
            Z = f.Z + (N[d, 2] > 0 ? 1 : 0) + E1[d, 2] * a1 + E2[d, 2] * a2;
        }

        /// Round 32: one face of a cube-local mesh (CubeLocal): its four lattice corners each moved by the corner's shared shift,
        /// with the corner's shared normal; two triangles in AppendFace's order, a degenerate one left out. `cache` holds each
        /// corner's (shift, normal) for the rebuild, keyed by (level, X, Y, Z).
        public static void AppendDeformedFace(VoxelFace f, double ox, double oy, double oz, Func<int, int, int, bool> solid, Func<int, int, int, bool> pinned,
                                              Dictionary<(int, int, int, int), CubeLocal.Corner> cache, List<float> pos, List<float> nrm, List<int> tri)
        {
            double s = VoxelPlanet.CubeEdge(f.Level);
            int i0 = pos.Count / 3;
            var px = new double[4]; var py = new double[4]; var pz = new double[4];
            for (int c = 0; c < 4; c++)
            {
                FaceCorner(f, c, out int X, out int Y, out int Z);
                var cr = CubeLocal.Get(cache, f.Level, solid, pinned, X, Y, Z);
                px[c] = (X + cr.SX) * s - ox; py[c] = (Y + cr.SY) * s - oy; pz[c] = (Z + cr.SZ) * s - oz;
                pos.Add((float)px[c]); pos.Add((float)py[c]); pos.Add((float)pz[c]);
                // the shading normal: the face's own axis plus the corner's shared gradient (unit), so faces of one orientation shade
                // continuously across a shared corner and no normal can turn against its face (b1: 344 triangles did, gradient alone)
                double gx = cr.NX, gy = cr.NY, gz = cr.NZ, gl = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                double nx = N[f.Dir, 0] + (gl > 1e-9 ? gx / gl : 0), ny = N[f.Dir, 1] + (gl > 1e-9 ? gy / gl : 0), nz = N[f.Dir, 2] + (gl > 1e-9 ? gz / gl : 0);
                double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-9) { nx = N[f.Dir, 0]; ny = N[f.Dir, 1]; nz = N[f.Dir, 2]; len = 1; }
                nrm.Add((float)(nx / len)); nrm.Add((float)(ny / len)); nrm.Add((float)(nz / len));
            }
            double min2 = 1e-12 * s * s * s * s;
            foreach (var (p, q, r) in new[] { (0, 1, 2), (0, 2, 3) })
            {
                double ax = px[q] - px[p], ay = py[q] - py[p], az = pz[q] - pz[p], bx = px[r] - px[p], by = py[r] - py[p], bz = pz[r] - pz[p];
                double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
                if (cx * cx + cy * cy + cz * cz <= min2) continue;
                tri.Add(i0 + p); tri.Add(i0 + q); tri.Add(i0 + r);
            }
        }
    }

    /// Round 32 (the owner: "each cube defines like a local mesh for that cube but they all match up ... we want the cubes to be
    /// the unit of tessellation"): the cube-local mesh rule. A cube's mesh is its exposed faces with each lattice corner moved by a
    /// shift that depends ONLY on the 8 cubes round that corner, so every face that shares a corner moves it the same way (neighbours
    /// agree by construction - no stitching pass). The shift is clamped to the boxes of the solid cubes at the corner: material is
    /// only ever taken away, never added, and every vertex stays inside (or on) its own cube's box. Flat ground (4 of 8 solid) and
    /// concave corners (5 or more) do not move; a convex edge is bevelled by up to half a cube, a convex corner by a quarter; nothing
    /// moves more than MaxShift per axis and nothing is smoothed transitively, so a cliff keeps its wall (only its top edge bevels).
    public static class CubeLocal
    {
        public const double MaxShift = 0.5;
        // the gain on the sum of the solid cubes' centre offsets, by how many of the 8 are solid
        private static readonly double[] Gain = { 0, 0.5, 0.5, 0.2, 0, 0, 0, 0, 0 };

        public readonly struct Corner
        {
            public readonly double SX, SY, SZ, NX, NY, NZ; public readonly int Solid;
            public Corner(double sx, double sy, double sz, double nx, double ny, double nz, int n) { SX = sx; SY = sy; SZ = sz; NX = nx; NY = ny; NZ = nz; Solid = n; }
        }

        /// Round 37 (the owner: "can we give the planet an overall smoother surface even at the higher scales so that it still looks
        /// identifiably like a planet and not like a collection of jagged cubes?"): where set, the TRUE surface's signed depth (metres,
        /// positive inside) at a level-k world point - the scaled body's lens plus its geography. A corner ABOVE that surface then moves
        /// toward the solid cubes by its height above it (at most MaxShift, still only toward the side where all its solid cubes lie, so
        /// every shaped cube stays inside its own box and a pick's broad phase still finds it); a corner at or below the surface stays.
        /// Flat terrace tops tilt to follow the surface instead of taking a fixed bevel. Null (or LegacyGains): round 32's fixed gains.
        /// Per thread (the player draws and picks on its main thread; the .NET tests run classes in parallel).
        [ThreadStatic] public static Func<int, double, double, double, double> TrueDepth;
        /// The A/B switch: true restores round 32's fixed gains even where TrueDepth is set.
        [ThreadStatic] public static bool LegacyGains;
        /// Round 37: where set and true at a corner (level k, world metres), the corner takes round 32's fixed gains (its bevels) instead of
        /// the surface-guided rule: the player keeps the rim's crease (within a cube of the rim's radius) as round 36 drew it.
        [ThreadStatic] public static Func<int, double, double, double, bool> LegacyBand;

        /// Lattice corner (X, Y, Z) (shared by cubes X-1..X, Y-1..Y, Z-1..Z): its shift (cubes) and its normal (unnormalised: from the
        /// solid side toward the air, the occupancy's gradient).
        public static Corner At(Func<int, int, int, bool> solid, int X, int Y, int Z, bool pinned) => At(solid, X, Y, Z, pinned, -1);

        /// The same at level k (needed by the surface-guided rule, TrueDepth; k < 0: the fixed gains).
        public static Corner At(Func<int, int, int, bool> solid, int X, int Y, int Z, bool pinned, int k)
        {
            int n = 0, loX = 0, hiX = 0, loY = 0, hiY = 0, loZ = 0, hiZ = 0;
            double ex = 0, ey = 0, ez = 0;
            for (int i = 0; i < 8; i++)
            {
                int ox = i & 1, oy = (i >> 1) & 1, oz = (i >> 2) & 1;
                if (!solid(X - 1 + ox, Y - 1 + oy, Z - 1 + oz)) continue;
                n++;
                ex += ox - 0.5; ey += oy - 0.5; ez += oz - 0.5;
                if (ox == 0) loX++; else hiX++;
                if (oy == 0) loY++; else hiY++;
                if (oz == 0) loZ++; else hiZ++;
            }
            if (pinned || n == 0 || n == 8) return new Corner(0, 0, 0, -ex, -ey, -ez, n);
            var depth = TrueDepth;
            var keep = LegacyBand;
            if (depth != null && !LegacyGains && k >= 0 && !(keep != null && keep(k, X * (double)(1L << k), Y * (double)(1L << k), Z * (double)(1L << k))))
            {
                double s = (double)(1L << k), px = X * s, py = Y * s, pz = Z * s;
                double d0 = depth(k, px, py, pz), above = -d0 / s;                     // cubes above the true surface (> 0: outside it)
                // the true surface's inward direction here: the depth's gradient over half a cube (the lens's and the geography's slopes)
                double h = 0.5 * s;
                double gx = 0.5 * (depth(k, px + h, py, pz) - depth(k, px - h, py, pz)), gy = 0.5 * (depth(k, px, py + h, pz) - depth(k, px, py - h, pz)),
                       gz = 0.5 * (depth(k, px, py, pz + h) - depth(k, px, py, pz - h));                // central differences (round 37 review)
                double gl = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                if (gl < 1e-9 * s) { gx = ex; gy = ey; gz = ez; gl = Math.Sqrt(ex * ex + ey * ey + ez * ez); }
                if (gl < 1e-12) return new Corner(0, 0, 0, -ex, -ey, -ez, n);
                // the shading normal is the true surface's outward one (the geometry stays the cubes', shifted only inward)
                if (above <= 0) return new Corner(0, 0, 0, -gx, -gy, -gz, n);
                double t = Math.Min(above, GuidedMaxShift) / gl;
                return new Corner(ClampTo(t * gx, loX, hiX, GuidedMaxShift), ClampTo(t * gy, loY, hiY, GuidedMaxShift), ClampTo(t * gz, loZ, hiZ, GuidedMaxShift), -gx, -gy, -gz, n);
            }
            double g = Gain[n];
            return new Corner(Clamp(g * ex, loX, hiX), Clamp(g * ey, loY, hiY), Clamp(g * ez, loZ, hiZ), -ex, -ey, -ez, n);
        }

        /// Round 37: the surface-guided rule's limit (cubes): a corner may move at most this far toward its solid cubes.
        [ThreadStatic] private static double _guided;
        public static double GuidedMaxShift { get => _guided > 0 ? _guided : DefaultGuidedMaxShift; set => _guided = value; }
        public const double DefaultGuidedMaxShift = 0.75;

        private static double ClampTo(double d, int lo, int hi, double max)
        {
            if (lo > 0 && hi > 0) return 0;
            if (lo > 0) return Math.Max(-max, Math.Min(0, d));
            if (hi > 0) return Math.Min(max, Math.Max(0, d));
            return 0;
        }

        // keep a shift only toward the side where ALL the solid cubes lie (the intersection of their boxes), and at most MaxShift
        private static double Clamp(double d, int lo, int hi)
        {
            if (lo > 0 && hi > 0) return 0;
            if (lo > 0) return Math.Max(-MaxShift, Math.Min(0, d));
            if (hi > 0) return Math.Min(MaxShift, Math.Max(0, d));
            return 0;
        }

        /// The nearest hit of a ray (origin and unit direction in world metres) on cube (x, y, z)'s cube-local mesh: its exposed faces
        /// (a neighbour not solid) with their corners shifted. t is in metres along the ray (>= 0); dir is the face's direction.
        public static bool RayHitsCube(int k, int x, int y, int z, double ox, double oy, double oz, double dx, double dy, double dz,
                                       Func<int, int, int, bool> solid, Func<int, int, int, bool> pinned, out double t, out byte dir,
                                       Dictionary<(int, int, int, int), Corner> cache = null)
        {
            t = double.MaxValue; dir = 255;
            if (!solid(x, y, z)) return false;
            double s = VoxelPlanet.CubeEdge(k);
            double qx = ox / s - x, qy = oy / s - y, qz = oz / s - z; // the ray in this cube's own units, from its low corner
            var cx = new double[4]; var cy = new double[4]; var cz = new double[4];
            for (byte fd = 0; fd < 6; fd++)
            {
                VoxelMesh.Normal(fd, out int nx, out int ny, out int nz);
                if (solid(x + nx, y + ny, z + nz)) continue;
                var f = new VoxelFace(k, x, y, z, fd, 0);
                for (int c = 0; c < 4; c++)
                {
                    VoxelMesh.FaceCorner(f, c, out int X, out int Y, out int Z);
                    var cr = Get(cache, k, solid, pinned, X, Y, Z);
                    cx[c] = X - x + cr.SX; cy[c] = Y - y + cr.SY; cz[c] = Z - z + cr.SZ;
                }
                foreach (var (p, q, r) in new[] { (0, 1, 2), (0, 2, 3) })
                    if (Tri(qx, qy, qz, dx, dy, dz, cx[p], cy[p], cz[p], cx[q], cy[q], cz[q], cx[r], cy[r], cz[r], out double tt) && tt * s < t) { t = tt * s; dir = fd; }
            }
            return dir != 255;
        }

        /// A corner through the rebuild's cache (the same values the drawn mesh used), or computed when there is no cache.
        public static Corner Get(Dictionary<(int, int, int, int), Corner> cache, int k, Func<int, int, int, bool> solid, Func<int, int, int, bool> pinned, int X, int Y, int Z)
        {
            if (cache == null) return At(solid, X, Y, Z, pinned != null && pinned(X, Y, Z), k);
            var key = (k, X, Y, Z);
            if (!cache.TryGetValue(key, out var cr)) { cr = At(solid, X, Y, Z, pinned != null && pinned(X, Y, Z), k); cache[key] = cr; }
            return cr;
        }

        // Moeller-Trumbore, two-sided, t >= 0 (cube units)
        private static bool Tri(double ox, double oy, double oz, double dx, double dy, double dz, double ax, double ay, double az,
                                double bx, double by, double bz, double cx, double cy, double cz, out double t)
        {
            t = 0;
            double e1x = bx - ax, e1y = by - ay, e1z = bz - az, e2x = cx - ax, e2y = cy - ay, e2z = cz - az;
            double px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
            double det = e1x * px + e1y * py + e1z * pz;
            if (Math.Abs(det) < 1e-12) return false;
            double inv = 1.0 / det, tx = ox - ax, ty = oy - ay, tz = oz - az;
            double u = (tx * px + ty * py + tz * pz) * inv;
            if (u < -1e-9 || u > 1 + 1e-9) return false;
            double qx = ty * e1z - tz * e1y, qy = tz * e1x - tx * e1z, qz = tx * e1y - ty * e1x;
            double w = (dx * qx + dy * qy + dz * qz) * inv;
            if (w < -1e-9 || u + w > 1 + 1e-9) return false;
            t = (e2x * qx + e2y * qy + e2z * qz) * inv;
            return t >= 0;
        }

        /// The cube-local surface over view point (A, B) (metres): a ray straight down view v's column from a little above cube uTop
        /// (level-k cubes along the view's up), against that column's cubes only - a vertex never leaves its cube, so nothing else can
        /// be over the point. U is the surface's height along the view's up, in metres.
        public static bool ColumnSurface(int k, VoxelView v, double A, double B, int uTop, Func<int, int, int, bool> solid, Func<int, int, int, bool> pinned, out double U,
                                         Dictionary<(int, int, int, int), Corner> cache = null)
        {
            double s = VoxelPlanet.CubeEdge(k);
            int a = (int)Math.Floor(A / s), b = (int)Math.Floor(B / s);
            VoxelViews.Up(v, out int ux, out int uy, out int uz);
            double start = (uTop + 3) * s;
            VoxelViews.PointFromView(v, A, B, start, out double ox, out double oy, out double oz);
            for (int u = uTop + 2; u >= uTop - 6; u--)
            {
                VoxelViews.FromView(v, a, b, u, out int x, out int y, out int z);
                if (RayHitsCube(k, x, y, z, ox, oy, oz, -ux, -uy, -uz, solid, pinned, out double t, out _, cache)) { U = start - t; return true; }
            }
            U = 0;
            return false;
        }
    }
}
