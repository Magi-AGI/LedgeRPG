using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 9, Editor closed. The owner asked for rotation ("to be able to look, or at least be able to glance over edges")
    /// and for a rough scaling ("fuse or split these chunks and the cubes inside so that we don't overwhelm ourselves
    /// with too many cubes, but also we have a good approximation for the terrain underneath"). Covers BrickOrbit.cs
    /// (the camera's turn and tilt) and BrickCoarse.cs (the coarse view), both linked from the Unity project. That the
    /// real input handlers spend nothing is checked in the player (BrickChunkSelfTest), through the key and mouse path.
    public class BrickScaleAndOrbitTests
    {
        private readonly ITestOutputHelper _output;

        public BrickScaleAndOrbitTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static BrickTerrain Demo() => BrickTerrain.Round8Demo();
        private static List<BrickChunk> Columns() => BrickTerrain.DemoColumnsList();
        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);
        private static readonly WalkCell Deck = C(1, 2, 5);
        private static readonly WalkCell TunnelCell = C(1, 2, 1);
        private static readonly WalkCell RoadSouth = C(1, 1, 1);

        // The zoom controller's poses (ScaleZoomController.ApplyPose): offset from the board centre = span x (0,
        // height, -back), with span = board depth / 1.5 = 8 / 1.5 in this demo, the centre at y = 1 (ChunkMidY); and
        // how far down each looks (Euler x: 60, 60, 80).
        private const double Span = 8.0 / 1.5;
        private const double PivotY = 1.0;
        private static readonly (string name, double x, double y, double z, double look)[] ZoomPoses =
        {
            ("Scale0", 0, 1.5 * Span, -0.85 * Span, 60),
            ("Scale1", 0, 3.0 * Span, -1.4 * Span, 60),
            ("Scale2", 0, 5.5 * Span, -2.2 * Span, 80),
        };

        private static double Elevation((string name, double x, double y, double z, double look) pose) =>
            BrickOrbit.ElevationDeg(pose.x, pose.y, pose.z);

        private static double Radius((double x, double y, double z) v) => Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

        [Fact]
        public void Orbit_ResetIsTheZoomPoseExactly_TurningKeepsTheDistance_TiltAddsToTheElevation()
        {
            var orbit = new BrickOrbit();
            Assert.True(orbit.IsReset);
            foreach (var pose in ZoomPoses)
            {
                // No turn, no tilt: exactly the zoom pose, bit for bit (the round-8 view at Scale0).
                Assert.Equal((pose.x, pose.y, pose.z), BrickOrbit.Apply(pose.x, pose.y, pose.z, 0, 0));
                double r = Radius((pose.x, pose.y, pose.z));
                double e0 = BrickOrbit.ElevationDeg(pose.x, pose.y, pose.z);
                for (double yaw = -165; yaw <= 180; yaw += 15)
                    foreach (double tilt in new[] { -20.0, 0, 20 })
                    {
                        var v = BrickOrbit.Apply(pose.x, pose.y, pose.z, yaw, tilt);
                        Assert.Equal(r, Radius(v), 9);
                        Assert.Equal(e0 + tilt, BrickOrbit.ElevationDeg(v.x, v.y, v.z), 9);
                    }
            }
            orbit.Turn(40, 10, 60, 60);
            Assert.False(orbit.IsReset);
            orbit.Reset();
            Assert.True(orbit.IsReset);
            Assert.Equal(0, orbit.YawDeg);
            Assert.Equal(0, orbit.TiltDeg);
        }

        [Fact]
        public void Orbit_UsesUnitysRotationConventions()
        {
            // Quaternion.AngleAxis(90, up) * forward = right; Quaternion.AngleAxis(60, right) * forward = (0, -sin 60, cos 60).
            var turned = BrickOrbit.Apply(0, 0, 1, 90, 0);
            Assert.Equal(1, turned.x, 12);
            Assert.Equal(0, turned.y, 12);
            Assert.Equal(0, turned.z, 12);
            var tilted = BrickOrbit.Apply(0, 0, 1, 0, 60);
            Assert.Equal(0, tilted.x, 12);
            Assert.Equal(-Math.Sin(Math.PI / 3), tilted.y, 12);
            Assert.Equal(Math.Cos(Math.PI / 3), tilted.z, 12);
            // A camera behind the board (z < 0) that tilts up rises: positive tilt raises the elevation.
            var raised = BrickOrbit.Apply(0, 8, -4.5, 0, 10);
            Assert.True(raised.y > 8);
        }

        [Fact]
        public void Orbit_TiltIsClamped_TheCameraStaysAboveTheBridgeDeck_AndTurnWraps()
        {
            var orbit = new BrickOrbit();
            foreach (var pose in ZoomPoses)
            {
                double e0 = BrickOrbit.ElevationDeg(pose.x, pose.y, pose.z);
                foreach (double push in new[] { -1000.0, 1000.0 })
                {
                    orbit.Reset();
                    orbit.Turn(0, push, e0, pose.look);
                    var v = BrickOrbit.Apply(pose.x, pose.y, pose.z, 0, orbit.TiltDeg);
                    double e = BrickOrbit.ElevationDeg(v.x, v.y, v.z);
                    Assert.InRange(e, BrickOrbit.MinElevationDeg - 1e-9, BrickOrbit.MaxElevationDeg + 1e-9);
                    // The camera never looks past straight down (it would turn upside down beyond 90).
                    Assert.True(pose.look + orbit.TiltDeg <= BrickOrbit.MaxLookPitchDeg + 1e-9, $"{pose.name}: looks down {pose.look + orbit.TiltDeg:0.00}");
                    // Lowest the camera can go, at any turn: still above the highest surface (the deck top, y = 5).
                    for (double yaw = -165; yaw <= 180; yaw += 15)
                    {
                        var w = BrickOrbit.Apply(pose.x, pose.y, pose.z, yaw, orbit.TiltDeg);
                        Assert.True(PivotY + w.y > 5.0, $"{pose.name}: camera at y {PivotY + w.y:0.00}");
                    }
                    _output.WriteLine($"{pose.name}: base elevation {e0:0.00}, looks down {pose.look}, push {push} -> tilt {orbit.TiltDeg:0.00}, " +
                                      $"elevation {e:0.00}, looks down {pose.look + orbit.TiltDeg:0.00}, camera y {PivotY + v.y:0.00}");
                }
            }
            orbit.Reset();
            orbit.Turn(170, 0, 60, 60);
            orbit.Turn(30, 0, 60, 60);
            Assert.Equal(-160, orbit.YawDeg, 9);
            orbit.Turn(-40, 0, 60, 60);
            Assert.Equal(160, orbit.YawDeg, 9);
            for (int i = 0; i < 100; i++) orbit.Turn(BrickOrbit.KeyTurnDeg, 0, 60, 60);
            Assert.InRange(orbit.YawDeg, -180 + 1e-9, 180);
        }

        /// Round 9 review (Codex NB1): zooming out at the top tilt clamped the tilt for good, so zooming back in did
        /// not return to the same view. Now a zoom step keeps the tilt asked for and each zoom pose clamps it for itself.
        /// Also my own finding: Scale2's pose already looks down 80 degrees, so the elevation clamp alone let the camera
        /// look 99.8 degrees down, past straight down; the look clamp (89) stops that.
        [Fact]
        public void Orbit_AZoomStepKeepsTheTiltAskedFor_EachZoomClampsItForItself_AndTheFarZoomNeverLooksPastStraightDown()
        {
            var s0 = ZoomPoses[0];
            var s1 = ZoomPoses[1];
            var s2 = ZoomPoses[2];
            Assert.True(s2.look + (BrickOrbit.MaxElevationDeg - Elevation(s2)) > 90); // what the elevation clamp alone allowed

            var orbit = new BrickOrbit();
            orbit.Turn(135, 1000, Elevation(s0), s0.look); // turned, and tilted as far up as Scale0 goes
            double asked = orbit.TiltDeg;
            Assert.Equal(BrickOrbit.MaxElevationDeg - Elevation(s0), asked, 9);
            Assert.Equal(BrickOrbit.MaxElevationDeg - Elevation(s1), orbit.EffectiveTiltDeg(Elevation(s1), s1.look), 9); // Scale1: elevation 88
            Assert.Equal(BrickOrbit.MaxLookPitchDeg - s2.look, orbit.EffectiveTiltDeg(Elevation(s2), s2.look), 9);       // Scale2: looks down 89
            Assert.Equal(asked, orbit.TiltDeg);                                  // showing another zoom changes nothing
            Assert.Equal(asked, orbit.EffectiveTiltDeg(Elevation(s0), s0.look)); // back at Scale0: the same tilt, the same view

            // At Scale2, a turn with no tilt keeps the tilt asked for; a tilt there starts from what Scale2 shows.
            orbit.Turn(15, 0, Elevation(s2), s2.look);
            Assert.Equal(asked, orbit.TiltDeg);
            Assert.Equal(150, orbit.YawDeg, 9);
            orbit.Turn(0, -BrickOrbit.KeyTiltDeg, Elevation(s2), s2.look);
            Assert.Equal(BrickOrbit.MaxLookPitchDeg - s2.look - BrickOrbit.KeyTiltDeg, orbit.TiltDeg, 9);

            // Any tilt asked at any zoom, shown at any zoom: the elevation stays in 30..88, the camera never looks past
            // straight down, and it stays above the bridge deck.
            foreach (var from in ZoomPoses)
                foreach (double push in new[] { -1000.0, -25, -10, 0, 10, 25, 1000 })
                {
                    var o = new BrickOrbit();
                    o.Turn(0, push, Elevation(from), from.look);
                    foreach (var at in ZoomPoses)
                    {
                        double tilt = o.EffectiveTiltDeg(Elevation(at), at.look);
                        var v = BrickOrbit.Apply(at.x, at.y, at.z, 0, tilt);
                        Assert.InRange(BrickOrbit.ElevationDeg(v.x, v.y, v.z), BrickOrbit.MinElevationDeg - 1e-9, BrickOrbit.MaxElevationDeg + 1e-9);
                        Assert.True(at.look + tilt <= BrickOrbit.MaxLookPitchDeg + 1e-9, $"{from.name} {push} at {at.name}: looks down {at.look + tilt:0.00}");
                        Assert.True(PivotY + v.y > 5.0, $"{from.name} {push} at {at.name}: camera at y {PivotY + v.y:0.00}");
                    }
                }
        }

        [Fact]
        public void Coarse_TheDemoIs22ChunkBlocks_AllFused_CoveringExactlyThe132Cubes()
        {
            var terrain = Demo();
            var blocks = BrickCoarse.Blocks(terrain, Columns(), BrickWalkPicking.NoCut);
            Assert.Equal(22, blocks.Count);
            Assert.All(blocks, b => Assert.True(b.Fused, b.ToString()));
            var covered = blocks.SelectMany(b => b.Cubes()).ToList();
            Assert.Equal(132, covered.Count);                                     // no cube drawn twice
            Assert.True(new HashSet<BrickCube>(covered).SetEquals(terrain.SortedCubes()));
            // Every block is one chunk's footprint and stays inside its chunk tier.
            Assert.All(blocks, b =>
            {
                Assert.Equal(BrickChunkLayout.Size, b.SizeX);
                Assert.Equal(BrickChunkLayout.Size, b.SizeZ);
                Assert.True(b.Top - b.Bottom >= 1 && b.Top - b.Bottom <= BrickChunkLayout.LayersPerChunk);
                Assert.Equal(b.Tier, BrickTerrain.TierOf(b.Bottom));
                Assert.Equal(b.Tier, BrickTerrain.TierOf(b.Top - 1));
            });
            foreach (var b in blocks) _output.WriteLine(b.ToString());
        }

        [Fact]
        public void Coarse_TheTunnelStaysOpen_BridgeDeckAndTunnelFloorAreSeparateBlocks()
        {
            var blocks = BrickCoarse.Blocks(Demo(), Columns(), BrickWalkPicking.NoCut)
                                    .Where(b => b.Column == new BrickChunk(1, 2)).OrderBy(b => b.Bottom).ToList();
            Assert.Equal(3, blocks.Count);
            Assert.Equal((0, 1, BrickTerrainKind.Tunnel), (blocks[0].Bottom, blocks[0].Top, blocks[0].Kind));
            Assert.Equal((3, 4, BrickTerrainKind.Rock), (blocks[1].Bottom, blocks[1].Top, blocks[1].Kind));
            Assert.Equal((4, 5, BrickTerrainKind.Timber), (blocks[2].Bottom, blocks[2].Top, blocks[2].Kind));
            // Nothing is drawn in the tunnel's two layers of air.
            Assert.DoesNotContain(blocks, b => b.Bottom < 3 && b.Top > 1);
        }

        [Fact]
        public void Coarse_ReadBackAsTerrain_GivesTheSameCellsAndLinks_NoFusedTraversal_AtEveryCut()
        {
            var fine = Demo();
            var columns = Columns();
            var fineGrid = new BrickWalkGrid(fine, columns);
            var coarseGrid = new BrickWalkGrid(BrickCoarse.AsTerrain(BrickCoarse.Blocks(fine, columns, BrickWalkPicking.NoCut)), columns);
            Assert.Equal(fineGrid.Cells, coarseGrid.Cells);                       // the same 13 (column, floor) cells, same order
            var fineLinks = fineGrid.Cells.SelectMany(a => fineGrid.Cells.Select(b => fineGrid.Classify(a, b)))
                                    .Select(l => (l.From, l.To, l.Kind, l.CostTenths, l.Terrain, l.Reason)).ToList();
            var coarseLinks = coarseGrid.Cells.SelectMany(a => coarseGrid.Cells.Select(b => coarseGrid.Classify(a, b)))
                                        .Select(l => (l.From, l.To, l.Kind, l.CostTenths, l.Terrain, l.Reason)).ToList();
            Assert.Equal(fineLinks, coarseLinks);                                 // all 169, kind, cost and reason
            // The bridge and the tunnel stay two surfaces with solid between them, in the coarse view too.
            Assert.Equal(WalkLinkKind.Blocked, coarseGrid.Classify(Deck, TunnelCell).Kind);
            Assert.Equal(WalkLinkKind.Blocked, coarseGrid.Classify(TunnelCell, Deck).Kind);
            Assert.Contains("4 cubes down", coarseGrid.Classify(Deck, RoadSouth).Reason);

            // With any cutaway, the coarse view occupies exactly the fine cubes below the cut: nothing extra, nothing lost.
            foreach (int cut in new[] { 4, 3, 2, 1, 0 })
            {
                var shown = new HashSet<BrickCube>(fine.SortedCubes().Where(c => c.Y < cut));
                var covered = BrickCoarse.Blocks(fine, columns, cut).SelectMany(b => b.Cubes()).ToList();
                Assert.Equal(shown.Count, covered.Count);
                Assert.True(shown.SetEquals(covered), $"cut {cut}");
            }
        }

        [Fact]
        public void Coarse_TheOnlyApproximationIsColour_ABlockTakesItsTopKind()
        {
            var fine = Demo();
            var blocks = BrickCoarse.Blocks(fine, Columns(), BrickWalkPicking.NoCut);
            // Blocks that hide fine cubes of another kind: only the way down at [1,0], sand on top of rock.
            var recoloured = blocks.Where(b => b.Cubes().Any(c => fine.TryGetKind(c, out var k) && k != b.Kind)).ToList();
            Assert.Single(recoloured);
            var way = recoloured[0];
            Assert.Equal(new BrickChunk(1, 0), way.Column);
            Assert.Equal(BrickTerrainKind.Ground, way.Kind);
            Assert.Equal(4, way.Cubes().Count(c => fine.TryGetKind(c, out var k) && k == BrickTerrainKind.Rock));
            // The top surface is always exact: every block's top layer is entirely its own kind.
            Assert.All(blocks, b => Assert.All(b.Cubes().Where(c => c.Y == b.Top - 1),
                c => Assert.True(fine.TryGetKind(c, out var k) && k == b.Kind)));
        }

        [Fact]
        public void Coarse_AChunkThatIsNotUniform_IsKeptAsCubes_NothingInventedOrErased()
        {
            var terrain = new BrickTerrain();
            var column = new BrickChunk(0, 0);
            var footprint = BrickChunkLayout.CellsOf(column);
            foreach (var cell in footprint) terrain.Set(new BrickCube(cell.X, 0, cell.Z), BrickTerrainKind.Rock);
            terrain.Set(new BrickCube(footprint[0].X, 1, footprint[0].Z), BrickTerrainKind.Rock); // a lump: 1 of 4 at layer 1
            foreach (var cell in footprint) terrain.Set(new BrickCube(cell.X, 2, cell.Z), BrickTerrainKind.Ground);
            terrain.Set(new BrickCube(footprint[1].X, 2, footprint[1].Z), BrickTerrainKind.Rubble); // a mixed top: tier 1
            var blocks = BrickCoarse.Blocks(terrain, new[] { column }, BrickWalkPicking.NoCut);
            Assert.All(blocks, b => Assert.False(b.Fused, b.ToString()));          // neither tier fuses
            Assert.Equal(terrain.Count, blocks.Count);                             // one block per cube
            Assert.True(new HashSet<BrickCube>(blocks.SelectMany(b => b.Cubes())).SetEquals(terrain.SortedCubes()));
            Assert.All(blocks, b => Assert.True(terrain.TryGetKind(new BrickCube(b.MinX, b.Bottom, b.MinZ), out var k) && k == b.Kind));
        }

        [Fact]
        public void Coarse_IsDerived_BuildingItChangesNothingInTheFineTerrain()
        {
            var fine = Demo();
            var before = fine.SortedCubes().Select(c => (c, Kind(fine, c))).ToList();
            for (int i = 0; i < 3; i++) BrickCoarse.Blocks(fine, Columns(), i == 0 ? BrickWalkPicking.NoCut : 2);
            Assert.Equal(before, fine.SortedCubes().Select(c => (c, Kind(fine, c))).ToList());
            // The same input always gives the same view: switching back and forth is reversible by construction.
            Assert.Equal(BrickCoarse.Blocks(fine, Columns(), 3).Select(b => b.ToString()),
                         BrickCoarse.Blocks(fine, Columns(), 3).Select(b => b.ToString()));
        }

        private static BrickTerrainKind Kind(BrickTerrain t, BrickCube c) => t.TryGetKind(c, out var k) ? k : throw new InvalidOperationException();
    }
}
