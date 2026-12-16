using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 30 (the owner's answer: "the chunk whose cubes the ray hits ... the hex are mostly like a visual aid"): the pick, at
    /// the places where it differs from the drawn hexagon, over and under the bridge, through the cutaway, and on empty rays; and
    /// real orders from x32 and x64 hexes (round 29 had none above x16). Pure C#, the Editor closed.
    public class VoxelRound30Tests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(() => new VoxelPlanet());
        private static VoxelPlanet P => Shared.Value;
        private readonly ITestOutputHelper _out;
        public VoxelRound30Tests(ITestOutputHelper output) { _out = output; }

        private static VoxelCellId Start => VoxelPlanet.FromBoard(new WalkCell(new BrickChunk(1, 0), 2)); // round 24's MarkerStart

        /// The ray straight onto view v's floor faces at (a, b) (cube units of level k), from well above the floor.
        private static bool PickAt(int k, VoxelView v, double a, double b, int floor, Func<int, int, int, bool> solid, out VoxelPickResult pick)
        {
            double s = VoxelPlanet.CubeEdge(k);
            VoxelViews.PointFromView(v, a * s, b * s, (floor + 30) * s, out double ox, out double oy, out double oz);
            VoxelViews.Up(v, out int ux, out int uy, out int uz);
            pick = VoxelPickResult.Miss;
            if (!VoxelPlanet.Raycast(k, ox, oy, oz, -ux, -uy, -uz, solid, out var hit, out double wx, out double wy, out double wz)) return false;
            pick = VoxelPick.Resolve(P, k, hit, wx, wy, wz);
            return true;
        }

        [Fact]
        public void The_pick_is_the_struck_cubes_chunk_on_both_sides_of_every_slanted_hexagon_edge_at_x1_x2_x4_top_and_side()
        {
            // For each sampled flat hex A: every slanted edge of its DRAWN hexagon, near its tip (t = 0.15) and near its side corner
            // (t = 0.85), a point just inside and just outside the edge. Half of these are contested (the drawn hexagon and the
            // struck cube's footprint disagree). The pick must always be the struck cube's chunk; the guide always the drawn hexagon.
            var rng = new Random(3030);
            int points = 0, contested = 0, owner = 0, guideContains = 0, hexes = 0;
            var perCase = new List<string>();
            foreach (var (k, v) in new[] { (0, VoxelView.Top), (0, VoxelView.XPlus), (0, VoxelView.ZMinus), (1, VoxelView.Top), (2, VoxelView.Top), (1, VoxelView.XMinus) })
            {
                int caseHexes = 0, caseContested = 0, tries = 0;
                int span = Math.Max(6, 54 >> k);
                while (caseHexes < 25 && tries++ < 40000)
                {
                    int c = rng.Next(-span, span), r = rng.Next(-span, span);
                    var floors = P.FloorsOf(k, v, c, r);
                    if (floors.Length != 1) continue;
                    var A = new VoxelCellId(k, v, c, r, floors[0]);
                    if (k == 0 && P.IsBoardCell(A)) continue;
                    // A flat neighbourhood: every neighbour at the same floor (so the ray meets the floor plane, not a step's side).
                    bool flat = VoxelViews.Neighbours(c, r).All(n => P.FloorsOf(k, v, n.Column, n.Row).SequenceEqual(new[] { A.Floor }));
                    // coarse footprints may hold columns of different heights: require every column of A and its neighbours at the floor
                    if (flat && k > 0)
                        foreach (var (fc, fr) in new[] { (c, r) }.Concat(VoxelViews.Neighbours(c, r).Select(n => (n.Column, n.Row))))
                            for (int i = 0; i < 4 && flat; i++)
                            {
                                VoxelViews.FootprintCube(fc, fr, i, out int fa, out int fb);
                                if (P.ColumnTop(k, v, fa, fb, A.Floor - 5, A.Floor - 1) != A.Floor - 1) flat = false;
                            }
                    if (!flat) continue;
                    caseHexes++;
                    VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
                    for (int e = 0; e < 6; e++)
                    {
                        int e2 = (e + 1) % 6;
                        double x1 = VoxelViews.HexCornerA[e], y1 = VoxelViews.HexCornerB[e], x2 = VoxelViews.HexCornerA[e2], y2 = VoxelViews.HexCornerB[e2];
                        if (x1 == x2) continue; // the two vertical edges are on the footprint's own boundary: not slanted
                        double ex = x2 - x1, ey = y2 - y1, len = Math.Sqrt(ex * ex + ey * ey);
                        double inx = ey / len, iny = -ex / len; // the corners run clockwise: inside is to the right of each edge
                        foreach (double t in new[] { 0.15, 0.85 })
                            foreach (double side in new[] { +0.06, -0.06 })
                            {
                                double a = ac + x1 + ex * t + inx * side, b = bc + y1 + ey * t + iny * side;
                                Assert.True(PickAt(k, v, a, b, A.Floor, (x, y, z) => P.Solid(k, x, y, z), out var pick), $"{A} edge {e} t {t} side {side}: the ray met nothing");
                                points++;
                                // the struck cube is the one under the point, entered by view v's floor face
                                VoxelViews.Up(v, out int ux, out int uy, out int uz);
                                Assert.True(pick.NX == ux && pick.NY == uy && pick.NZ == uz, $"{A}: hit face {pick.FaceName}");
                                VoxelViews.ToView(v, pick.X, pick.Y, pick.Z, out int ha, out int hb, out int hu);
                                Assert.Equal((int)Math.Floor(a), ha);
                                Assert.Equal((int)Math.Floor(b), hb);
                                Assert.Equal(A.Floor - 1, hu);
                                // RULE (b): the chunk is the hex whose footprint holds that cube, on that face; its cubes include the struck one
                                VoxelViews.ColumnOf(ha, hb, out int oc, out int or);
                                var expected = new VoxelCellId(k, v, oc, or, A.Floor);
                                if (pick.Chunk == expected && P.ChunkCubes(expected).Contains((pick.X, pick.Y, pick.Z))) owner++;
                                // The guide is the drawn hexagon around the point (decoration), whatever the chunk is.
                                if (pick.GuideView == v && VoxelViews.HexMargin(pick.GuideColumn, pick.GuideRow, a, b) > 0) guideContains++;
                                if (!pick.GuideAgrees) { contested++; caseContested++; }
                            }
                    }
                }
                hexes += caseHexes;
                perCase.Add($"level {k} {v}: {caseHexes} flat hexes, {caseContested} contested points");
                Assert.True(caseHexes >= 10, $"level {k} {v}: only {caseHexes} flat hexes found");
            }
            _out.WriteLine($"{hexes} hexes, {points} points on both sides of the slanted edges: pick = the struck cube's chunk {owner}, guide = the drawn hexagon around the point {guideContains}, contested {contested}");
            foreach (var line in perCase) _out.WriteLine(line);
            Assert.Equal(points, owner);
            Assert.Equal(points, guideContains);
            // Exactly half are contested by construction: near each tip, inside the hexagon but over the next row's cube; near each
            // side corner, outside the hexagon but over this footprint's own cube.
            Assert.Equal(points / 2, contested);
        }

        [Fact]
        public void The_pick_is_the_first_occupied_cube_along_the_ray_over_the_board_checked_against_a_brute_force_march()
        {
            // 600 rays slanting down over round 24's board (bridge, road, mesas, the tunnel's roof): the picked cube and face must be
            // the first solid cube a fine march along the ray enters, and the chunk the hex standing on that face (or, on a side face,
            // the cube's owner).
            var rng = new Random(30030);
            int rays = 0, hits = 0, sameCube = 0, topFace = 0, topOk = 0, sideFace = 0, sideOk = 0;
            for (int i = 0; i < 600; i++)
            {
                double ox = -22 + 40 * rng.NextDouble(), oz = -22 + 40 * rng.NextDouble(), oy = VoxelPlanet.BoardBaseY + 14 + 6 * rng.NextDouble();
                double el = (25 + 55 * rng.NextDouble()) * Math.PI / 180, az = 2 * Math.PI * rng.NextDouble();
                double dx = Math.Cos(el) * Math.Cos(az), dy = -Math.Sin(el), dz = Math.Cos(el) * Math.Sin(az);
                rays++;
                bool got = VoxelPlanet.Raycast(0, ox, oy, oz, dx, dy, dz, (x, y, z) => P.Solid(0, x, y, z), out var hit, out double wx, out double wy, out double wz);
                // brute force: the first cube a 2 mm march enters that is solid
                (int x, int y, int z)? first = null;
                (int x, int y, int z) prev = ((int)Math.Floor(ox), (int)Math.Floor(oy), (int)Math.Floor(oz));
                int nx = 0, ny = 0, nz = 0;
                for (double t = 0; t < 120 && !first.HasValue; t += 0.002)
                {
                    var q = ((int)Math.Floor(ox + dx * t), (int)Math.Floor(oy + dy * t), (int)Math.Floor(oz + dz * t));
                    if (q == prev) continue;
                    if (P.Solid(0, q.Item1, q.Item2, q.Item3))
                    {
                        first = q;
                        nx = q.Item1 != prev.x ? (q.Item1 > prev.x ? -1 : 1) : 0;
                        ny = q.Item2 != prev.y ? (q.Item2 > prev.y ? -1 : 1) : 0;
                        nz = q.Item3 != prev.z ? (q.Item3 > prev.z ? -1 : 1) : 0;
                    }
                    prev = q;
                }
                Assert.Equal(first.HasValue, got);
                if (!got) continue;
                hits++;
                var pick = VoxelPick.Resolve(P, 0, hit, wx, wy, wz);
                if (first.Value == (pick.X, pick.Y, pick.Z) && (Math.Abs(nx) + Math.Abs(ny) + Math.Abs(nz) != 1 || (nx == pick.NX && ny == pick.NY && nz == pick.NZ))) sameCube++;
                if (pick.NY == 1)
                {
                    topFace++;
                    VoxelViews.ColumnOf(pick.X, pick.Z, out int c, out int r);
                    var standing = new VoxelCellId(0, VoxelView.Top, c, r, pick.Y + 1);
                    if (P.IsCell(standing) ? pick.Chunk == standing : pick.Chunk == P.CellOfCube(0, pick.X, pick.Y, pick.Z)) topOk++;
                }
                else
                {
                    sideFace++;
                    if (pick.Chunk == P.CellOfCube(0, pick.X, pick.Y, pick.Z)) sideOk++;
                }
            }
            _out.WriteLine($"{rays} rays over the board: {hits} hit; first cube (and entry face) = the march's {sameCube}; top faces {topFace} (chunk = the hex standing on it {topOk}); side faces {sideFace} (chunk = the cube's owner {sideOk})");
            Assert.True(hits >= 500, $"{hits} hits");
            Assert.Equal(hits, sameCube);
            Assert.Equal(topFace, topOk);
            Assert.Equal(sideFace, sideOk);
            Assert.True(sideFace > 0, "no ray met a side face: the overhang/side case was not exercised");
        }

        [Fact]
        public void The_bridge_deck_is_picked_over_the_road_and_the_cutaway_picks_the_road_under_it_and_an_empty_ray_is_a_miss()
        {
            VoxelPlanet.PlanetColumnOf(new BrickChunk(1, 2), out int c, out int r);
            var deck = new VoxelCellId(0, VoxelView.Top, c, r, VoxelPlanet.BoardBaseY + 5);
            var road = new VoxelCellId(0, VoxelView.Top, c, r, VoxelPlanet.BoardBaseY + 1);
            Assert.True(P.IsCell(deck) && P.IsCell(road));
            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
            // over: the ray meets the deck first (the road's column, the upper surface)
            Assert.True(PickAt(0, VoxelView.Top, ac + 0.3, bc - 0.2, deck.Floor, (x, y, z) => P.Solid(0, x, y, z), out var over));
            Assert.Equal(deck, over.Chunk);
            Assert.Equal(deck.Floor - 1, over.Y);
            // the cutaway hides the board's cubes from height 3 up (the demo's C): the same ray passes the deck's place, meets the road
            int cut = VoxelPlanet.BoardBaseY + 3;
            Func<int, int, int, bool> cutSolid = (x, y, z) => !(y >= cut && Math.Abs(x) <= 40 && Math.Abs(z) <= 40) && P.Solid(0, x, y, z);
            Assert.True(PickAt(0, VoxelView.Top, ac + 0.3, bc - 0.2, deck.Floor, cutSolid, out var under));
            Assert.Equal(road, under.Chunk);
            Assert.Equal(road.Floor - 1, under.Y);
            // an empty ray: from above the pole straight up, and one aimed past the ball, meet nothing (the demo then selects nothing)
            Assert.False(VoxelPlanet.Raycast(0, 0, 300, 0, 0, 1, 0, (x, y, z) => P.Solid(0, x, y, z), out _, out double _, out double _, out double _));
            Assert.False(VoxelPlanet.Raycast(0, -400, 300, -400, 0.6, 0.1, 0.79, (x, y, z) => P.Solid(0, x, y, z), out _, out double _, out double _, out double _));
            _out.WriteLine($"over: {over.Chunk} cube y {over.Y}; with the cutaway: {under.Chunk} cube y {under.Y}");
        }

        [Fact]
        public void Orders_from_x32_and_x64_hexes_walk_over_several_turns_and_cost_exactly_the_routes_metres()
        {
            foreach (int k in new[] { 5, 6 })
            {
                double hexW = 2.0 * VoxelPlanet.CubeEdge(k);
                // a hex of level k about 1.6 hex widths from the start; its order target: the walk cell nearest its middle
                VoxelCellId? hex = null, target = null;
                double bestErr = double.MaxValue;
                int span = (VoxelPlanet.Offset(k) / 2) + 2;
                foreach (var v in VoxelViews.All)
                    for (int c = -span; c <= span; c++)
                        for (int r = -span; r <= span; r++)
                            foreach (int f in P.FloorsOf(k, v, c, r))
                            {
                                var id = new VoxelCellId(k, v, c, r, f);
                                var t = P.WalkTargetOf(id);
                                if (!t.HasValue) continue;
                                double d = VoxelPlanet.Dist(t.Value, Start);
                                if (d < hexW || d > 3.5 * hexW) continue;
                                double err = Math.Abs(d - 1.6 * hexW);
                                if (err < bestErr) { bestErr = err; hex = id; target = t; }
                            }
                Assert.True(hex.HasValue, $"level {k}: no hex at 1-3.5 hex widths");
                var walker = new VoxelWalker(P, Start, 0);
                var plan = walker.Plan(target.Value);
                Assert.True(plan.Ok, plan.Refusal);
                // the preview: turn 1 from the movement left (a 6 m turn), later turns ended at this zoom: tier 1, 60 m
                int tier = VoxelLedger.TierAt(k);
                Assert.Equal(1, tier);
                var stops = walker.Forecast(plan, VoxelLedger.TurnBudgetDm(tier), out string none);
                Assert.Null(none);
                Assert.True(stops.Count >= 3, $"level {k}: {stops.Count} stops");
                var step = walker.Issue(target.Value);
                Assert.True(step.Accepted);
                Assert.Equal(stops[0].Cell, walker.Position);
                int turns = 1;
                var reached = new List<VoxelCellId> { walker.Position };
                while (walker.HasOrder && turns < 500)
                {
                    walker.AdvanceTurn(tier);
                    turns++;
                    reached.Add(walker.Position);
                    Assert.True(walker.SpentDm <= walker.BudgetDm);
                }
                Assert.False(walker.HasOrder);
                Assert.Equal(target.Value, walker.Position);
                Assert.Equal(stops.Count, turns);
                Assert.True(stops.Select(s => s.Cell).SequenceEqual(reached), "each turn ended where the preview's numbered stop said");
                Assert.Equal(plan.CostDm, walker.TotalSpentDm); // the route's metres over the 1 m cells
                Assert.Equal(plan.CostDm, VoxelRoute.Find(P, Start, target.Value).CostDm); // no zoom input: the same search costs the same
                _out.WriteLine($"x{1 << k}: hex {hex.Value} -> target {target.Value}, {VoxelPlanet.Dist(target.Value, Start):0.0} m away; route {plan.StepCount} steps {VoxelLedger.Metres(plan.CostDm)}; {turns} turns (stops {stops.Count})");
            }
        }
    }
}
