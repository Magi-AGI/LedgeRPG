using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Geometry evidence for the brick-chunk layout (BrickChunkLayout.cs, linked from the Unity project).
    /// Round 6 spec (the owner's correction): a chunk is a 2 x 2 x 2 cube of 8 cubes, two layers of four; one
    /// chunk tier; odd chunk rows shifted 1 cube (half a chunk) along +X.
    public class BrickChunkLayoutTests
    {
        private const int S = BrickChunkLayout.Size;
        private const int L = BrickChunkLayout.LayersPerChunk;

        private static readonly (int dx, int dz)[] EdgeSteps = { (1, 0), (-1, 0), (0, 1), (0, -1) };
        private static readonly (int dx, int dz)[] CornerSteps = { (1, 1), (1, -1), (-1, 1), (-1, -1) };

        private static IEnumerable<BrickCell> Region(int minX, int maxX, int minZ, int maxZ)
        {
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                    yield return new BrickCell(x, z);
        }

        private static IEnumerable<BrickChunk> Chunks(int min, int max)
        {
            for (int r = min; r <= max; r++)
                for (int c = min; c <= max; c++)
                    yield return new BrickChunk(c, r);
        }

        private static HashSet<BrickChunk> ChunksTouching(BrickChunk chunk, (int dx, int dz)[] steps)
        {
            var found = new HashSet<BrickChunk>();
            foreach (var cell in BrickChunkLayout.CellsOf(chunk))
                foreach (var (dx, dz) in steps)
                {
                    var other = BrickChunkLayout.ChunkOf(new BrickCell(cell.X + dx, cell.Z + dz));
                    if (other != chunk) found.Add(other);
                }
            return found;
        }

        // ---------------------------------------------------------------- 1. exact partition

        [Fact]
        public void Partition_EveryCellInARegionIsInExactlyOneChunk_AndTheCoveringChunksTileItWithNoGapOrOverlap()
        {
            // Spans negative and positive coordinates, odd extents, and both row parities.
            var region = Region(-23, 21, -19, 22).ToList();
            var covering = new HashSet<BrickChunk>(region.Select(BrickChunkLayout.ChunkOf));

            var owner = new Dictionary<BrickCell, BrickChunk>();
            foreach (var chunk in covering)
                foreach (var cell in BrickChunkLayout.CellsOf(chunk))
                {
                    Assert.False(owner.ContainsKey(cell), $"overlap: cell {cell} is in two chunks");
                    owner[cell] = chunk;
                }

            foreach (var cell in region)
            {
                Assert.True(owner.TryGetValue(cell, out var holder), $"gap: cell {cell} is in no covering chunk");
                Assert.Equal(BrickChunkLayout.ChunkOf(cell), holder);
            }
            Assert.Equal(covering.Count * BrickChunkLayout.CellsPerChunk, owner.Count);
        }

        [Fact]
        public void Partition_TheCubeVolume_EveryCubeIsInExactlyOneChunk_IncludingAcrossTheEvenOddSeams()
        {
            // Both cube layers over a region spanning chunk rows -4..4, so it crosses eight even/odd seams.
            var region = new List<BrickCube>();
            for (int y = BrickChunkLayout.BaseLayer; y < BrickChunkLayout.BaseLayer + L; y++)
                foreach (var cell in Region(-9, 8, -7, 8))
                    region.Add(new BrickCube(cell.X, y, cell.Z));
            var covering = new HashSet<BrickChunk>(region.Select(BrickChunkLayout.ChunkOf));

            var owner = new Dictionary<BrickCube, BrickChunk>();
            foreach (var chunk in covering)
                foreach (var cube in BrickChunkLayout.CubesOf(chunk))
                {
                    Assert.False(owner.ContainsKey(cube), $"overlap: cube {cube} is in two chunks");
                    owner[cube] = chunk;
                }

            foreach (var cube in region)
            {
                Assert.True(owner.TryGetValue(cube, out var holder), $"gap: cube {cube} is in no covering chunk");
                Assert.Equal(BrickChunkLayout.ChunkOf(cube), holder);
            }
            Assert.Equal(covering.Count * BrickChunkLayout.CubesPerChunk, owner.Count);

            // The seam itself: z = 1 is the top cell row of even chunk row 0, z = 2 the bottom of odd row 1.
            for (int x = -5; x <= 5; x++)
                for (int y = 0; y < L; y++)
                {
                    Assert.Equal(0, owner[new BrickCube(x, y, 1)].Row);
                    Assert.Equal(1, owner[new BrickCube(x, y, 2)].Row);
                }
        }

        // ---------------------------------------------------------------- 2. the chunk is a 2 x 2 x 2 cube

        [Fact]
        public void Spec_AChunkIsTwoByTwoByTwoCubes_AndOddRowsShiftByOneCube()
        {
            Assert.Equal(2, BrickChunkLayout.Size);
            Assert.Equal(2, BrickChunkLayout.LayersPerChunk);
            Assert.Equal(1, BrickChunkLayout.RowShift);
            Assert.Equal(4, BrickChunkLayout.CellsPerChunk);
            Assert.Equal(8, BrickChunkLayout.CubesPerChunk);
            Assert.Equal(0, BrickChunkLayout.BaseLayer);
        }

        [Fact]
        public void EveryChunk_HoldsExactlyEightCubes_InExactlyTwoLayersOfFour()
        {
            foreach (var chunk in Chunks(-7, 7))
            {
                var cells = BrickChunkLayout.CellsOf(chunk);
                var cubes = BrickChunkLayout.CubesOf(chunk);
                Assert.Equal(4, cells.Distinct().Count());
                Assert.Equal(8, cubes.Length);
                Assert.Equal(8, cubes.Distinct().Count());

                var layers = cubes.GroupBy(c => c.Y).OrderBy(g => g.Key).ToList();
                Assert.Equal(new[] { 0, 1 }, layers.Select(g => g.Key));
                foreach (var layer in layers)
                {
                    Assert.Equal(4, layer.Count());
                    // Each layer covers exactly the chunk's 2 x 2 footprint: the layers stack straight up.
                    Assert.True(new HashSet<BrickCell>(layer.Select(c => c.Cell)).SetEquals(cells),
                        $"{chunk}: layer {layer.Key} is not the chunk's footprint");
                }
            }
        }

        [Fact]
        public void EveryChunkBase_IsAtTheSameElevation_OneChunkTier_NoVerticalStagger()
        {
            // Both row parities, negative and positive: every chunk starts at the base layer and is
            // exactly two layers tall, so shifted rows are not raised or lowered.
            foreach (var chunk in Chunks(-7, 7))
            {
                var cubes = BrickChunkLayout.CubesOf(chunk);
                Assert.Equal(BrickChunkLayout.BaseLayer, cubes.Min(c => c.Y));
                Assert.Equal(BrickChunkLayout.BaseLayer + L - 1, cubes.Max(c => c.Y));
            }

            // Nothing exists below the base layer or above the top layer: there is no second tier.
            foreach (var cell in Region(-3, 3, -3, 3))
            {
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    BrickChunkLayout.ChunkOf(new BrickCube(cell.X, BrickChunkLayout.BaseLayer - 1, cell.Z)));
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    BrickChunkLayout.ChunkOf(new BrickCube(cell.X, BrickChunkLayout.BaseLayer + L, cell.Z)));
            }
        }

        // ---------------------------------------------------------------- 3. even/odd row join

        [Theory]
        // even chunk row 0 (z = 0..1): columns break at even x: ..., 0, 2, 4, ...
        [InlineData(0, 0, 0, 0)]
        [InlineData(1, 1, 0, 0)]
        [InlineData(2, 0, 1, 0)]
        [InlineData(-1, 1, -1, 0)]
        // odd chunk row 1 (z = 2..3), shifted +1: columns break at odd x: ..., 1, 3, 5, ...
        [InlineData(0, 2, -1, 1)]
        [InlineData(1, 2, 0, 1)]
        [InlineData(2, 3, 0, 1)]
        [InlineData(3, 3, 1, 1)]
        // row -1 (z = -2..-1) is odd too, so it is shifted the same way
        [InlineData(0, -1, -1, -1)]
        [InlineData(1, -1, 0, -1)]
        [InlineData(-2, -2, -2, -1)]
        public void BoundaryCells_MapToTheExpectedChunk(int x, int z, int column, int row)
        {
            Assert.Equal(new BrickChunk(column, row), BrickChunkLayout.ChunkOf(new BrickCell(x, z)));
            // Both cubes of the column belong to the same chunk.
            for (int y = 0; y < L; y++)
                Assert.Equal(new BrickChunk(column, row), BrickChunkLayout.ChunkOf(new BrickCube(x, y, z)));
        }

        [Fact]
        public void EvenOddSeam_IsCoveredOncePerCell_AndShiftedRowsSitExactlyOneCubeRight()
        {
            // z = 1 is the top cell row of even chunk row 0, and z = 2 the bottom of odd chunk row 1.
            for (int x = -13; x <= 13; x++)
            {
                var below = BrickChunkLayout.ChunkOf(new BrickCell(x, 1));
                var above = BrickChunkLayout.ChunkOf(new BrickCell(x, 2));
                Assert.Equal(0, below.Row);
                Assert.Equal(1, above.Row);
                Assert.Equal(BrickChunkLayout.FloorDiv(x, S), below.Column);
                Assert.Equal(BrickChunkLayout.FloorDiv(x - 1, S), above.Column);
                Assert.Contains(new BrickCell(x, 1), BrickChunkLayout.CellsOf(below));
                Assert.Contains(new BrickCell(x, 2), BrickChunkLayout.CellsOf(above));
            }
            for (int c = -4; c <= 4; c++)
            {
                int evenOrigin = BrickChunkLayout.OriginOf(new BrickChunk(c, 0)).X;
                Assert.Equal(evenOrigin + 1, BrickChunkLayout.OriginOf(new BrickChunk(c, 1)).X);
                Assert.Equal(evenOrigin, BrickChunkLayout.OriginOf(new BrickChunk(c, 2)).X);
                Assert.Equal(evenOrigin + 1, BrickChunkLayout.OriginOf(new BrickChunk(c, -1)).X);
            }
        }

        // ---------------------------------------------------------------- 4. six neighbours, hex adjacency

        [Fact]
        public void EveryChunk_SharesAnEdgeWithExactlySixChunks_AndNeighboursListsExactlyThose()
        {
            foreach (var chunk in Chunks(-6, 6))
            {
                var scanned = ChunksTouching(chunk, EdgeSteps);
                var listed = BrickChunkLayout.Neighbours(chunk);
                Assert.Equal(6, scanned.Count);
                Assert.Equal(6, listed.Distinct().Count());
                Assert.True(scanned.SetEquals(listed),
                    $"{chunk}: scanned {string.Join(" ", scanned)} vs listed {string.Join(" ", listed)}");
                Assert.DoesNotContain(chunk, listed);
            }
        }

        [Fact]
        public void CornerContacts_AddNoSeventhNeighbour()
        {
            // On a square grid of chunks, corners would add four more contacts. In a brick layout every
            // corner of a chunk lies on the edge of a chunk it already shares an edge with.
            foreach (var chunk in Chunks(-6, 6))
            {
                var byEdges = ChunksTouching(chunk, EdgeSteps);
                var byEdgesAndCorners = ChunksTouching(chunk, EdgeSteps.Concat(CornerSteps).ToArray());
                Assert.True(byEdges.SetEquals(byEdgesAndCorners), $"{chunk} has a corner-only contact");
            }
        }

        [Fact]
        public void EveryChunk_SharesFacesWithExactlySixChunks_AllInItsOwnTier()
        {
            // The 3-D view of the same adjacency: step from every cube across each of its six faces. A step
            // up or down either stays inside the chunk or leaves the single tier, so it never reaches another
            // chunk; the chunks reached sideways are exactly the six of Neighbours.
            var faceSteps = new[] { (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, 1, 0), (0, -1, 0) };
            foreach (var chunk in Chunks(-5, 5))
            {
                var reached = new HashSet<BrickChunk>();
                foreach (var cube in BrickChunkLayout.CubesOf(chunk))
                    foreach (var (dx, dy, dz) in faceSteps)
                    {
                        var next = new BrickCube(cube.X + dx, cube.Y + dy, cube.Z + dz);
                        bool inTier = next.Y >= BrickChunkLayout.BaseLayer && next.Y < BrickChunkLayout.BaseLayer + L;
                        if (!inTier) continue;
                        var other = BrickChunkLayout.ChunkOf(next);
                        if (dy != 0) Assert.Equal(chunk, other);
                        if (other != chunk) reached.Add(other);
                    }
                Assert.Equal(6, reached.Count);
                Assert.True(reached.SetEquals(BrickChunkLayout.Neighbours(chunk)), $"{chunk}: {string.Join(" ", reached)}");
            }
        }

        [Fact]
        public void NeighbourRelation_IsSymmetric()
        {
            foreach (var chunk in Chunks(-6, 6))
                foreach (var other in BrickChunkLayout.Neighbours(chunk))
                    Assert.Contains(chunk, BrickChunkLayout.Neighbours(other));
        }

        [Fact]
        public void Neighbours_AreExactlyTheSixHexNeighbours_UnderOddRAxialCoordinates()
        {
            var axialDirections = new[] { (1, 0), (-1, 0), (1, -1), (0, -1), (-1, 1), (0, 1) };
            foreach (var chunk in Chunks(-6, 6))
            {
                BrickChunkLayout.ToAxial(chunk, out int q, out int r);
                var expected = new HashSet<(int, int)>(axialDirections.Select(d => (q + d.Item1, r + d.Item2)));
                var actual = new HashSet<(int, int)>(BrickChunkLayout.Neighbours(chunk).Select(n =>
                {
                    BrickChunkLayout.ToAxial(n, out int nq, out int nr);
                    return (nq, nr);
                }));
                Assert.True(expected.SetEquals(actual), $"{chunk} axial ({q},{r})");
            }
        }

        // ---------------------------------------------------------------- 5. round trip

        [Fact]
        public void CellsOf_RoundTripsThroughChunkOf()
        {
            foreach (var chunk in Chunks(-7, 7))
                foreach (var cell in BrickChunkLayout.CellsOf(chunk))
                    Assert.Equal(chunk, BrickChunkLayout.ChunkOf(cell));
        }

        [Fact]
        public void CubesOf_RoundTripsThroughChunkOf()
        {
            foreach (var chunk in Chunks(-7, 7))
                foreach (var cube in BrickChunkLayout.CubesOf(chunk))
                    Assert.Equal(chunk, BrickChunkLayout.ChunkOf(cube));
        }

        // ---------------------------------------------------------------- 6. negative coordinates and domain

        [Fact]
        public void NegativeCoordinates_UseFloorDivision()
        {
            Assert.Equal(-1, BrickChunkLayout.FloorDiv(-1, 2));
            Assert.Equal(-1, BrickChunkLayout.FloorDiv(-2, 2));
            Assert.Equal(-2, BrickChunkLayout.FloorDiv(-3, 2));
            Assert.Equal(0, BrickChunkLayout.FloorDiv(1, 2));
            // cell (-1, -1): chunk row -1 is odd (shifted +1), so its chunk starts at x = -1
            var chunk = BrickChunkLayout.ChunkOf(new BrickCell(-1, -1));
            Assert.Equal(new BrickChunk(-1, -1), chunk);
            Assert.Equal(new BrickCell(-1, -2), BrickChunkLayout.OriginOf(chunk));
            Assert.Equal(chunk, BrickChunkLayout.ChunkOf(new BrickCube(-1, 1, -1)));
        }

        [Fact]
        public void DomainEdges_RoundTrip_AndCoordinatesOutsideTheDomainAreRefused()
        {
            int m = BrickChunkLayout.MaxCoordinate;
            foreach (var cell in new[]
            {
                new BrickCell(m, m), new BrickCell(-m, -m), new BrickCell(m, -m), new BrickCell(-m, m),
                new BrickCell(-m, S + 1), new BrickCell(m, S + 1),   // z = 3 is in chunk row 1, a shifted row, at both ends
            })
                Assert.Contains(cell, BrickChunkLayout.CellsOf(BrickChunkLayout.ChunkOf(cell)));

            Assert.Throws<ArgumentOutOfRangeException>(() => BrickChunkLayout.ChunkOf(new BrickCell(m + 1, 0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => BrickChunkLayout.ChunkOf(new BrickCell(0, -m - 1)));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BrickChunkLayout.CellsOf(new BrickChunk(BrickChunkLayout.MaxChunkCoordinate + 1, 0)));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BrickChunkLayout.CubesOf(new BrickChunk(0, -BrickChunkLayout.MaxChunkCoordinate - 1)));

            // Guards carried over from the round-5 review (D7, first part): axial maths and the tint refuse
            // chunks outside the domain, and FloorDiv refuses a divisor that is not positive.
            var outside = new BrickChunk(BrickChunkLayout.MaxChunkCoordinate + 1, 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => BrickChunkLayout.ToAxial(outside, out _, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => BrickChunkLayout.ColourIndex(outside));
            Assert.Throws<ArgumentOutOfRangeException>(() => BrickChunkLayout.FloorDiv(1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => BrickChunkLayout.FloorDiv(int.MinValue, -1));
        }

        // ---------------------------------------------------------------- the demo's tints

        [Fact]
        public void ThreeTints_AreEnough_NoChunkSharesItsTintWithAnyOfItsSixNeighbours()
        {
            foreach (var chunk in Chunks(-6, 6))
            {
                int tint = BrickChunkLayout.ColourIndex(chunk);
                Assert.InRange(tint, 0, 2);
                foreach (var other in BrickChunkLayout.Neighbours(chunk))
                    Assert.NotEqual(tint, BrickChunkLayout.ColourIndex(other));
            }
        }

        // ---------------------------------------------------------------- the nesting finding

        [Fact]
        public void Finding_NoVerticalLineRunsAlongChunkEdgesInTwoAdjacentChunkRows()
        {
            // The line between cell columns k-1 and k is a chunk edge in a cell row when the two cells
            // fall in different chunks. Even rows break at even x and odd rows at odd x (halfway between),
            // so no such line is a chunk edge in two neighbouring chunk rows.
            bool EdgeAt(int k, int z) =>
                BrickChunkLayout.ChunkOf(new BrickCell(k - 1, z)) != BrickChunkLayout.ChunkOf(new BrickCell(k, z));

            for (int k = -40; k <= 40; k++)
                for (int row = -6; row <= 6; row++)
                    Assert.False(EdgeAt(k, row * S) && EdgeAt(k, (row + 1) * S),
                        $"x = {k} follows chunk edges in chunk rows {row} and {row + 1}");
        }

        [Fact]
        public void Finding_StraightSidedSuperBlocksCutChunks_InSomeRowParity_WhereverTheirEdgesFall()
        {
            // "Chunks of chunks" by the same rule one level up: squares of S x S chunks (4 x 4 cells), with
            // odd super-rows shifted half a square (2 cells), and the whole super-grid slid `phase` cells along
            // X. Count the chunks whose cells land in more than one super-square. Even chunk rows break at even
            // x and shifted rows at odd x, so which rows get cut depends on the phase, but some always do:
            //   phase 0: super edges follow the even rows' breaks and cut only shifted-row chunks;
            //   phase RowShift (1): they follow the shifted rows' breaks and cut only even-row chunks;
            //   any other phase (only possible when Size > 2): they cut chunks in both kinds of row.
            const int big = S * S;
            (int, int) SuperOf(BrickCell c, int phase)
            {
                int row = BrickChunkLayout.FloorDiv(c.Z, big);
                int column = BrickChunkLayout.FloorDiv(c.X - phase - ((row & 1) != 0 ? big / 2 : 0), big);
                return (column, row);
            }

            for (int phase = 0; phase < S; phase++)
            {
                int p = phase;
                var cutRowIsShifted = new HashSet<bool>(Chunks(-8, 8)
                    .Where(k => BrickChunkLayout.CellsOf(k).Select(c => SuperOf(c, p)).Distinct().Count() > 1)
                    .Select(k => BrickChunkLayout.IsShiftedRow(k.Row)));
                var expected = p == 0 ? new[] { true }
                    : p == BrickChunkLayout.RowShift ? new[] { false }
                    : new[] { false, true };
                Assert.True(cutRowIsShifted.SetEquals(expected),
                    $"phase {p}: cut chunks in shifted rows? {string.Join(",", cutRowIsShifted)}");
            }

            // Concretely, at phase 0 chunk [1,1] covers x = 3..4. The super-square edge at x = 4 cuts it
            // 2 | 2 cells, i.e. 4 | 4 of its 8 cubes.
            var halves = BrickChunkLayout.CubesOf(new BrickChunk(1, 1))
                .GroupBy(c => SuperOf(c.Cell, 0)).Select(g => g.Count()).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { 4, 4 }, halves);
        }

        [Fact]
        public void Finding_SuperBlocksMadeOfWholeChunksHaveZigzagSides()
        {
            // "Chunks of chunks" by grouping whole chunks instead: S x S chunks, columns 0..1, rows 0..1.
            var cells = Chunks(0, S - 1).SelectMany(BrickChunkLayout.CellsOf).ToList();
            Assert.Equal(16, cells.Count); // 4 chunks x 4 footprint cells (32 cubes)

            int width = cells.Max(c => c.X) - cells.Min(c => c.X) + 1;
            int depth = cells.Max(c => c.Z) - cells.Min(c => c.Z) + 1;
            Assert.Equal(5 * 4, width * depth); // not a square: the shifted row sticks out 1 cube to the right

            var leftEdge = cells.GroupBy(c => c.Z).OrderBy(g => g.Key).Select(g => g.Min(c => c.X)).ToArray();
            Assert.Equal(new[] { 0, 0, 1, 1 }, leftEdge);
        }

        [Fact]
        public void Contrast_WithoutTheShift_ChunksNestCleanly_ButOnlyFourShareAnEdge()
        {
            // An unshifted grid of S x S chunks: super-squares of S x S chunks hold whole chunks, but each
            // chunk shares an edge with only 4 others, and touches 4 more at the corners alone. The brick
            // shift trades clean nesting for hex adjacency.
            (int, int) Plain(BrickCell c) => (BrickChunkLayout.FloorDiv(c.X, S), BrickChunkLayout.FloorDiv(c.Z, S));

            var origin = new BrickCell(0, 0);
            var mine = Plain(origin);
            var cellsOfMine = Region(0, S - 1, 0, S - 1).ToList();
            var byEdges = new HashSet<(int, int)>();
            var byCorners = new HashSet<(int, int)>();
            foreach (var cell in cellsOfMine)
            {
                foreach (var (dx, dz) in EdgeSteps)
                {
                    var p = Plain(new BrickCell(cell.X + dx, cell.Z + dz));
                    if (p != mine) byEdges.Add(p);
                }
                foreach (var (dx, dz) in CornerSteps)
                {
                    var p = Plain(new BrickCell(cell.X + dx, cell.Z + dz));
                    if (p != mine && !byEdges.Contains(p)) byCorners.Add(p);
                }
            }
            byCorners.ExceptWith(byEdges);
            Assert.Equal(4, byEdges.Count);
            Assert.Equal(4, byCorners.Count);

            for (int c = -4; c <= 4; c++)
                for (int r = -4; r <= 4; r++)
                {
                    var supers = Region(c * S, c * S + S - 1, r * S, r * S + S - 1)
                        .Select(x => (BrickChunkLayout.FloorDiv(x.X, S * S), BrickChunkLayout.FloorDiv(x.Z, S * S)))
                        .Distinct().Count();
                    Assert.Equal(1, supers);
                }
        }

        // ---------------------------------------------------------------- the flower alternative (round-5 review)

        private static int FlowerResidue(BrickChunk chunk)
        {
            BrickChunkLayout.ToAxial(chunk, out int q, out int r);
            return ((q + 3 * r) % 7 + 7) % 7;
        }

        private static IEnumerable<BrickChunk> ClosedNeighbourhood(BrickChunk chunk) =>
            new[] { chunk }.Concat(BrickChunkLayout.Neighbours(chunk));

        [Fact]
        public void Finding_SevenChunkFlowers_PartitionTheChunksExactly_AndEachTouchesSixOtherFlowers()
        {
            // A "flower" is a chunk plus its six neighbours. In odd-r axial coordinates, q + 3r (mod 7) takes
            // all seven values across any chunk and its six neighbours, so every chunk has exactly one
            // residue-0 chunk within one step. Flowers centred on residue-0 chunks hold every chunk exactly
            // once: a level made of whole chunks that tiles with no gap or overlap, and whose flowers again
            // touch six others each. The price is the outline: ragged, not square.
            Assert.Equal(Enumerable.Range(0, 7),
                ClosedNeighbourhood(new BrickChunk(0, 0)).Select(FlowerResidue).OrderBy(x => x));

            var flowerOf = new Dictionary<BrickChunk, BrickChunk>();
            foreach (var chunk in Chunks(-14, 14))
            {
                var centres = ClosedNeighbourhood(chunk).Where(k => FlowerResidue(k) == 0).ToList();
                Assert.True(centres.Count == 1, $"{chunk} has {centres.Count} flower centres within one step");
                flowerOf[chunk] = centres[0];
            }

            var interior = flowerOf.GroupBy(pair => pair.Value)
                .Where(g => Math.Abs(g.Key.Column) <= 10 && Math.Abs(g.Key.Row) <= 10)
                .ToList();
            Assert.True(interior.Count > 20, $"only {interior.Count} interior flowers");
            foreach (var flower in interior)
            {
                Assert.Equal(7, flower.Count());
                var touching = new HashSet<BrickChunk>(flower
                    .SelectMany(pair => BrickChunkLayout.Neighbours(pair.Key))
                    .Select(n => flowerOf[n])
                    .Where(centre => centre != flower.Key));
                Assert.True(touching.Count == 6, $"flower at {flower.Key} touches {touching.Count} flowers");
            }
        }

        [Fact]
        public void Finding_FlowersOfFlowers_AlsoPartitionExactly_IntoConnected49ChunkGroups()
        {
            // Repeat the rule one level up. Flower centres form a hex lattice of their own: in axial
            // coordinates it is spanned by u = (3,-1) and v = (2,-3), and the six touching flowers sit at
            // +-u, +-v and +-(u - v). Along u and v the same residue rule, i + 3j (mod 7), picks exactly one
            // super-centre within one step of every flower centre, so 7 flowers (49 chunks) group with no gap
            // or overlap. The super-centres land on axial multiples of 7, back in line with the chunk rows.
            (int i, int j) LatticeOf(BrickChunk centre)
            {
                BrickChunkLayout.ToAxial(centre, out int q, out int r);
                int a = 3 * q + 2 * r, b = -q - 3 * r;   // (q, r) = i*u + j*v, solved for i and j
                Assert.True(a % 7 == 0 && b % 7 == 0, $"{centre} is not on the flower-centre lattice");
                return (a / 7, b / 7);
            }
            var steps = new[] { (0, 0), (1, 0), (-1, 0), (1, -1), (0, -1), (-1, 1), (0, 1) };

            var groups = new Dictionary<(int, int), List<BrickChunk>>();
            foreach (var chunk in Chunks(-40, 40))
            {
                var centre = ClosedNeighbourhood(chunk).Single(k => FlowerResidue(k) == 0);
                var (i, j) = LatticeOf(centre);
                var supers = steps.Select(s => (i + s.Item1, j + s.Item2))
                    .Where(t => ((t.Item1 + 3 * t.Item2) % 7 + 7) % 7 == 0)
                    .ToList();
                Assert.True(supers.Count == 1, $"flower at {centre} has {supers.Count} super-centres within one step");
                if (!groups.TryGetValue(supers[0], out var members)) groups[supers[0]] = members = new List<BrickChunk>();
                members.Add(chunk);
            }

            var inside = new List<List<BrickChunk>>();
            foreach (var group in groups)
            {
                int q = 3 * group.Key.Item1 + 2 * group.Key.Item2;
                int r = -group.Key.Item1 - 3 * group.Key.Item2;
                Assert.True(q % 7 == 0 && r % 7 == 0, $"super-centre at axial ({q},{r}) is not a multiple of 7");
                int column = q + (r - (r & 1)) / 2;      // inverse of ToAxial
                if (Math.Abs(column) <= 28 && Math.Abs(r) <= 28) inside.Add(group.Value);
            }
            Assert.True(inside.Count > 20, $"only {inside.Count} groups judged");

            foreach (var members in inside)
            {
                Assert.Equal(49, members.Count);
                var set = new HashSet<BrickChunk>(members);
                var seen = new HashSet<BrickChunk> { members[0] };
                var queue = new Queue<BrickChunk>(seen);
                while (queue.Count > 0)
                    foreach (var n in BrickChunkLayout.Neighbours(queue.Dequeue()))
                        if (set.Contains(n) && seen.Add(n)) queue.Enqueue(n);
                Assert.True(seen.Count == 49, $"group around {members[0]} is not connected through shared edges");
            }
        }
    }
}
