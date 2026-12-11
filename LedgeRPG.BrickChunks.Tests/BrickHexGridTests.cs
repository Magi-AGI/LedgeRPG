using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 7 evidence. Owner: "remove the seams (spaces) between the cubes, and overlay a hex-like grid over
    /// the top of the cubes, as a way of simulating hex-like movement, even though we know that the actual
    /// terrain is represented by these cubes in the lower logical layer."
    /// Covers BrickCubeDrawing.cs (the cubes, drawn with no gaps) and BrickHexGrid.cs (the hex overlay:
    /// topology, presentation and picking), both linked from the Unity project.
    public class BrickHexGridTests
    {
        private const int S = BrickChunkLayout.Size;

        /// The demo board: BrickChunkBootstrap.Columns x BrickChunkBootstrap.Rows chunks.
        private const int BoardColumns = 3;
        private const int BoardRows = 4;

        /// The packet's geometric lead, in thirds of a cube: (0,+4/3) (+1,+2/3) (+1,-2/3) (0,-4/3) (-1,-2/3) (-1,+2/3).
        private static readonly int[] LeadDx3 = { 0, 3, 3, 0, -3, -3 };
        private static readonly int[] LeadDz3 = { 4, 2, -2, -4, -2, 2 };

        private readonly ITestOutputHelper _output;

        public BrickHexGridTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static IEnumerable<BrickChunk> Chunks(int min, int max)
        {
            for (int r = min; r <= max; r++)
                for (int c = min; c <= max; c++)
                    yield return new BrickChunk(c, r);
        }

        private static List<BrickChunk> Board()
        {
            var board = new List<BrickChunk>();
            for (int r = 0; r < BoardRows; r++)
                for (int c = 0; c < BoardColumns; c++)
                    board.Add(new BrickChunk(c, r));
            return board;
        }

        private static bool OnBoard(BrickChunk chunk) =>
            chunk.Column >= 0 && chunk.Column < BoardColumns && chunk.Row >= 0 && chunk.Row < BoardRows;

        private static bool Before(BrickChunk a, BrickChunk b) => a.Row < b.Row || (a.Row == b.Row && a.Column < b.Column);

        private static BrickChunk Lowest(IEnumerable<BrickChunk> chunks) =>
            chunks.Aggregate((best, c) => Before(c, best) ? c : best);

        /// Every chunk near the point (xn / den, zn / den) whose closed hexagon contains it.
        private static List<BrickChunk> Touching(long xn, long zn, long den)
        {
            int cx = (int)Math.Floor((double)xn / den), cz = (int)Math.Floor((double)zn / den);
            var near = BrickChunkLayout.ChunkOf(new BrickCell(cx, cz));
            var found = new List<BrickChunk>();
            for (int r = near.Row - 2; r <= near.Row + 2; r++)
                for (int c = near.Column - 2; c <= near.Column + 2; c++)
                {
                    var chunk = new BrickChunk(c, r);
                    if (BrickHexGrid.Classify(chunk, xn, zn, den) >= 0) found.Add(chunk);
                }
            return found;
        }

        /// Per axis, the length two boxes share: positive overlap, 0 touching, negative a gap.
        private static double[] Shared(BrickBox a, BrickBox b) => new[]
        {
            Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX),
            Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY),
            Math.Min(a.MaxZ, b.MaxZ) - Math.Max(a.MinZ, b.MinZ),
        };

        [Fact]
        public void Drawing_RoundSevenFillsEveryCell_TheConstantsAndEveryCubesBox()
        {
            Assert.Equal(1.0, BrickCubeDrawing.Pitch);
            Assert.Equal(1.0, BrickCubeDrawing.CubeFill);   // round 6: 0.82
            Assert.Equal(1.0, BrickCubeDrawing.ChunkPull);  // round 6: 0.92
            Assert.Equal(1.0, BrickCubeDrawing.ChunkMidY);
            Assert.Equal(2.0, BrickCubeDrawing.TopY);       // the terrain surface under the overlay
            Assert.Equal(0.0, BrickCubeDrawing.BaseY);

            // Each cube is drawn exactly over its own unit cell, negative coordinates included.
            foreach (var chunk in Chunks(-3, 3))
                foreach (var cube in BrickChunkLayout.CubesOf(chunk))
                {
                    var box = BrickCubeDrawing.CubeExtent(cube);
                    Assert.Equal((double)cube.X, box.MinX);
                    Assert.Equal((double)cube.X + 1, box.MaxX);
                    Assert.Equal((double)cube.Y, box.MinY);
                    Assert.Equal((double)cube.Y + 1, box.MaxY);
                    Assert.Equal((double)cube.Z, box.MinZ);
                    Assert.Equal((double)cube.Z + 1, box.MaxZ);
                }
        }

        [Fact]
        public void Cubes_TouchOnEverySharedFace_AndNeverOverlap_OnTheDemoBoard()
        {
            var cubes = Board().SelectMany(BrickChunkLayout.CubesOf).ToList();
            Assert.Equal(96, cubes.Count);

            int intraSide = 0, intraVertical = 0, interSide = 0, interSideAcrossRows = 0, interVertical = 0;
            int edgeOrCornerOnly = 0, apart = 0;
            for (int i = 0; i < cubes.Count; i++)
                for (int j = i + 1; j < cubes.Count; j++)
                {
                    var a = cubes[i];
                    var b = cubes[j];
                    var boxA = BrickCubeDrawing.CubeExtent(a);
                    var boxB = BrickCubeDrawing.CubeExtent(b);
                    Assert.Equal(0.0, boxA.OverlapVolume(boxB)); // no two cubes overlap

                    var shared = Shared(boxA, boxB);
                    int dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
                    if (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) == 1)
                    {
                        // Face-sharing cubes touch over the whole shared face, with tolerance 0: no gap, no
                        // overlap along the axis they meet on, and the full cube width along the other two.
                        int axis = dx != 0 ? 0 : dy != 0 ? 1 : 2;
                        for (int k = 0; k < 3; k++)
                            Assert.Equal(k == axis ? 0.0 : BrickCubeDrawing.CubeFill * BrickCubeDrawing.Pitch, shared[k]);

                        bool sameChunk = BrickChunkLayout.ChunkOf(a) == BrickChunkLayout.ChunkOf(b);
                        if (dy != 0)
                        {
                            if (sameChunk) intraVertical++;
                            else interVertical++;
                        }
                        else if (sameChunk) intraSide++;
                        else
                        {
                            interSide++;
                            if (dz != 0) interSideAcrossRows++; // different chunk rows: across the staggered boundary
                        }
                    }
                    else if (shared.Any(s => s < 0)) apart++;
                    else
                    {
                        // Cubes that share no face meet at most along an edge or at a corner.
                        Assert.True(shared.Count(s => s > 0) <= 1);
                        edgeOrCornerOnly++;
                    }
                }

            _output.WriteLine("face contacts: intra-chunk sideways " + intraSide + ", intra-chunk vertical " + intraVertical +
                              ", inter-chunk sideways " + interSide + " (of which across a row boundary " + interSideAcrossRows +
                              "), inter-chunk vertical " + interVertical + "; edge/corner-only " + edgeOrCornerOnly +
                              "; apart " + apart + "; tolerance 0");
            Assert.Equal(96, intraSide);           // 2 layers x (24 along X + 24 along Z)
            Assert.Equal(48, intraVertical);       // one per footprint cell: the old layer seam
            Assert.Equal(62, interSide);           // 2 layers x (16 along a row + 15 across row boundaries)
            Assert.Equal(30, interSideAcrossRows);
            Assert.Equal(0, interVertical);        // one chunk tier: no chunk stands on another
            Assert.Equal(96 * 95 / 2, intraSide + intraVertical + interSide + edgeOrCornerOnly + apart);
        }

        [Fact]
        public void Hex_VerticesAreTheStretchedPointyTopHexagon_WithTheChunkFootprintsArea()
        {
            Assert.Equal(LeadDx3, BrickHexGrid.VertexDx3);
            Assert.Equal(LeadDz3, BrickHexGrid.VertexDz3);
            Assert.Equal(9 * S * S, BrickHexGrid.AreaInSquareThirds);

            foreach (var chunk in Chunks(-5, 5))
            {
                var origin = BrickChunkLayout.OriginOf(chunk);
                var centre = BrickHexGrid.Centre3(chunk);
                BrickCubeDrawing.ChunkCentre(chunk, out double cx, out _, out double cz);
                Assert.Equal(cx, centre.X3 / 3.0);
                Assert.Equal(cz, centre.Z3 / 3.0);

                var v = BrickHexGrid.Vertices3(chunk);
                long twiceSignedArea = 0;
                for (int i = 0; i < 6; i++)
                {
                    Assert.Equal(centre.X3 + LeadDx3[i], v[i].X3);
                    Assert.Equal(centre.Z3 + LeadDz3[i], v[i].Z3);
                    var p = v[i];
                    var q = v[(i + 1) % 6];
                    twiceSignedArea += (long)p.X3 * q.Z3 - (long)q.X3 * p.Z3;
                }
                // Clockwise seen from above (X right, Z up), area 36 square thirds = 4 cubes: the 2 x 2 footprint.
                Assert.Equal(-2L * BrickHexGrid.AreaInSquareThirds, twiceSignedArea);

                // The two upright edges lie exactly on the chunk's left and right footprint borders ...
                Assert.Equal(3 * (origin.X + S), v[1].X3);
                Assert.Equal(3 * (origin.X + S), v[2].X3);
                Assert.Equal(3 * origin.X, v[4].X3);
                Assert.Equal(3 * origin.X, v[5].X3);
                // ... and the top and bottom points reach 1/3 of a cube past the footprint, over the next chunk row.
                Assert.Equal(3 * (origin.Z + S) + 1, v[0].Z3);
                Assert.Equal(3 * origin.Z - 1, v[3].Z3);
            }

            // It is a regular hexagon stretched along Z by 2/sqrt(3): squash Z back and all six vertices sit the
            // same distance from the centre.
            double squash = Math.Sqrt(3.0) / 2.0;
            for (int i = 0; i < 6; i++)
            {
                double x = LeadDx3[i] / 3.0, z = LeadDz3[i] / 3.0 * squash;
                Assert.Equal(2.0 / Math.Sqrt(3.0), Math.Sqrt(x * x + z * z), 12);
            }
        }

        [Fact]
        public void Hex_EachEdge_IsSharedWithExactlyOneNeighbour_EndpointsEqual_BothWays()
        {
            var window = Chunks(-7, 7).ToList();
            foreach (var chunk in Chunks(-4, 4))
            {
                var mine = BrickHexGrid.Vertices3(chunk);
                var neighbours = BrickChunkLayout.Neighbours(chunk);
                var across = new HashSet<BrickChunk>();
                for (int i = 0; i < 6; i++)
                {
                    var p = mine[i];
                    var q = mine[(i + 1) % 6];
                    var sharers = new List<(BrickChunk chunk, int edge)>();
                    foreach (var other in window)
                    {
                        if (other == chunk) continue;
                        var theirs = BrickHexGrid.Vertices3(other);
                        for (int j = 0; j < 6; j++)
                        {
                            var a = theirs[j];
                            var b = theirs[(j + 1) % 6];
                            // Read the same way round, a shared edge would mean the two hexagons overlap.
                            Assert.False(a == p && b == q);
                            if (a == q && b == p) sharers.Add((other, j));
                        }
                    }

                    var (otherChunk, otherEdge) = Assert.Single(sharers);
                    Assert.Contains(otherChunk, neighbours);
                    Assert.Equal(otherChunk, BrickHexGrid.NeighbourAcross(chunk, i));
                    Assert.Equal((i + 3) % 6, otherEdge);
                    Assert.Equal(chunk, BrickHexGrid.NeighbourAcross(otherChunk, otherEdge));
                    Assert.Equal(BrickHexGrid.Edges3(chunk)[i], BrickHexGrid.Edges3(otherChunk)[otherEdge]);
                    Assert.True(across.Add(otherChunk));
                }

                // Six edges, six different chunks: exactly Neighbours. And each Neighbours chunk shares exactly one
                // edge, while no other chunk shares any.
                Assert.Equal(new HashSet<BrickChunk>(neighbours), across);
                var myEdges = BrickHexGrid.Edges3(chunk);
                foreach (var other in window)
                {
                    if (other == chunk) continue;
                    int shared = BrickHexGrid.Edges3(other).Count(e => myEdges.Contains(e));
                    Assert.Equal(neighbours.Contains(other) ? 1 : 0, shared);
                }
            }
        }

        [Fact]
        public void Hex_AdjacencyFromSharedEdges_EqualsNeighbours_AndHexToChunkIsOneToOne()
        {
            var region = Chunks(-6, 6).ToList();
            var owners = new Dictionary<HexEdge3, List<BrickChunk>>();
            foreach (var chunk in region)
                foreach (var edge in BrickHexGrid.Edges3(chunk))
                {
                    if (!owners.TryGetValue(edge, out var list)) owners[edge] = list = new List<BrickChunk>();
                    list.Add(chunk);
                }
            Assert.All(owners.Values, list => Assert.InRange(list.Count, 1, 2));

            var adjacency = region.ToDictionary(c => c, c => new HashSet<BrickChunk>());
            foreach (var list in owners.Values.Where(l => l.Count == 2))
            {
                adjacency[list[0]].Add(list[1]);
                adjacency[list[1]].Add(list[0]);
            }
            // Away from the region's rim (where every neighbour is in the region), shared edges give exactly Neighbours.
            foreach (var chunk in Chunks(-5, 5))
                Assert.Equal(new HashSet<BrickChunk>(BrickChunkLayout.Neighbours(chunk)), adjacency[chunk]);

            // One hexagon per chunk and one chunk per hexagon: distinct centres, each inside its own chunk's
            // footprint, and picking a centre returns that chunk.
            var centres = new HashSet<HexPoint3>();
            foreach (var chunk in region)
            {
                var c = BrickHexGrid.Centre3(chunk);
                Assert.True(centres.Add(c));
                Assert.Equal(chunk, BrickChunkLayout.ChunkOf(new BrickCell(c.X3 / 3 - (c.X3 < 0 && c.X3 % 3 != 0 ? 1 : 0),
                                                                          c.Z3 / 3 - (c.Z3 < 0 && c.Z3 % 3 != 0 ? 1 : 0))));
                Assert.Equal(1, BrickHexGrid.Classify(chunk, c.X3, c.Z3, 3));
                Assert.Equal(chunk, BrickHexGrid.PickExact(c.X3, c.Z3, 3));
                Assert.Equal(chunk, BrickHexGrid.Pick(c.X3 / 3.0, c.Z3 / 3.0));
            }
        }

        [Fact]
        public void Hex_Tiling_HasNoGapsAndNoOverlaps_OnAFine24thGrid_AndEachHexHasTheFootprintsArea()
        {
            const int den = 24; // a multiple of 3, so the samples land exactly on every vertex, and on the edges
            const int lo = -2 * den, hi = 8 * den;
            var candidates = Chunks(-4, 6).ToList();
            var interior = candidates.ToDictionary(c => c, c => 0L);
            var boundary = candidates.ToDictionary(c => c, c => 0L);
            long samples = 0, onEdges = 0, onVertices = 0;
            for (int zn = lo; zn <= hi; zn++)
                for (int xn = lo; xn <= hi; xn++)
                {
                    int inside = 0, closed = 0;
                    foreach (var chunk in candidates)
                    {
                        int k = BrickHexGrid.Classify(chunk, xn, zn, den);
                        if (k > 0) { inside++; interior[chunk]++; }
                        if (k == 0) boundary[chunk]++;
                        if (k >= 0) closed++;
                    }
                    Assert.True(closed >= 1, "gap at (" + xn + "/" + den + ", " + zn + "/" + den + ")");
                    Assert.True(inside <= 1, "overlap at (" + xn + "/" + den + ", " + zn + "/" + den + ")");
                    if (inside == 1) Assert.Equal(1, closed); // strictly inside one hexagon: in no other, even its edge
                    else if (closed == 2) onEdges++;
                    else if (closed == 3) onVertices++;
                    else Assert.Fail("a boundary point touched by " + closed + " hexagons");
                    samples++;
                }

            // Pick's theorem on the 1/24 lattice, exact: area = interior + boundary / 2 - 1, in (1/24)^2 units.
            // Every hexagon lying wholly inside the sampled window has exactly the 2 x 2 footprint's area.
            int checkedHexes = 0;
            foreach (var chunk in candidates)
            {
                var v = BrickHexGrid.Vertices3(chunk);
                if (v.Any(p => p.X3 * (den / 3) < lo || p.X3 * (den / 3) > hi || p.Z3 * (den / 3) < lo || p.Z3 * (den / 3) > hi))
                    continue;
                long twiceArea = 2 * interior[chunk] + boundary[chunk] - 2;
                Assert.Equal(2L * S * S * den * den, twiceArea);
                checkedHexes++;
            }

            _output.WriteLine("samples " + samples + " at 1/" + den + " over [-2,8]^2; on shared edges " + onEdges +
                              ", on vertices " + onVertices + "; hexagons area-checked by Pick's theorem " + checkedHexes);
            Assert.Equal(241L * 241L, samples);
            Assert.True(checkedHexes >= 12);
        }

        [Fact]
        public void Picking_RoundTripsAtCentres_AndIsDefiniteOnVerticesAndEdges()
        {
            foreach (var chunk in Chunks(-4, 4))
            {
                var c = BrickHexGrid.Centre3(chunk);
                Assert.Equal(chunk, BrickHexGrid.PickExact(c.X3, c.Z3, 3));
                Assert.Equal(chunk, BrickHexGrid.Pick(c.X3 / 3.0, c.Z3 / 3.0));

                var v = BrickHexGrid.Vertices3(chunk);
                for (int i = 0; i < 6; i++)
                {
                    // A vertex is a corner of exactly three hexagons; the rule takes the lowest row, then column.
                    var three = Touching(v[i].X3, v[i].Z3, 3);
                    Assert.Equal(3, three.Count);
                    Assert.Contains(chunk, three);
                    Assert.Equal(Lowest(three), BrickHexGrid.PickExact(v[i].X3, v[i].Z3, 3));
                    // Most vertices are not exact in floating point (thirds); there Pick still returns one of the three.
                    Assert.Contains(BrickHexGrid.Pick(v[i].X3 / 3.0, v[i].Z3 / 3.0), three);

                    // An edge's midpoint is on exactly two hexagons: this one and the neighbour across the edge.
                    long mx = v[i].X3 + v[(i + 1) % 6].X3, mz = v[i].Z3 + v[(i + 1) % 6].Z3; // midpoint (mx/6, mz/6)
                    var two = Touching(mx, mz, 6);
                    Assert.Equal(new HashSet<BrickChunk> { chunk, BrickHexGrid.NeighbourAcross(chunk, i) }, new HashSet<BrickChunk>(two));
                    var expected = Lowest(two);
                    Assert.Equal(expected, BrickHexGrid.PickExact(mx, mz, 6));
                    // Edge midpoints are whole or half numbers, exact in floating point, so Pick agrees there.
                    Assert.Equal(expected, BrickHexGrid.Pick(mx / 6.0, mz / 6.0));
                }
            }

            // Named cases on the demo board.
            Assert.Equal(new BrickChunk(1, 2), BrickHexGrid.Pick(4.0, 5.0)); // upright edge shared with [2,2]
            Assert.Equal(new BrickChunk(1, 2), BrickHexGrid.Pick(3.5, 6.0)); // slanted edge shared with [1,3]
            Assert.Equal(new BrickChunk(1, 2), BrickHexGrid.PickExact(9, 19, 3)); // top point (3, 19/3): [1,2], [0,3], [1,3]
            // The self-test's sloped-border point: over cube (3, 6), which is [1,3]'s, but inside [1,2]'s top point.
            Assert.Equal(new BrickChunk(1, 3), BrickChunkLayout.ChunkOf(new BrickCell(3, 6)));
            Assert.Equal(new BrickChunk(1, 2), BrickHexGrid.Pick(3.15, 6.15));
        }

        [Fact]
        public void Picking_OnTheFiniteBoard_PicksNothingPastTheOuterOutline_AndTheOutlineIsOneClosedLoop()
        {
            Func<BrickChunk, bool> onBoard = OnBoard;
            // [0,0]'s bottom point reaches 1/3 of a cube past the cubes, and still picks [0,0] ...
            Assert.Equal(new BrickChunk(0, 0), BrickHexGrid.PickOnBoard(1.0, -0.15, onBoard));
            // ... but past its hexagon there is nothing.
            Assert.Null(BrickHexGrid.PickOnBoard(1.0, -0.45, onBoard));
            Assert.Null(BrickHexGrid.PickOnBoard(-0.2, 1.0, onBoard));
            Assert.Equal(new BrickChunk(0, 3), BrickHexGrid.PickOnBoard(2.0, 8.2, onBoard));
            Assert.Null(BrickHexGrid.PickOnBoard(2.0, 8.5, onBoard));
            // The outer corner of an edge cube lies in an off-board chunk's hexagon, so it picks nothing.
            Assert.Equal(new BrickChunk(-1, -1), BrickHexGrid.Pick(0.1, 0.1));
            Assert.Null(BrickHexGrid.PickOnBoard(0.1, 0.1, onBoard));
            // A ray that misses or grazes the plane.
            Assert.Null(BrickHexGrid.PickOnBoard(double.NaN, 1.0, onBoard));
            Assert.Null(BrickHexGrid.PickOnBoard(1.0, double.PositiveInfinity, onBoard));
            Assert.Null(BrickHexGrid.PickOnBoard(1e12, 1.0, onBoard));

            // The board's outer outline: its boundary edges form one closed loop through 26 vertices.
            var boundary = BrickHexGrid.GridEdges(Board()).Where(e => e.IsBoundary).Select(e => e.Edge).ToList();
            Assert.Equal(26, boundary.Count);
            var links = new Dictionary<HexPoint3, List<HexPoint3>>();
            foreach (var e in boundary)
            {
                if (!links.ContainsKey(e.A)) links[e.A] = new List<HexPoint3>();
                if (!links.ContainsKey(e.B)) links[e.B] = new List<HexPoint3>();
                links[e.A].Add(e.B);
                links[e.B].Add(e.A);
            }
            Assert.All(links.Values, l => Assert.Equal(2, l.Count));
            var start = boundary[0].A;
            var previous = start;
            var current = links[start][0];
            int walked = 1;
            while (current != start)
            {
                var next = links[current][0] == previous ? links[current][1] : links[current][0];
                previous = current;
                current = next;
                walked++;
                Assert.True(walked <= boundary.Count);
            }
            Assert.Equal(boundary.Count, walked);
        }

        [Fact]
        public void Picking_TheLitHexAlwaysContainsThePointer_AndHowItSitsOverTheCubes()
        {
            // Sample the middle of every 1/48 square over the board and its surroundings. PICKING lights the hexagon
            // under the pointer (PickOnBoard), and the cube highlight is always that hexagon's own chunk. Measure
            // how that sits over the cube tops: whether the cube top under the pointer belongs to the lit chunk.
            const int den = 96; // samples at odd 96ths: the middles of the 1/48 squares, never on a hexagon edge
            Func<BrickChunk, bool> onBoard = OnBoard;
            long same = 0, otherChunksCube = 0, overNoCube = 0, cubeButNothingLit = 0, nothingAtAll = 0;
            for (int zn = -96 + 1; zn < 10 * 96; zn += 2)
                for (int xn = -96 + 1; xn < 9 * 96; xn += 2)
                {
                    var lit = BrickHexGrid.PickOnBoard(xn / (double)den, zn / (double)den, onBoard);
                    var cubeChunk = BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(xn / (double)den), (int)Math.Floor(zn / (double)den)));
                    bool overACube = onBoard(cubeChunk);
                    if (lit.HasValue)
                    {
                        Assert.Equal(1, BrickHexGrid.Classify(lit.Value, xn, zn, den)); // the lit hexagon contains the pointer
                        Assert.Equal(lit.Value, BrickHexGrid.PickExact(xn, zn, den));
                        if (!overACube) overNoCube++;
                        else if (cubeChunk == lit.Value) same++;
                        else
                        {
                            otherChunksCube++;
                            Assert.Contains(cubeChunk, BrickChunkLayout.Neighbours(lit.Value)); // only ever a neighbour's corner
                        }
                    }
                    else if (overACube) cubeButNothingLit++;
                    else nothingAtAll++;
                }

            const double cell = 1.0 / (48.0 * 48.0); // area of one sample square, in square cubes
            double sameArea = same * cell, neighbourArea = otherChunksCube * cell, overhangArea = overNoCube * cell, unlitArea = cubeButNothingLit * cell;
            _output.WriteLine("board top 48 square cubes; lit hex over its own chunk's cubes " + sameArea.ToString("F4") +
                              ", over a neighbour chunk's cube " + neighbourArea.ToString("F4") +
                              ", hanging past the cubes " + overhangArea.ToString("F4") +
                              "; cube top with nothing lit (outer corners of edge cubes) " + unlitArea.ToString("F4"));
            // Exact values: each hexagon keeps 11/3 of its own 2 x 2 footprint and gives its four corners (1/12 each)
            // to neighbours. On this board 18 half-tips hang past the cubes and 18 outer cube corners pick nothing.
            Assert.Equal(44.0, sameArea, 1);
            Assert.Equal(2.5, neighbourArea, 1);
            Assert.Equal(1.5, overhangArea, 1);
            Assert.Equal(1.5, unlitArea, 1);
            Assert.Equal(48.0, sameArea + neighbourArea + unlitArea, 6); // every cube top sample is counted once
        }

        [Fact]
        public void MarkerStep_AcceptsExactlyTheSixNeighbours_AndRefusesEverythingElse()
        {
            foreach (var from in Chunks(-4, 4))
            {
                var mine = BrickHexGrid.Edges3(from);
                int accepted = 0;
                foreach (var to in Chunks(-7, 7))
                {
                    bool step = BrickHexGrid.CanStep(from, to);
                    Assert.Equal(to != from && BrickHexGrid.Edges3(to).Any(e => mine.Contains(e)), step);
                    Assert.Equal(BrickChunkLayout.Neighbours(from).Contains(to), step);
                    Assert.Equal(BrickHexGrid.CanStep(to, from), step);
                    if (step) accepted++;
                }
                Assert.Equal(6, accepted);
                Assert.False(BrickHexGrid.CanStep(from, from)); // staying put is not a step
            }

            // The demo's script: start on [1,2], step to [1,1] (accepted), then try [0,2] (refused).
            Assert.True(BrickHexGrid.CanStep(new BrickChunk(1, 2), new BrickChunk(1, 1)));
            Assert.False(BrickHexGrid.CanStep(new BrickChunk(1, 1), new BrickChunk(0, 2)));
            // Other diagonal-looking non-neighbours, and longer jumps, all refused.
            Assert.False(BrickHexGrid.CanStep(new BrickChunk(1, 1), new BrickChunk(0, 0)));
            Assert.False(BrickHexGrid.CanStep(new BrickChunk(1, 2), new BrickChunk(2, 1)));
            Assert.False(BrickHexGrid.CanStep(new BrickChunk(1, 2), new BrickChunk(2, 3)));
            Assert.False(BrickHexGrid.CanStep(new BrickChunk(1, 2), new BrickChunk(1, 0)));
            Assert.False(BrickHexGrid.CanStep(new BrickChunk(1, 2), new BrickChunk(3, 2)));
        }

        [Fact]
        public void Overlay_GridEdges_DrawEveryEdgeOnce_ForTheThreeByFourBoard()
        {
            var board = Board();
            var edges = BrickHexGrid.GridEdges(board);
            Assert.Equal(49, edges.Count);
            Assert.Equal(23, edges.Count(e => !e.IsBoundary));
            Assert.Equal(26, edges.Count(e => e.IsBoundary));
            Assert.Equal(edges.Count, edges.Select(e => e.Edge).Distinct().Count()); // nothing drawn twice

            // Interior edges are exactly the neighbouring pairs on the board: 46 neighbour links, 23 pairs.
            int links = board.Sum(c => BrickChunkLayout.Neighbours(c).Count(OnBoard));
            Assert.Equal(46, links);
            Assert.Equal(links / 2, edges.Count(e => !e.IsBoundary));

            foreach (var e in edges)
            {
                Assert.True(OnBoard(e.First));
                Assert.Contains(e.Edge, BrickHexGrid.Edges3(e.First));
                if (e.Second.HasValue)
                {
                    var second = e.Second.Value;
                    Assert.True(OnBoard(second));
                    Assert.True(BrickHexGrid.CanStep(e.First, second));
                    Assert.Contains(e.Edge, BrickHexGrid.Edges3(second));
                    // The dedupe rule: a shared edge is listed once, under the earlier chunk in (row, column) order.
                    Assert.True(Before(e.First, second));
                }
                else
                {
                    // A boundary edge faces a chunk that is not on the board.
                    int i = Array.IndexOf(BrickHexGrid.Edges3(e.First), e.Edge);
                    Assert.False(OnBoard(BrickHexGrid.NeighbourAcross(e.First, i)));
                }
            }
            foreach (var chunk in board)
                foreach (var edge in BrickHexGrid.Edges3(chunk))
                    Assert.Single(edges, e => e.Edge == edge);

            // The same list whatever order the chunks come in.
            Assert.Equal(edges.Select(e => e.Edge), BrickHexGrid.GridEdges(Enumerable.Reverse(board)).Select(e => e.Edge));
        }
    }
}
