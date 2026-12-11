using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 11 (owner: "we need to distinguish the terrain from the cube size"; approved: "build it with a mesh").
    /// Covers BrickScaleMeshes.cs: the one cube a hex stands for (CubeBox), the terrain surface mesh each cube carries,
    /// derived from the fine cubes, its protected shapes (the bridge's deck, underside and open road), its smoothing
    /// (the hillside as a slope, the mesa's cliff as a wall), its shared edges (no cracks or seams, half-offset rows
    /// included), its level of detail per scale, picking against what is drawn, and the hexagons laid on the surface.
    public class BrickScaleMeshTests
    {
        private readonly ITestOutputHelper _output;

        public BrickScaleMeshTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static readonly BrickWalkGrid Grid = new BrickWalkGrid(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
        private static readonly BrickScale[] Coarse = { BrickScale.Parent, BrickScale.Grandparent };
        private static readonly Dictionary<(BrickScale, int), BrickScaleMesh> Cache = new Dictionary<(BrickScale, int), BrickScaleMesh>();
        private static BrickScaleMesh Mesh(BrickScale scale, int cut = BrickWalkPicking.NoCut)
        {
            lock (Cache)
            {
                if (!Cache.TryGetValue((scale, cut), out var m)) Cache[(scale, cut)] = m = BrickScaleMesh.Build(Grid, scale, cut);
                return m;
            }
        }

        private static BrickChunk H(int column, int row) => new BrickChunk(column, row);
        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);
        private static readonly WalkCell Deck = C(1, 2, 5);
        private static readonly WalkCell TunnelCell = C(1, 2, 1);
        private static readonly BrickChunk Bridge = H(1, 2), WestBank = H(0, 2), EastBank = H(2, 2);

        private static bool Inside(TerrainTriangle t, double x0, double z0, double x1, double z1)
        {
            double cx = (t.AX + t.BX + t.CX) / 3, cz = (t.AZ + t.BZ + t.CZ) / 3;
            return cx > x0 && cx < x1 && cz > z0 && cz < z1;
        }

        private static double PlanArea(TerrainTriangle t) =>
            Math.Abs((t.BX - t.AX) * (t.CZ - t.AZ) - (t.BZ - t.AZ) * (t.CX - t.AX)) / 2;

        // ------------------------------------------------------------------ the cube a hex stands for

        [Fact]
        public void Cube_IsOneUprightCubeOfTheScalesSize_UnderTheHexagon_HoldingEveryOwnedColumnCentre()
        {
            foreach (var scale in Coarse)
            {
                int s = BrickScaleMesh.CubeSizeOf(scale);
                Assert.Equal(scale == BrickScale.Parent ? 4 : 8, s);
                foreach (var cell in new[] { new CoarseCell(scale, 0, 0), new CoarseCell(scale, 0, 1), new CoarseCell(scale, -1, 1), new CoarseCell(scale, 2, -1) })
                    foreach (int tier in new[] { 0, 1 })
                    {
                        var (x0, y0, z0, x1, y1, z1) = BrickScaleMesh.CubeBox(scale, cell, tier);
                        Assert.Equal((double)s, x1 - x0, 9);
                        Assert.Equal((double)s, y1 - y0, 9);
                        Assert.Equal((double)s, z1 - z0, 9);
                        var c = BrickScales.Centre6(cell);
                        Assert.Equal(c.X, (x0 + x1) / 2, 9);
                        Assert.Equal(c.Z, (z0 + z1) / 2, 9);
                        Assert.Equal(tier * s, y0, 9);
                        // The cube is centred on the owned chunks (their mean), and holds them up to the brick offsets nested
                        // inside it: each level's children sit half a child apart, so at the parent scale every owned chunk's
                        // centre is inside, at the grandparent scale (chunk rows offset 0, 1, 2, 3 cubes) up to half a cube out.
                        var members = BrickScales.MembersOf(cell);
                        Assert.Equal(c.X, members.Average(m => BrickChunkLayout.OriginOf(m).X + 1.0), 9);
                        double slack = scale == BrickScale.Parent ? 0 : 0.5;
                        foreach (var member in members)
                        {
                            var o = BrickChunkLayout.OriginOf(member);
                            Assert.InRange(o.X + 1.0, x0 - slack, x1 + slack);
                            Assert.InRange(o.Z + 1.0, z0, z1);
                        }
                        var edges = BrickScaleMesh.CubeEdges(scale, cell, tier);
                        Assert.Equal(12, edges.Count);
                        var corners = edges.SelectMany(e => new[] { e.a, e.b }).Distinct().ToList();
                        Assert.Equal(8, corners.Count);
                        Assert.All(edges, e => Assert.Equal((double)s, Math.Sqrt(Math.Pow(e.b.x - e.a.x, 2) + Math.Pow(e.b.y - e.a.y, 2) + Math.Pow(e.b.z - e.a.z, 2)), 9));
                    }
            }
            Assert.Equal(1, BrickScaleMesh.TierOf(BrickScale.Parent, Deck.Floor));       // the deck's own cube (layer 4) at the parent scale: tier 1
            Assert.Equal(0, BrickScaleMesh.TierOf(BrickScale.Grandparent, Deck.Floor));  // at the grandparent scale, one cube holds deck and road
            Assert.Equal(0, BrickScaleMesh.TierOf(BrickScale.Grandparent, TunnelCell.Floor));
        }

        // ------------------------------------------------------------------ the bridge, at every coarse scale

        [Fact]
        public void Bridge_AtEveryCoarseScale_TheDeckIsASlabWithAnUnderside_OverAnOpenRoad_JoinedToBothBanks()
        {
            foreach (var scale in Coarse)
            {
                var mesh = Mesh(scale);
                Assert.Contains(Bridge, mesh.ProtectedColumns);
                var tris = mesh.Triangles;
                // The deck's top: exactly its floor, over its whole column (2 x 2 cubes).
                var deckTop = mesh.TopTrianglesOf(Deck).Select(i => tris[i]).ToList();
                Assert.NotEmpty(deckTop);
                Assert.All(deckTop, t => Assert.True(t.AY == 5 && t.BY == 5 && t.CY == 5 && t.Normal.y > 0, "the deck's top is flat at 5"));
                Assert.Equal(4.0, deckTop.Sum(PlanArea), 9);
                // Its underside: flat at 3 (the bottom of its rock-and-timber run), facing down, over the whole column.
                var under = tris.Where(t => t.Role == TerrainFaceRole.Underside && t.Column == Bridge).ToList();
                Assert.Equal(4.0, under.Sum(PlanArea), 9);
                Assert.All(under, t => Assert.True(t.AY == 3 && t.BY == 3 && t.CY == 3 && t.Normal.y < 0, "the underside is flat at 3 and faces down"));
                // The tunnel floor under it: its own top at 1.
                var floorTop = mesh.TopTrianglesOf(TunnelCell).Select(i => tris[i]).ToList();
                Assert.Equal(4.0, floorTop.Sum(PlanArea), 9);
                Assert.All(floorTop, t => Assert.True(t.AY == 1 && t.BY == 1 && t.CY == 1));
                // Real negative space: over the column's inside, nothing is drawn between the road (1) and the underside (3).
                Assert.DoesNotContain(tris, t => Inside(t, 2, 4, 4, 6) && new[] { t.AY, t.BY, t.CY }.Any(y => y > 1 + 1e-9 && y < 3 - 1e-9));
                // ... and a ray along the road at height 2, from the tunnel's south mouth to the board's north edge, meets nothing.
                int hit = mesh.PickTriangle(3.5, 2.0, 2.5, 0, 0, 1, out double t); // x 3.5: inside every road column (x 3..4 in common)
                Assert.True(hit < 0, $"{scale}: the ray along the road met {(hit >= 0 ? tris[hit].Role + " of " + tris[hit].Column : "")} at {t}");
                // Joined to both banks: along the shared edges the deck's run (3..5) and each bank's run (0..4) overlap from
                // 3 to 4, so neither side shows a wall there: the bank's side is exposed only under the deck (1..3, the
                // tunnel's wall), the deck's only above the bank (4..5, the step up onto it).
                foreach (var (bank, x) in new[] { (WestBank, 2.0), (EastBank, 4.0) })
                {
                    var bankWall = tris.Where(w => w.Role == TerrainFaceRole.Wall && w.Column == bank && Math.Abs(w.AX - x) < 1e-9 && Math.Abs(w.BX - x) < 1e-9 && Math.Abs(w.CX - x) < 1e-9
                                                   && new[] { w.AZ, w.BZ, w.CZ }.All(z => z >= 4 - 1e-9 && z <= 6 + 1e-9)).ToList();
                    Assert.NotEmpty(bankWall);
                    Assert.All(bankWall, w => Assert.True(new[] { w.AY, w.BY, w.CY }.All(y => y >= 1 - 1e-9 && y <= 3 + 1e-9), $"{bank}'s side under the deck stays between 1 and 3"));
                    var deckWall = tris.Where(w => w.Role == TerrainFaceRole.Wall && w.Column == Bridge && Math.Abs(w.AX - x) < 1e-9 && Math.Abs(w.BX - x) < 1e-9 && Math.Abs(w.CX - x) < 1e-9).ToList();
                    Assert.NotEmpty(deckWall);
                    Assert.All(deckWall, w => Assert.True(new[] { w.AY, w.BY, w.CY }.All(y => y >= 4 - 1e-9 && y <= 5 + 1e-9), "the deck's side shows only above the bank"));
                }
            }
            // At the grandparent scale the deck and its west bank are in different cubes: the shared-edge rule still joins them.
            var g = Mesh(BrickScale.Grandparent);
            var deckCube = g.Triangles[g.TopTrianglesOf(Deck)[0]].Cube;
            var bankCube = g.Triangles.First(t => t.Column == WestBank).Cube;
            Assert.NotEqual(deckCube.Column, bankCube.Column);
        }

        // ------------------------------------------------------------------ ordinary terrain: a slope and a cliff

        [Fact]
        public void Hillside_ReadsAsASlope_NoWallsBetweenItsFloors_TheirSharedCornersInBetween_AtEveryCoarseScale()
        {
            // West hillside: floors 3, 4, 5, 6 stepping west (columns -1 .. -4) in rows 0 .. 3; every step walk-linked.
            foreach (var scale in Coarse)
            {
                var mesh = Mesh(scale);
                var hill = new HashSet<BrickChunk>();
                for (int r = 0; r <= 3; r++)
                    for (int c = -4; c <= -1; c++) hill.Add(H(c, r));
                int shared = 0, graded = 0, cliffs = 0;
                foreach (var a in hill)
                {
                    var corners = BrickScaleMesh.Corners(a);
                    var cellA = Grid.CellsIn(a)[0];
                    foreach (var b in BrickChunkLayout.Neighbours(a).Where(hill.Contains))
                    {
                        var cellB = Grid.CellsIn(b)[0];
                        Assert.True(Grid.Classify(cellA, cellB).IsWalk, $"{cellA} -> {cellB}");
                        var common = corners.Intersect(BrickScaleMesh.Corners(b)).ToList();
                        Assert.Equal(2, common.Count);
                        foreach (var (x, z) in common)
                        {
                            if (mesh.IsProtectedCorner(x, z)) continue;
                            double ha = mesh.CornerHeightOf(cellA, x, z), hb = mesh.CornerHeightOf(cellB, x, z);
                            if (CliffWins(BrickWalkPicking.NoCut, cellA, x, z))
                            {
                                // Round 11 review: where the mesa's cliff meets the hillside's north edge, the cliff wins and
                                // the hillside's own floors keep their exact heights at that corner.
                                Assert.Equal(cellA.Floor, ha, 12);
                                Assert.Equal(cellB.Floor, hb, 12);
                                cliffs++;
                                continue;
                            }
                            Assert.Equal(ha, hb, 12); // one shared height: no seam, no step
                            shared++;
                            if (cellA.Floor != cellB.Floor)
                            {
                                // Between the two floors (a third linked floor at the corner can pull it to one end).
                                Assert.InRange(ha, Math.Min(cellA.Floor, cellB.Floor) - 1e-9, Math.Max(cellA.Floor, cellB.Floor) + 1e-9);
                                if (ha > Math.Min(cellA.Floor, cellB.Floor) + 1e-9 && ha < Math.Max(cellA.Floor, cellB.Floor) - 1e-9) graded++;
                            }
                        }
                    }
                }
                // No wall between two hillside columns, except on an edge ending at a corner where a cliff wins.
                var walls = mesh.Triangles.Where(t => t.Role == TerrainFaceRole.Wall && hill.Contains(t.Column)).ToList();
                int inner = 0, atCliffs = 0;
                foreach (var w in walls)
                {
                    double mx = (w.AX + w.BX + w.CX) / 3, mz = (w.AZ + w.BZ + w.CZ) / 3;
                    var (nx, _, nz) = w.Normal;
                    double n = Math.Sqrt(nx * nx + nz * nz);
                    var across = BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(mx + nx / n * 0.25), (int)Math.Floor(mz + nz / n * 0.25)));
                    if (!hill.Contains(across)) continue;
                    var cs = BrickScaleMesh.Corners(w.Column);
                    var cell = Grid.CellsIn(w.Column)[0];
                    bool onCliffEdge = Enumerable.Range(0, 6).Any(i =>
                    {
                        var (p, q) = (cs[i], cs[(i + 1) % 6]);
                        bool onEdge = new[] { (w.AX, w.AZ), (w.BX, w.BZ), (w.CX, w.CZ) }.All(v =>
                            Math.Abs((q.x - p.x) * (v.Item2 - p.z) - (q.z - p.z) * (v.Item1 - p.x)) < 1e-9 &&
                            v.Item1 >= Math.Min(p.x, q.x) - 1e-9 && v.Item1 <= Math.Max(p.x, q.x) + 1e-9 &&
                            v.Item2 >= Math.Min(p.z, q.z) - 1e-9 && v.Item2 <= Math.Max(p.z, q.z) + 1e-9);
                        return onEdge && (CliffWins(BrickWalkPicking.NoCut, cell, p.x, p.z) || CliffWins(BrickWalkPicking.NoCut, cell, q.x, q.z));
                    });
                    if (onCliffEdge) atCliffs++;
                    else inner++;
                }
                _output.WriteLine($"{scale}: {shared} shared hillside corners, {graded} between two floors, {cliffs} where the mesa's cliff wins; " +
                                  $"{inner} walls between hillside columns, besides {atCliffs} on edges ending where a cliff wins");
                Assert.Equal(0, inner);
                Assert.True(graded >= 12);
            }
        }

        [Fact]
        public void Cliff_TheMesasEastFaceStaysAWall_VerticalAndOverThreeCubesHigh_AtEveryCoarseScale()
        {
            // North-west mesa: floor 7 (columns -4, -3; rows 4 .. 7); open ground at floor 3 east of it (column -2).
            foreach (var scale in Coarse)
            {
                var mesh = Mesh(scale);
                int edges = 0;
                for (int r = 4; r <= 7; r++)
                {
                    var mesa = Grid.CellsIn(H(-3, r))[0];
                    Assert.Equal(7, mesa.Floor);
                    foreach (var b in BrickChunkLayout.Neighbours(H(-3, r)).Where(n => n.Column == -2 && n.Row >= 4 && Grid.IsColumn(n)))
                    {
                        var ground = Grid.CellsIn(b)[0];
                        Assert.Equal(3, ground.Floor);
                        Assert.False(Grid.Classify(mesa, ground).IsWalk);
                        var common = BrickScaleMesh.Corners(H(-3, r)).Intersect(BrickScaleMesh.Corners(b)).ToList();
                        Assert.Equal(2, common.Count);
                        foreach (var (x, z) in common)
                            Assert.True(mesh.CornerHeightOf(mesa, x, z) - mesh.CornerHeightOf(ground, x, z) > 3 - 1e-9, $"cliff at ({x},{z})");
                        // The wall fills the gap: its area along the edge equals the edge's length times the height difference.
                        var (p, q) = (common[0], common[1]);
                        double len = Math.Sqrt(Math.Pow(q.x - p.x, 2) + Math.Pow(q.z - p.z, 2));
                        double want = len * 0.5 * ((mesh.CornerHeightOf(mesa, p.x, p.z) - mesh.CornerHeightOf(ground, p.x, p.z)) +
                                                   (mesh.CornerHeightOf(mesa, q.x, q.z) - mesh.CornerHeightOf(ground, q.x, q.z)));
                        var wall = mesh.Triangles.Where(t => t.Role == TerrainFaceRole.Wall && t.Column == H(-3, r) && OnSegment(t, p, q)).ToList();
                        Assert.All(wall, t => Assert.Equal(0.0, t.Normal.y, 9)); // vertical
                        Assert.Equal(want, wall.Sum(t => t.Area), 9);
                        edges++;
                    }
                }
                Assert.True(edges >= 4);
            }
        }

        private static bool OnSegment(TerrainTriangle t, (int x, int z) p, (int x, int z) q)
        {
            foreach (var (x, z) in new[] { (t.AX, t.AZ), (t.BX, t.BZ), (t.CX, t.CZ) })
            {
                double cross = (q.x - p.x) * (z - p.z) - (q.z - p.z) * (x - p.x);
                double dot = (x - p.x) * (q.x - p.x) + (z - p.z) * (q.z - p.z);
                double len2 = (q.x - p.x) * (q.x - p.x) + (q.z - p.z) * (q.z - p.z);
                if (Math.Abs(cross) > 1e-9 || dot < -1e-9 || dot > len2 + 1e-9) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ shared edges: no cracks, no seams

        [Fact]
        public void SharedEdges_LinkedFloorsMeetAtOneHeight_AndWhereOneSideIsSolidAndTheOtherAirAWallIsDrawn_HalfOffsetEdgesIncluded()
        {
            foreach (var scale in Coarse)
                foreach (int cut in new[] { BrickWalkPicking.NoCut, 4, 2 })
                {
                    var mesh = Mesh(scale, cut);
                    int linkedCorners = 0, probes = 0, halfEdges = 0, cliffCorners = 0;
                    foreach (var a in Grid.Columns)
                    {
                        var ca = BrickScaleMesh.Corners(a);
                        for (int i = 0; i < 6; i++)
                        {
                            var p = ca[i];
                            var q = ca[(i + 1) % 6];
                            bool half = i == 0 || i == 1 || i == 3 || i == 4; // the brick-offset rows meet along half sides
                            double dx = q.x - p.x, dz = q.z - p.z, len = Math.Sqrt(dx * dx + dz * dz);
                            double nx = dz / len, nz = -dx / len;
                            var b = BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(p.x + dx / 2 + nx / 2), (int)Math.Floor(p.z + dz / 2 + nz / 2)));
                            if (!Grid.IsColumn(b)) continue;
                            if (half) halfEdges++;
                            // Linked floors on both sides take the same height at both corners.
                            foreach (var fa in Grid.CellsIn(a).Where(c => BrickWalkPicking.IsShown(c, cut)))
                                foreach (var fb in Grid.CellsIn(b).Where(c => BrickWalkPicking.IsShown(c, cut)))
                                {
                                    if (!Grid.Classify(fa, fb).IsWalk) continue;
                                    foreach (var (x, z) in new[] { p, q })
                                    {
                                        if (mesh.IsProtectedCorner(x, z)) continue;
                                        if (CliffWins(cut, fa, x, z))
                                        {
                                            // A floor neither can walk to also meets here: every floor keeps its own height.
                                            Assert.Equal(fa.Floor, mesh.CornerHeightOf(fa, x, z), 12);
                                            Assert.Equal(fb.Floor, mesh.CornerHeightOf(fb, x, z), 12);
                                            cliffCorners++;
                                            continue;
                                        }
                                        Assert.Equal(mesh.CornerHeightOf(fa, x, z), mesh.CornerHeightOf(fb, x, z), 12);
                                        linkedCorners++;
                                    }
                                }
                            // At the edge's middle, a horizontal ray from just inside b toward a, at heights inside every
                            // interval where a is solid and b is air (the runs and their drawn tops at the two corners), meets a
                            // wall facing it at the edge: the walls fill exactly what the tops leave open, so nothing cracks.
                            double mx = p.x + dx / 2, mz = p.z + dz / 2;
                            foreach (double y in SolidOnlyOnOneSide(mesh, a, b, p, q))
                            {
                                int tri = mesh.PickTriangle(mx + nx * 0.25, y, mz + nz * 0.25, -nx, 0, -nz, out double t);
                                Assert.True(tri >= 0 && mesh.Triangles[tri].Role == TerrainFaceRole.Wall && Math.Abs(t - 0.25) < 0.26,
                                    $"{scale} cut {cut}: no wall where {a} is solid and {b} is air at y {y} on edge {p}-{q} (met {(tri >= 0 ? mesh.Triangles[tri].Role.ToString() : "nothing")} at {t})");
                                probes++;
                            }
                        }
                    }
                    _output.WriteLine($"{scale} cut {cut}: {linkedCorners} linked corners agree; {cliffCorners} where a cliff wins (exact heights); {probes} wall probes hit; {halfEdges} half-length edges");
                    Assert.True(linkedCorners > 20 && probes > 50 && halfEdges > 300); // not vacuous at any cut (cut 2 shows only floors 1-2)
                }
        }

        /// The mesh's rule at an unprotected corner, restated (round 11 review): the floors meeting there, grouped by walk
        /// links from `f`; if two floors of that group cannot be walked between, every floor of it keeps its exact height.
        private static bool CliffWins(int cut, WalkCell f, int x, int z)
        {
            var at = Grid.Columns.Where(c => BrickScaleMesh.Corners(c).Contains((x, z)))
                         .SelectMany(c => Grid.CellsIn(c).Where(cell => BrickWalkPicking.IsShown(cell, cut))).ToList();
            var group = new List<WalkCell> { f };
            for (int i = 0; i < group.Count; i++)
                foreach (var o in at)
                    if (!group.Contains(o) && Grid.Classify(group[i], o).IsWalk) group.Add(o);
            return group.Any(a => group.Any(b => !a.Equals(b) && !Grid.Classify(a, b).IsWalk));
        }

        /// Probe heights at an edge's middle where column a is solid and column b is air: a's runs minus b's runs, each
        /// run from its bottom to its drawn top (the mean of its two corner heights), probed at a quarter, half and three
        /// quarters of every such interval taller than a tenth of a cube.
        private static IEnumerable<double> SolidOnlyOnOneSide(BrickScaleMesh mesh, BrickChunk a, BrickChunk b, (int x, int z) p, (int x, int z) q)
        {
            List<(double lo, double hi)> Mid(BrickChunk column)
            {
                var atP = mesh.RunsAt(column, p.x, p.z);
                var atQ = mesh.RunsAt(column, q.x, q.z);
                return atP.Select((r, i) => (r.bottom, 0.5 * (r.top + atQ[i].top))).ToList();
            }
            var pieces = Mid(a);
            foreach (var (c, d) in Mid(b))
            {
                var next = new List<(double, double)>();
                foreach (var (lo, hi) in pieces)
                {
                    if (d <= lo || c >= hi) { next.Add((lo, hi)); continue; }
                    if (c > lo) next.Add((lo, c));
                    if (d < hi) next.Add((d, hi));
                }
                pieces = next;
            }
            foreach (var (lo, hi) in pieces)
                if (hi - lo > 0.1)
                    foreach (double f in new[] { 0.25, 0.5, 0.75 }) yield return lo + (hi - lo) * f;
        }

        /// Round 11 review (Codex, blocking): on the hillside [-2,1] f4's top rises towards its floor-5 neighbour, past the
        /// roof of its floor's parent cube (y 0-4). Pinned point (-2.9, 3): the drawn ground there is in the cube above, the
        /// piece of the top there belongs to that cube, and the cube the pointer lights there is that cube.
        [Fact]
        public void Cubes_ASlopeRisingPastItsFloorsCube_LiesInTheCubeAbove_WhichIsTheCubeThePointerLights()
        {
            var mesh = Mesh(BrickScale.Parent);
            var cell = C(-2, 1, 4);
            Assert.Equal(0, BrickScaleMesh.TierOf(BrickScale.Parent, cell.Floor));
            var h = mesh.TopHeightAt(cell, -2.9, 3);
            Assert.True(h.HasValue && h.Value > 4.2 && h.Value < 4.35, $"drawn height at (-2.9, 3): {h}");
            int tri = mesh.PickTriangle(-2.9, 10, 3, 0, -1, 0, out double t);
            Assert.True(tri >= 0);
            var hit = mesh.Triangles[tri];
            Assert.Equal(cell, hit.Cell);
            Assert.Equal(10 - h.Value, t, 9);
            Assert.Equal(1, hit.Cube.Tier);
            Assert.Equal(1, BrickScaleMesh.TierAt(BrickScale.Parent, h.Value));
            // Flat floors keep their own cube: the ground at a tier plane is the roof of the tier below.
            Assert.Equal(0, BrickScaleMesh.TierAt(BrickScale.Parent, 4.0));
            Assert.Equal(0, BrickScaleMesh.TierAt(BrickScale.Parent, 4.0 + 5e-5));
            Assert.Equal(1, BrickScaleMesh.TierAt(BrickScale.Parent, 5.0));
            Assert.Equal(0, BrickScaleMesh.TierAt(BrickScale.Grandparent, 5.0));
            foreach (var floor in Grid.Floors)
                foreach (var scale in Coarse)
                    Assert.Equal(BrickScaleMesh.TierOf(scale, floor), BrickScaleMesh.TierAt(scale, floor));
            // How many tops reach past their floor's cube, and so lie partly in the cube above (or below).
            foreach (var scale in Coarse)
            {
                var m = Mesh(scale);
                int crossing = m.Triangles.Count(x => x.Role == TerrainFaceRole.Top && x.Cell.HasValue && x.Cube.Tier != BrickScaleMesh.TierOf(scale, x.Cell.Value.Floor));
                _output.WriteLine($"{scale}: {crossing} top pieces lie in a cube other than their floor's own");
            }
        }

        /// Round 11 review (both reviewers): pre-review, three floors meeting at a corner joined only through the middle
        /// one (a ramp beside a drop: 3 - 2 - 1) all took the mean there, pinching the unwalkable drop between the outer
        /// two to nothing at that corner (4 corners on this board). A cliff wins over a slope: two floors you cannot walk
        /// between never meet at one height, at any corner, scale or cut.
        [Fact]
        public void Cliffs_TwoFloorsYouCannotWalkBetweenNeverMeetAtOneHeight_AtAnyCorner_EvenBesideARamp()
        {
            foreach (var scale in Coarse)
                foreach (int cut in new[] { BrickWalkPicking.NoCut, 4, 2 })
                {
                    var mesh = Mesh(scale, cut);
                    var shown = Grid.Cells.Where(c => BrickWalkPicking.IsShown(c, cut)).ToList();
                    int pairs = 0;
                    double least = double.MaxValue;
                    foreach (var a in shown)
                        foreach (var b in shown)
                        {
                            if (a.Column == b.Column || a.Floor >= b.Floor || !BrickChunkLayout.Neighbours(a.Column).Contains(b.Column)) continue;
                            if (Grid.Classify(a, b).IsWalk) continue;
                            foreach (var corner in BrickScaleMesh.Corners(a.Column).Intersect(BrickScaleMesh.Corners(b.Column)))
                            {
                                double gap = mesh.CornerHeightOf(b, corner.x, corner.z) - mesh.CornerHeightOf(a, corner.x, corner.z);
                                Assert.True(gap > 0.4, $"{scale} cut {cut}: {a} and {b} cannot be walked between, yet at ({corner.x},{corner.z}) they are {gap} apart");
                                least = Math.Min(least, gap);
                                pairs++;
                            }
                        }
                    _output.WriteLine($"{scale} cut {cut}: {pairs} corners shared by two floors you cannot walk between" + (pairs > 0 ? $"; the least drop kept there {least:0.###}" : ""));
                    if (cut == BrickWalkPicking.NoCut) Assert.True(pairs > 20); // not vacuous (a cut at 2 shows only floors 1-2, all linked)
                }
            // The four corners pinched pre-review keep the whole drop.
            var parent = Mesh(BrickScale.Parent);
            foreach (var (x, z, low, high) in new[] { (3, 2, C(1, 1, 1), C(0, 1, 3)), (4, 2, C(1, 1, 1), C(2, 0, 3)), (-5, 8, C(-3, 3, 5), C(-3, 4, 7)), (-3, 8, C(-2, 4, 3), C(-3, 3, 5)) })
                Assert.Equal(high.Floor - low.Floor, parent.CornerHeightOf(high, x, z) - parent.CornerHeightOf(low, x, z), 12);
        }

        [Fact]
        public void NoHoles_EveryRayFromAboveThatComesDownOverTheBoardMeetsAFrontFace_AtBothScalesAndCuts()
        {
            var rng = new Random(11);
            foreach (var scale in Coarse)
                foreach (int cut in new[] { BrickWalkPicking.NoCut, 3, 2 })
                {
                    var mesh = Mesh(scale, cut);
                    for (int k = 0; k < 4000; k++)
                    {
                        // A target strictly inside the board's footprint, and a direction from above at 30-90 degrees.
                        double tx = -7.5 + rng.NextDouble() * 29.0, tz = -7.5 + rng.NextDouble() * 22.0;
                        if (!Grid.IsColumn(BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(tx), (int)Math.Floor(tz))))) continue;
                        double el = (30 + rng.NextDouble() * 60) * Math.PI / 180, az = rng.NextDouble() * 2 * Math.PI;
                        double dx = Math.Cos(el) * Math.Cos(az), dy = -Math.Sin(el), dz = Math.Cos(el) * Math.Sin(az);
                        double ox = tx - dx * 40, oy = -dy * 40, oz = tz - dz * 40;
                        int tri = mesh.PickTriangle(ox, oy, oz, dx, dy, dz, out double t);
                        Assert.True(tri >= 0, $"{scale} cut {cut}: a ray down to ({tx:0.000}, 0, {tz:0.000}) went through the terrain");
                    }
                }
        }

        // ------------------------------------------------------------------ derived, scale-specific, with a level of detail

        [Fact]
        public void Mesh_IsDerivedFromTheFineCubes_Deterministic_OneMeshPerCube_AndTheGrandparentHasLessDetail()
        {
            var cubes = Grid.Terrain.SortedCubes();
            var parent = BrickScaleMesh.Build(Grid, BrickScale.Parent, BrickWalkPicking.NoCut);
            var again = BrickScaleMesh.Build(Grid, BrickScale.Parent, BrickWalkPicking.NoCut);
            Assert.Equal(parent.Triangles.Count, again.Triangles.Count);
            for (int i = 0; i < parent.Triangles.Count; i++)
                Assert.Equal(parent.Triangles[i], again.Triangles[i]);
            Assert.Equal(cubes, Grid.Terrain.SortedCubes());
            var grand = Mesh(BrickScale.Grandparent);
            // Every triangle belongs to the cube of the column it comes from, at that scale.
            foreach (var mesh in new[] { parent, grand })
                foreach (var pair in mesh.ByCube)
                    Assert.All(pair.Value, i =>
                    {
                        var t = mesh.Triangles[i];
                        var owner = BrickScales.CellOf(t.Column, mesh.Scale);
                        Assert.Equal((owner.Column, owner.Row, (int)mesh.Scale + 1), (pair.Key.Column, pair.Key.Row, pair.Key.Level));
                    });
            // Round 11 review (Codex): and within that cube's height. Every face, tops included, lies inside its cube's tier
            // (a slope rising past its floor's cube is cut at the tier plane and the part above goes to the cube above).
            foreach (var scale in Coarse)
                foreach (int cut in new[] { BrickWalkPicking.NoCut, 4, 2 })
                {
                    var mesh = Mesh(scale, cut);
                    foreach (var t in mesh.Triangles)
                    {
                        double lo = Math.Min(t.AY, Math.Min(t.BY, t.CY)), hi = Math.Max(t.AY, Math.Max(t.BY, t.CY));
                        Assert.True(lo >= t.Cube.Tier * mesh.CubeSize - 1e-9 && hi <= (t.Cube.Tier + 1) * mesh.CubeSize + 1e-9,
                            $"{scale} cut {cut}: a {t.Role} of {t.Column} spans y {lo}..{hi}, outside its cube's tier {t.Cube.Tier}");
                    }
                }
            // Parent: every shown floor keeps its own top (no merging). Grandparent: merged tops, fewer triangles.
            Assert.Empty(parent.MergedGroups);
            Assert.NotEmpty(grand.MergedGroups);
            var p = parent.RoleCounts;
            var g = grand.RoleCounts;
            _output.WriteLine($"parent: {parent.Triangles.Count} triangles in {parent.ByCube.Count} cubes (top {p.top}, cap {p.cap}, wall {p.wall}, underside {p.underside}); " +
                              $"grandparent: {grand.Triangles.Count} in {grand.ByCube.Count} cubes (top {g.top}, cap {g.cap}, wall {g.wall}, underside {g.underside}); " +
                              $"{grand.MergedGroups.Count} merged tops covering {grand.MergedGroups.Sum(m => m.Count)} floors; fine cubes: {cubes.Count} x 12 = {cubes.Count * 12}");
            Assert.True(g.top < p.top);
            Assert.True(grand.ByCube.Count < parent.ByCube.Count);
            Assert.True(parent.Triangles.Count < cubes.Count * 12 / 4);
        }

        [Fact]
        public void LevelOfDetail_TheGrandparentsMergedTopsStayInsideOneParentFootprint_CoverTheirFloorsExactly_AndNeverTouchTheBridge()
        {
            var grand = Mesh(BrickScale.Grandparent);
            var parents = new BrickScaleLevel(Grid, BrickScale.Parent);
            foreach (var group in grand.MergedGroups)
            {
                Assert.True(group.Count >= 2);
                Assert.Single(group.Select(c => parents.CellOf(c.Column)).Distinct());
                Assert.DoesNotContain(group, c => c.Column == Bridge);
                foreach (var a in group)
                    foreach (var b in group)
                        if (BrickChunkLayout.Neighbours(a.Column).Contains(b.Column)) Assert.True(Grid.Classify(a, b).IsWalk);
                // The merged top covers exactly the members' squares (4 each), no gaps or overlaps.
                var tops = grand.TopTrianglesOf(group[0]).Select(i => grand.Triangles[i]).ToList();
                Assert.Equal(4.0 * group.Count, tops.Sum(PlanArea), 9);
                Assert.All(group, m => Assert.Equal(tops.Count, grand.TopTrianglesOf(m).Count));
            }
            // Round 11, first review pass: each ear clipped is the one with the widest smallest angle, so a sloped union is
            // drawn with fewer long slivers (reported, not a pass mark: an outline with straight runs of corners needs some).
            double Smallest(TerrainTriangle t)
            {
                var p = new[] { (t.AX, t.AZ), (t.BX, t.BZ), (t.CX, t.CZ) };
                double min = 180;
                for (int k = 0; k < 3; k++)
                {
                    var (ox, oz) = p[k];
                    var (ux, uz) = (p[(k + 1) % 3].Item1 - ox, p[(k + 1) % 3].Item2 - oz);
                    var (vx, vz) = (p[(k + 2) % 3].Item1 - ox, p[(k + 2) % 3].Item2 - oz);
                    double cos = (ux * vx + uz * vz) / Math.Sqrt((ux * ux + uz * uz) * (vx * vx + vz * vz));
                    min = Math.Min(min, Math.Acos(Math.Max(-1, Math.Min(1, cos))) * 180 / Math.PI);
                }
                return min;
            }
            var mergedTris = grand.Triangles.Where(t => t.Merge >= 0).ToList();
            var angles = mergedTris.Select(Smallest).OrderBy(a => a).ToList();
            _output.WriteLine($"{mergedTris.Count} triangles in {grand.MergedGroups.Count} merged tops; their smallest corner angles (in plan): " +
                              $"least {angles[0]:0.0} degrees, median {angles[angles.Count / 2]:0.0}, under 15 degrees: {angles.Count(a => a < 15)}");
            Assert.All(angles, a => Assert.True(a > 1));
            // A floor drawn on its own covers its square exactly, at both scales.
            foreach (var scale in Coarse)
            {
                var mesh = Mesh(scale);
                foreach (var cell in Grid.Cells)
                {
                    var tops = mesh.TopTrianglesOf(cell).Select(i => mesh.Triangles[i]).ToList();
                    if (tops.Any(t => t.Merge >= 0)) continue;
                    Assert.Equal(4.0, tops.Sum(PlanArea), 9);
                }
            }
        }

        [Fact]
        public void EarClip_TriangulatesEveryUnionOfAParentsFourStaggeredSquares_WithItsWholeArea()
        {
            // The parent footprint's squares: A and B in the lower row, C and D one cube right in the upper row.
            var squares = new[] { (0, 0), (2, 0), (1, 2), (3, 2) };
            var subsets = new[] { new[] { 0, 1 }, new[] { 2, 3 }, new[] { 0, 2 }, new[] { 1, 2 }, new[] { 1, 3 }, new[] { 0, 1, 2 }, new[] { 0, 1, 3 },
                                  new[] { 0, 2, 3 }, new[] { 1, 2, 3 }, new[] { 0, 1, 2, 3 } };
            foreach (var subset in subsets)
            {
                var loop = UnionLoop(subset.Select(i => squares[i]).ToList());
                var tris = BrickScaleMesh.EarClip(loop);
                double area = tris.Sum(t => Math.Abs((loop[t.b].x - loop[t.a].x) * (loop[t.c].z - loop[t.a].z) - (loop[t.b].z - loop[t.a].z) * (loop[t.c].x - loop[t.a].x)) / 2.0);
                Assert.Equal(4.0 * subset.Length, area, 9);
                Assert.Equal(loop.Count - 2, tris.Count);
            }
        }

        private static List<(int x, int z)> UnionLoop(List<(int x, int z)> origins)
        {
            var next = new Dictionary<(int, int), (int, int)>();
            var edges = new List<((int, int) a, (int, int) b)>();
            foreach (var (ox, oz) in origins)
            {
                var c = new[] { (ox, oz), (ox + 1, oz), (ox + 2, oz), (ox + 2, oz + 2), (ox + 1, oz + 2), (ox, oz + 2) };
                for (int i = 0; i < 6; i++) edges.Add((c[i], c[(i + 1) % 6]));
            }
            var set = new HashSet<((int, int), (int, int))>(edges);
            foreach (var (a, b) in edges)
                if (!set.Contains((b, a))) next[a] = b;
            var loop = new List<(int, int)>();
            var start = next.Keys.First();
            var at = start;
            do { loop.Add(at); at = next[at]; } while (!at.Equals(start));
            return loop;
        }

        // ------------------------------------------------------------------ picking what is drawn

        private static (double ox, double oy, double oz, double dx, double dy, double dz) CameraRay(
            (double x, double y, double z, double pitch) eye, double sx, double sy, int w = 1280, int h = 720)
        {
            double t = Math.Tan(Math.PI / 6), a = Math.PI * eye.pitch / 180;
            double cx = (2 * sx / w - 1) * t * w / h, cy = (2 * sy / h - 1) * t;
            double dx = cx, dy = cy * Math.Cos(a) - Math.Sin(a), dz = cy * Math.Sin(a) + Math.Cos(a);
            double n = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return (eye.x, eye.y, eye.z, dx / n, dy / n, dz / n);
        }

        private static readonly Dictionary<BrickScale, (double x, double y, double z, double pitch)> Poses =
            new Dictionary<BrickScale, (double, double, double, double)>
            {
                { BrickScale.Parent, (3.5, 17.0, -3.467, 60.0) },
                { BrickScale.Grandparent, (3.5, 30.333, -7.733, 80.0) },
            };

        /// An independent picker: no code shared with BrickScaleMesh.Pick. Every triangle by its plane and an inside test
        /// (not Moller-Trumbore), front faces only, the nearest wins; a floor's top names its floor (a merged top, the
        /// member whose column is under the point); anything else names nothing.
        private static WalkCell? BruteForce(BrickScaleMesh mesh, (double ox, double oy, double oz, double dx, double dy, double dz) r, out double best)
        {
            best = double.PositiveInfinity;
            int hit = -1;
            for (int i = 0; i < mesh.Triangles.Count; i++)
            {
                var t = mesh.Triangles[i];
                var (nx, ny, nz) = t.Normal;
                double den = nx * r.dx + ny * r.dy + nz * r.dz;
                if (den >= 0) continue;
                double s = (nx * (t.AX - r.ox) + ny * (t.AY - r.oy) + nz * (t.AZ - r.oz)) / den;
                if (s <= 1e-9 || s >= best) continue;
                double px = r.ox + r.dx * s, py = r.oy + r.dy * s, pz = r.oz + r.dz * s;
                bool Same(double ax, double ay, double az, double bx, double by, double bz)
                {
                    double ux = bx - ax, uy = by - ay, uz = bz - az, vx = px - ax, vy = py - ay, vz = pz - az;
                    double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
                    return cx * nx + cy * ny + cz * nz >= -1e-9;
                }
                if (Same(t.AX, t.AY, t.AZ, t.BX, t.BY, t.BZ) && Same(t.BX, t.BY, t.BZ, t.CX, t.CY, t.CZ) && Same(t.CX, t.CY, t.CZ, t.AX, t.AY, t.AZ))
                {
                    best = s;
                    hit = i;
                }
            }
            if (hit < 0) return null;
            var tri = mesh.Triangles[hit];
            if (tri.Role != TerrainFaceRole.Top) return null;
            if (tri.Cell.HasValue) return tri.Cell;
            double hx = r.ox + r.dx * best, hz = r.oz + r.dz * best;
            var column = BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(hx), (int)Math.Floor(hz)));
            return mesh.MergedGroups[tri.Merge].Where(m => m.Column == column).Cast<WalkCell?>().FirstOrDefault();
        }

        [Fact]
        public void Picking_EveryPixelAgreesWithAnIndependentCastAgainstTheDrawnTriangles_AtBothScalesAndThreeCuts()
        {
            int rays = 0, cells = 0, merged = 0;
            foreach (var scale in Coarse)
                foreach (int cut in new[] { BrickWalkPicking.NoCut, 3, 2 })
                {
                    var mesh = Mesh(scale, cut);
                    for (int sy = 5; sy < 720; sy += 14)
                        for (int sx = 5; sx < 1280; sx += 14)
                        {
                            var r = CameraRay(Poses[scale], sx + 0.5, sy + 0.5);
                            var want = BruteForce(mesh, r, out _);
                            var got = mesh.Pick(r.ox, r.oy, r.oz, r.dx, r.dy, r.dz, out _, out _, out _, out _);
                            Assert.True(Nullable.Equals(want, got), $"{scale} cut {cut} pixel ({sx},{sy}): picker {got}, independent cast {want}");
                            rays++;
                            if (got.HasValue)
                            {
                                cells++;
                                if (mesh.TopTrianglesOf(got.Value).Any(i => mesh.Triangles[i].Merge >= 0)) merged++;
                            }
                        }
                }
            _output.WriteLine($"{rays} rays: {cells} on a floor ({merged} on a merged top)");
            Assert.True(cells > rays / 4 && merged > 0);
        }

        [Fact]
        public void Picking_EveryVisiblePointOfTheDrawnDeckAndOfTheCutTunnelFloorPicksIt_AtBothScales_AimedFromTheGeometry()
        {
            foreach (var scale in Coarse)
            {
                var eye = Poses[scale];
                foreach (var (target, cut) in new[] { (Deck, BrickWalkPicking.NoCut), (TunnelCell, 2) })
                {
                    var mesh = Mesh(scale, cut);
                    var o = BrickChunkLayout.OriginOf(target.Column);
                    int visible = 0;
                    for (int i = 0; i < 4; i++)
                        for (int j = 0; j < 4; j++)
                        {
                            double x = o.X + 0.25 + 0.5 * i, z = o.Z + 0.25 + 0.5 * j;
                            double h = mesh.TopHeightAt(target, x, z).Value;
                            double vx = x - eye.x, vy = h - eye.y, vz = z - eye.z, n = Math.Sqrt(vx * vx + vy * vy + vz * vz);
                            var r = (eye.x, eye.y, eye.z, vx / n, vy / n, vz / n);
                            BruteForce(mesh, r, out double near);
                            if (near < n - 1e-6) continue; // something drawn stands in front of it
                            visible++;
                            var got = mesh.Pick(r.Item1, r.Item2, r.Item3, r.Item4, r.Item5, r.Item6, out double px, out double py, out double pz, out _);
                            Assert.Equal(target, got);
                            Assert.True(Math.Abs(px - x) < 1e-6 && Math.Abs(py - h) < 1e-6 && Math.Abs(pz - z) < 1e-6);
                        }
                    _output.WriteLine($"{scale}, {target}, cut {(cut == BrickWalkPicking.NoCut ? "off" : cut.ToString())}: {visible} of 16 points visible, all picked");
                    Assert.True(visible >= 8, $"{scale} {target}: only {visible} visible");
                }
            }
        }

        // ------------------------------------------------------------------ the cutaway against the meshes

        [Fact]
        public void Cutaway_SlicesTheMeshes_FloorsAboveTheCutAreGone_TheSliceIsACap_AndTheTunnelFloorShowsUnderTheBridge()
        {
            foreach (var scale in Coarse)
                foreach (int cut in new[] { 4, 3, 2 })
                {
                    var mesh = Mesh(scale, cut);
                    Assert.All(mesh.Triangles, t => Assert.True(new[] { t.AY, t.BY, t.CY }.All(y => y <= cut + 1e-9), $"{t.Role} above the cut {cut}"));
                    Assert.All(mesh.Triangles.Where(t => t.Role == TerrainFaceRole.Top), t => Assert.True(t.Cell.HasValue || t.Merge >= 0));
                    Assert.Empty(mesh.TopTrianglesOf(Deck));
                    Assert.NotEmpty(mesh.TopTrianglesOf(TunnelCell));
                    Assert.Contains(mesh.Triangles, t => t.Role == TerrainFaceRole.Cap && Math.Abs(t.AY - cut) < 1e-9);
                    foreach (var cell in Grid.Cells)
                        Assert.Equal(BrickWalkPicking.IsShown(cell, cut), mesh.TopTrianglesOf(cell).Count > 0);
                }
        }

        // ------------------------------------------------------------------ the hexagons laid on the surface

        [Fact]
        public void Drape_EveryPieceLiesOnItsFloorsDrawnTop_AndOverTheBridgeTheParentHexagonIsDrawnOnTheDeckAndOnTheRoad()
        {
            foreach (var scale in Coarse)
                foreach (int cut in new[] { BrickWalkPicking.NoCut, 2 })
                {
                    var mesh = Mesh(scale, cut);
                    var level = new BrickScaleLevel(Grid, scale);
                    var below = new BrickScaleLevel(Grid, scale == BrickScale.Parent ? BrickScale.Fine : BrickScale.Parent);
                    foreach (var glyphs in new[] { level, below })
                    {
                        var pieces = mesh.Drape(glyphs);
                        Assert.NotEmpty(pieces);
                        foreach (var s in pieces)
                        {
                            Assert.True(BrickWalkPicking.IsShown(s.Cell, cut));
                            foreach (var (x, y, z) in new[] { (s.AX, s.AY, s.AZ), (s.BX, s.BY, s.BZ), ((s.AX + s.BX) / 2, (s.AY + s.BY) / 2, (s.AZ + s.BZ) / 2) })
                            {
                                var h = mesh.TopHeightAt(s.Cell, x, z);
                                Assert.True(h.HasValue && Math.Abs(h.Value - y) < 1e-6, $"{scale} cut {cut}: a piece of {s.Cell} at ({x}, {y}, {z}) is not on its top ({h})");
                            }
                            Assert.True(s.NY > 0);
                        }
                    }
                    var parentPieces = mesh.Drape(new BrickScaleLevel(Grid, BrickScale.Parent)).Where(s => s.Cell.Column == Bridge).ToList();
                    if (cut == BrickWalkPicking.NoCut)
                    {
                        Assert.Contains(parentPieces, s => s.Cell == Deck && Math.Abs(s.AY - 5) < 1e-9);
                        Assert.Contains(parentPieces, s => s.Cell == TunnelCell && Math.Abs(s.AY - 1) < 1e-9);
                    }
                    else
                    {
                        Assert.NotEmpty(parentPieces);
                        Assert.All(parentPieces, s => Assert.Equal(TunnelCell, s.Cell));
                    }
                }
        }
    }
}
