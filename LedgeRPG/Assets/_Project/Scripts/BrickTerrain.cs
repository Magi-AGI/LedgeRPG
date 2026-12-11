using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// What a cube is made of (round 8). A walkable cell reads its terrain from the cubes it stands on; what it
    /// costs to walk onto each kind lives in one table, BrickTerrainCosts (BrickWalk.cs), as data.
    public enum BrickTerrainKind
    {
        Ground, // open ground
        Rock,   // rock: walls and fill; as a floor it walks like open ground
        Timber, // the bridge deck
        Tunnel, // the floor of the sunken road and of the tunnel under the bridge
        Rubble, // loose scree
    }

    /// TERRAIN, round 8: the cube substrate, which is the truth everything else is derived from. Round 6-7 had
    /// one tier of 2 x 2 x 2 chunks (layers 0 and 1, BrickChunkLayout). The owner's round-8 direction needs height,
    /// so chunks now stack: chunk tier t holds layers 2t and 2t + 1, and a chunk may be partly empty (a tunnel
    /// is carved through it). Horizontally nothing changes: a cube's chunk column is
    /// BrickChunkLayout.ChunkOf(cube.Cell), with the same bricklayer offset and the same six neighbours.
    /// BrickChunkLayout itself is untouched; its one-tier helpers (CubesOf, ChunkOf(BrickCube)) still describe
    /// tier 0 only, so this class never calls them for higher layers.
    ///
    /// Pure C#, no UnityEngine: BrickChunkBootstrap draws it and LedgeRPG.BrickChunks.Tests checks it with the
    /// Editor closed.
    public sealed class BrickTerrain
    {
        private readonly Dictionary<BrickCube, BrickTerrainKind> _solid = new Dictionary<BrickCube, BrickTerrainKind>();

        public int Count => _solid.Count;
        public int MinX { get; private set; } = int.MaxValue;
        public int MaxX { get; private set; } = int.MinValue;
        public int MinY { get; private set; } = int.MaxValue;
        public int MaxY { get; private set; } = int.MinValue;
        public int MinZ { get; private set; } = int.MaxValue;
        public int MaxZ { get; private set; } = int.MinValue;

        /// Chunk tier of a layer: chunks are 2 x 2 x 2, so tier t holds layers 2t and 2t + 1.
        public static int TierOf(int layer) => BrickChunkLayout.FloorDiv(layer, BrickChunkLayout.LayersPerChunk);

        /// Makes a cube solid, of the given kind. Layers start at 0 (BrickChunkLayout.BaseLayer).
        public void Set(BrickCube cube, BrickTerrainKind kind)
        {
            if (cube.Y < BrickChunkLayout.BaseLayer)
                throw new ArgumentOutOfRangeException(nameof(cube), cube, "terrain layers start at " + BrickChunkLayout.BaseLayer);
            _solid[cube] = kind;
            MinX = Math.Min(MinX, cube.X); MaxX = Math.Max(MaxX, cube.X);
            MinY = Math.Min(MinY, cube.Y); MaxY = Math.Max(MaxY, cube.Y);
            MinZ = Math.Min(MinZ, cube.Z); MaxZ = Math.Max(MaxZ, cube.Z);
        }

        public bool IsSolid(BrickCube cube) => _solid.ContainsKey(cube);
        public bool IsSolid(int x, int y, int z) => _solid.ContainsKey(new BrickCube(x, y, z));
        public bool TryGetKind(BrickCube cube, out BrickTerrainKind kind) => _solid.TryGetValue(cube, out kind);

        /// Every solid cube, in a fixed order (layer, then z, then x).
        public List<BrickCube> SortedCubes()
        {
            var cubes = new List<BrickCube>(_solid.Keys);
            cubes.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
            return cubes;
        }

        /// The round-8 test scene on round 7's 3 x 4 board of chunk columns: a sunken road with a bridge over
        /// it, and under the bridge a tunnel. Every column is given as its solid layers from layer 0 up (null =
        /// air), the same for all four cube columns of its 2 x 2 footprint.
        ///
        ///   row 3:  [0,3] ground f3   [1,3] road f1        [2,3] ground f3
        ///   row 2:  [0,2] rock f4     [1,2] TUNNEL f1      [2,2] rock f4
        ///                             +     BRIDGE f5 (rock slab, timber deck)
        ///   row 1:  [0,1] ground f3   [1,1] road f1        [2,1] rubble f3
        ///   row 0:  [0,0] ground f3   [1,0] ground f2      [2,0] ground f3
        ///
        /// (f = floor: the height a unit stands at, the top of its floor cube.) The sunken road runs north
        /// through the middle column, two cubes below the ground, and passes under the bridge; the bridge runs
        /// east-west on rock ramps. Column [1,2] carries two walkable surfaces with solid rock between them.
        public static BrickTerrain Round8Demo()
        {
            const BrickTerrainKind G = BrickTerrainKind.Ground, R = BrickTerrainKind.Rock,
                T = BrickTerrainKind.Timber, U = BrickTerrainKind.Tunnel, S = BrickTerrainKind.Rubble;
            var terrain = new BrickTerrain();
            terrain.Fill(0, 0, R, R, G);             // open ground, floor 3
            terrain.Fill(1, 0, R, G);                // one cube lower: the way down into the road, floor 2
            terrain.Fill(2, 0, R, R, G);
            terrain.Fill(0, 1, R, R, G);
            terrain.Fill(1, 1, U);                   // the sunken road, open to the sky, floor 1
            terrain.Fill(2, 1, R, R, S);             // a rubble patch on the ground, floor 3
            terrain.Fill(0, 2, R, R, R, R);          // rock ramp up to the bridge, floor 4
            terrain.Fill(1, 2, U, null, null, R, T); // tunnel floor (1) under a rock slab and the timber deck (5)
            terrain.Fill(2, 2, R, R, R, R);          // rock ramp, floor 4
            terrain.Fill(0, 3, R, R, G);
            terrain.Fill(1, 3, U);                   // the road continues north, floor 1
            terrain.Fill(2, 3, R, R, G);
            return terrain;
        }

        /// Board of the round-8 scene: round 7's 3 columns x 4 rows of chunk columns.
        public const int DemoColumns = 3;
        public const int DemoRows = 4;

        public static List<BrickChunk> DemoColumnsList()
        {
            var columns = new List<BrickChunk>();
            for (int r = 0; r < DemoRows; r++)
                for (int c = 0; c < DemoColumns; c++)
                    columns.Add(new BrickChunk(c, r));
            return columns;
        }

        /// Round 10, owner: "we should probably draw more blocks in general so that we can go a few scales and show how it
        /// looks when we jump between multiple scales". A bounded, hand-authored board of 15 x 12 chunk columns
        /// (columns -4..10, rows -4..7). Under amendment 1's 2 x 2 x 2 rule (BrickScales) it holds 48 parents (42 whole,
        /// 4 chunk columns each) and 15 grandparents (9 whole, 16 chunk columns each); the size was first picked for the
        /// superseded seven-hex grouping and kept. The round-8 scene sits unchanged at its
        /// own coordinates (columns 0..2, rows 0..3): the bridge over the tunnel at [1,2] stays the landmark, and the
        /// sunken road now runs on north off the board. Around it, terrain that makes height vary inside coarse cells:
        ///   - west hillside: floors 3, 4, 5, 6 going west (a walkable slope across whole parents);
        ///   - north-west mesa: floor 7, with a cliff of 4 cubes down to the ground at floor 3;
        ///   - east mound around [7,0]: rock peak at floor 6, ground ring at 5, rubble foot at 4;
        ///   - north-east mesa: floor 6, cliffs of 3 cubes all round;
        ///   - a rubble field in the north-east corner, and a dry creek bed (rubble, floor 2) south of the landmark.
        /// Every column is uniform across its 2 x 2 footprint, as in round 8. My choice of layout, not inherited.
        public static BrickTerrain Round10Board()
        {
            var terrain = new BrickTerrain();
            foreach (var column in Round10ColumnsList())
                terrain.Fill(column.Column, column.Row, Round10Layers(column.Column, column.Row));
            return terrain;
        }

        public const int Round10MinColumn = -4;
        public const int Round10MaxColumn = 10;
        public const int Round10MinRow = -4;
        public const int Round10MaxRow = 7;
        public const int Round10Columns = Round10MaxColumn - Round10MinColumn + 1; // 15
        public const int Round10Rows = Round10MaxRow - Round10MinRow + 1;          // 12

        public static List<BrickChunk> Round10ColumnsList()
        {
            var columns = new List<BrickChunk>();
            for (int r = Round10MinRow; r <= Round10MaxRow; r++)
                for (int c = Round10MinColumn; c <= Round10MaxColumn; c++)
                    columns.Add(new BrickChunk(c, r));
            return columns;
        }

        /// One column of the round-10 board: its solid layers from layer 0 up (null = air).
        public static BrickTerrainKind?[] Round10Layers(int column, int row)
        {
            const BrickTerrainKind G = BrickTerrainKind.Ground, R = BrickTerrainKind.Rock,
                T = BrickTerrainKind.Timber, U = BrickTerrainKind.Tunnel, S = BrickTerrainKind.Rubble;
            if (column >= 0 && column < DemoColumns && row >= 0 && row < DemoRows)
            {
                // The round-8 scene, exactly as Round8Demo fills it.
                switch (column * 10 + row)
                {
                    case 00: return Layers(R, R, G);
                    case 10: return Layers(R, G);
                    case 20: return Layers(R, R, G);
                    case 01: return Layers(R, R, G);
                    case 11: return Layers(U);
                    case 21: return Layers(R, R, S);
                    case 02: return Layers(R, R, R, R);
                    case 12: return new BrickTerrainKind?[] { U, null, null, R, T };
                    case 22: return Layers(R, R, R, R);
                    case 03: return Layers(R, R, G);
                    case 13: return Layers(U);
                    default: return Layers(R, R, G); // [2,3]
                }
            }
            if (column == 1 && row >= DemoRows) return Layers(U);                       // the sunken road, on north
            if (column <= -3 && row >= 4) return Stack(R, 6, G);                         // north-west mesa, floor 7
            if (column <= -1 && row <= 3) return Stack(R, 2 + (-1 - column), G);         // west hillside, floors 3..6
            int d = HexDistance(new BrickChunk(column, row), new BrickChunk(7, 0));      // east mound
            if (d == 0) return Stack(R, 5, R);
            if (d == 1) return Stack(R, 4, G);
            if (d == 2) return Stack(R, 3, S);
            if ((column == 5 || column == 6) && (row == 6 || row == 7) || (column == 6 && row == 5))
                return Stack(R, 5, G);                                                   // north-east mesa, floor 6
            if (column >= 8 && row >= 3) return Layers(R, R, S);                         // rubble field
            if (row == -2 && column >= 0 && column <= 4) return Layers(R, S);             // dry creek bed, floor 2
            return Layers(R, R, G);                                                      // open ground, floor 3
        }

        private static BrickTerrainKind?[] Layers(params BrickTerrainKind[] kinds)
        {
            var layers = new BrickTerrainKind?[kinds.Length];
            for (int i = 0; i < kinds.Length; i++) layers[i] = kinds[i];
            return layers;
        }

        /// `count` layers of `body` with one layer of `top` above: a floor at count + 1.
        private static BrickTerrainKind?[] Stack(BrickTerrainKind body, int count, BrickTerrainKind top)
        {
            var layers = new BrickTerrainKind?[count + 1];
            for (int i = 0; i < count; i++) layers[i] = body;
            layers[count] = top;
            return layers;
        }

        /// Hex steps between two chunk columns (odd-r axial distance).
        public static int HexDistance(BrickChunk a, BrickChunk b)
        {
            BrickChunkLayout.ToAxial(a, out int qa, out int ra);
            BrickChunkLayout.ToAxial(b, out int qb, out int rb);
            int dq = qa - qb, dr = ra - rb;
            return Math.Max(Math.Abs(dq), Math.Max(Math.Abs(dr), Math.Abs(dq + dr)));
        }

        /// Fills a chunk column's 2 x 2 footprint with the given layers, from layer 0 up; null leaves air.
        public void Fill(int column, int row, params BrickTerrainKind?[] layers)
        {
            foreach (var cell in BrickChunkLayout.CellsOf(new BrickChunk(column, row)))
                for (int y = 0; y < layers.Length; y++)
                    if (layers[y].HasValue)
                        Set(new BrickCube(cell.X, BrickChunkLayout.BaseLayer + y, cell.Z), layers[y].Value);
        }

        /// Casts a ray against the solid cubes (Amanatides-Woo grid traversal), skipping cubes at layer
        /// hideFromLayer and above (the cutaway; int.MaxValue hides nothing). Returns the first solid cube the
        /// ray enters, the face it enters through (outward normal) and where. World units are cube units
        /// (BrickCubeDrawing.Pitch is 1).
        public bool Raycast(double ox, double oy, double oz, double dx, double dy, double dz, int hideFromLayer, out BrickRayHit hit)
        {
            hit = default;
            if (_solid.Count == 0) return false;
            return RaycastGrid(ox, oy, oz, dx, dy, dz, new[] { MinX, MinY, MinZ }, new[] { MaxX + 1, MaxY + 1, MaxZ + 1 },
                               (x, y, z) => y < hideFromLayer && _solid.ContainsKey(new BrickCube(x, y, z)), out hit);
        }

        /// The same traversal over any grid of unit cells inside the box [lo, hi): the first cell for which `isSolid` is
        /// true. Round 10 casts against a coarse scale's drawn blocks with it (BrickScaleBlocks.IsDrawnCube).
        public static bool RaycastGrid(double ox, double oy, double oz, double dx, double dy, double dz, int[] lo, int[] hi,
                                       Func<int, int, int, bool> isSolid, out BrickRayHit hit)
        {
            hit = default;
            double[] o = { ox, oy, oz }, d = { dx, dy, dz };

            // Clip the ray to the box around all cubes.
            double tEnter = 0.0, tExit = double.PositiveInfinity;
            int enterAxis = -1;
            for (int a = 0; a < 3; a++)
            {
                if (Math.Abs(d[a]) < 1e-12)
                {
                    if (o[a] < lo[a] || o[a] > hi[a]) return false;
                    continue;
                }
                double t1 = (lo[a] - o[a]) / d[a], t2 = (hi[a] - o[a]) / d[a];
                if (t1 > t2) { double swap = t1; t1 = t2; t2 = swap; }
                if (t1 > tEnter) { tEnter = t1; enterAxis = a; }
                if (t2 < tExit) tExit = t2;
            }
            if (tEnter > tExit) return false;

            int[] cell = new int[3], step = new int[3];
            double[] tMax = new double[3], tDelta = new double[3];
            for (int a = 0; a < 3; a++)
            {
                double p = o[a] + d[a] * tEnter;
                int c = (int)Math.Floor(p);
                if (a == enterAxis) c = d[a] > 0 ? lo[a] : hi[a] - 1; // the face we entered through
                cell[a] = Math.Max(lo[a], Math.Min(hi[a] - 1, c));
                if (d[a] > 1e-12) { step[a] = 1; tMax[a] = (cell[a] + 1 - o[a]) / d[a]; tDelta[a] = 1.0 / d[a]; }
                else if (d[a] < -1e-12) { step[a] = -1; tMax[a] = (cell[a] - o[a]) / d[a]; tDelta[a] = -1.0 / d[a]; }
                else { step[a] = 0; tMax[a] = double.PositiveInfinity; tDelta[a] = double.PositiveInfinity; }
            }

            double t = tEnter;
            int lastAxis = enterAxis;
            while (true)
            {
                if (isSolid(cell[0], cell[1], cell[2]))
                {
                    int nx = 0, ny = 0, nz = 0;
                    if (lastAxis == 0) nx = -step[0];
                    else if (lastAxis == 1) ny = -step[1];
                    else if (lastAxis == 2) nz = -step[2];
                    hit = new BrickRayHit(new BrickCube(cell[0], cell[1], cell[2]), nx, ny, nz, t, ox + dx * t, oy + dy * t, oz + dz * t);
                    return true;
                }
                int axis = tMax[0] <= tMax[1] ? (tMax[0] <= tMax[2] ? 0 : 2) : (tMax[1] <= tMax[2] ? 1 : 2);
                t = tMax[axis];
                if (t > tExit + 1e-9) return false;
                cell[axis] += step[axis];
                if (cell[axis] < lo[axis] || cell[axis] >= hi[axis]) return false;
                tMax[axis] += tDelta[axis];
                lastAxis = axis;
            }
        }
    }

    /// Where a ray first meets a solid cube: the cube, the outward normal of the face it entered through
    /// (one of the six axis directions; all zero if the ray started inside a cube), the ray parameter and the
    /// point.
    public readonly struct BrickRayHit
    {
        public BrickCube Cube { get; }
        public int NormalX { get; }
        public int NormalY { get; }
        public int NormalZ { get; }
        public double T { get; }
        public double PointX { get; }
        public double PointY { get; }
        public double PointZ { get; }

        public BrickRayHit(BrickCube cube, int nx, int ny, int nz, double t, double px, double py, double pz)
        {
            Cube = cube; NormalX = nx; NormalY = ny; NormalZ = nz; T = t; PointX = px; PointY = py; PointZ = pz;
        }

        /// A top face: the only kind of face a unit can stand on.
        public bool IsTopFace => NormalY == 1;

        public override string ToString() =>
            Cube + " face (" + NormalX + "," + NormalY + "," + NormalZ + ") at (" + PointX + ", " + PointY + ", " + PointZ + ")";
    }
}
