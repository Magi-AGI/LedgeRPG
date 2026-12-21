using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3: the walk's playback under the scale bars (VoxelPace.MetresPerWallSecondOfTurn), approved by the owner 2026-12-20:
    /// "playback speed could follow each turn's own length, instead of stepping by tens, so every turn shows in about 1 second whatever its
    /// length". Display only: these tests hold the picture's pace and the joined walk's picture data; nothing here moves the walker.
    [Collection(VoxelTravelTestsAccess.Collection)] // one shared VoxelPlanet, whose caches are not thread-safe: never in parallel
    public class VoxelPlaybackTests
    {
        private static VoxelPlanet B => VoxelTravelTestsAccess.Body;
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);

        /// A full turn's reach in metres at the walker's 1 m/s.
        private static double Reach(long turnSeconds) => turnSeconds * VoxelWalker.TravelDmPerSecond / 10.0;

        [Fact]
        public void A_full_turn_plays_in_TurnPlaySeconds_whatever_its_length_including_1_h_and_2_h()
        {
            Assert.Equal(1.0, VoxelPace.TurnPlaySeconds);
            foreach (long s in new long[] { 6, 60, 600, 3600, 6000, 7200, 60_000, 86_400, 600_000, 60_000_000 })
                Assert.Equal(VoxelPace.TurnPlaySeconds, Reach(s) / VoxelPace.MetresPerWallSecondOfTurn(s), 12);
            // the pair the owner saw, against the tier pace it replaces (the picture's tier: the largest 6 x 10^n within the turn)
            Assert.Equal(6.0, Reach(3600) / VoxelPace.MetresPerWallSecond(VoxelWalker.TravelTier(3600)), 12);   // 1 h: 6 s before
            Assert.Equal(1.2, Reach(7200) / VoxelPace.MetresPerWallSecond(VoxelWalker.TravelTier(7200)), 12);   // 2 h: 1.2 s before
            Assert.Equal(1.0, Reach(3600) / VoxelPace.MetresPerWallSecondOfTurn(3600), 12);                      // now: 1 s
            Assert.Equal(1.0, Reach(7200) / VoxelPace.MetresPerWallSecondOfTurn(7200), 12);                      // now: 1 s
        }

        [Fact]
        public void The_pace_is_continuous_in_the_turns_length_and_a_part_of_a_turn_plays_its_share()
        {
            for (long s = 1; s < 20_000; s += 37)
            {
                Assert.True(VoxelPace.MetresPerWallSecondOfTurn(s + 1) > VoxelPace.MetresPerWallSecondOfTurn(s));
                Assert.Equal(s / VoxelPace.TurnPlaySeconds, VoxelPace.MetresPerWallSecondOfTurn(s), 9);
            }
            // a walk of a fifth of its turn's reach plays a fifth of TurnPlaySeconds
            Assert.Equal(0.2 * VoxelPace.TurnPlaySeconds, 0.2 * Reach(3600) / VoxelPace.MetresPerWallSecondOfTurn(3600), 12);
            // the tier pace it replaces steps by tens: every length from 6,000 s to 59,999 s shared one pace
            Assert.Equal(VoxelPace.MetresPerWallSecond(VoxelWalker.TravelTier(6000)), VoxelPace.MetresPerWallSecond(VoxelWalker.TravelTier(59_999)));
            Assert.NotEqual(VoxelPace.MetresPerWallSecondOfTurn(6000), VoxelPace.MetresPerWallSecondOfTurn(59_999));
        }

        /// The joined walk (the rest of a lengthened turn, then the next turn's) is one picture at one rate: its costs and its end's part
        /// add up to the decimetres walked, so no leg is drawn faster than the rest. Before the fix the first walk's part of the step it
        /// ended inside was missing from the picture's metres.
        [Fact]
        public void A_joined_walks_picture_metres_are_the_decimetres_walked()
        {
            var w = new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0);
            VoxelPlanet.FloorPoint(w.Position, out double sx, out double _, out double sz);
            double x = sx + 40_000, z = sz, ground = B.GroundOver(10, x, z);
            var target = B.NearestCellAt(10, x, ground, z, 4 * VoxelPlanet.CubeEdge(10));
            var plan = w.Plan(target.Value);
            Assert.True(plan.Ok, plan.Refusal);
            w.UseTravelSeconds(6);
            var first = w.Issue(plan);
            Assert.Equal(first.SpentDm, first.Costs.Sum(c => (long)c) + first.PartialDm);
            w.UseTravelSeconds(6000);
            w.RetimeTurnInProgress(6000);                                  // the turn lengthened under the order: 59,940 dm left
            long before = w.TotalSpentDm;
            var joined = w.AdvanceTurnSeconds();                           // the rest of turn 1, then turn 2
            Assert.Equal(59_940 + 60_000, joined.SpentDm);
            Assert.Equal(w.TotalSpentDm - before, joined.SpentDm);
            Assert.Equal(joined.SpentDm, joined.Costs.Sum(c => (long)c) + joined.PartialDm);
            // and an ordinary turn's walk keeps the same bookkeeping
            var next = w.AdvanceTurnSeconds();
            Assert.Equal(next.SpentDm, next.Costs.Sum(c => (long)c) + next.PartialDm);
        }

        /// When the scale bars join two walks, the two turns are always as long as each other: a turn has time left only when it lasts the
        /// TIME in force (it is never held above it except by what it walked, and then nothing is left), and the next turn lasts that TIME
        /// too. So one rate for the joined picture is exact.
        [Fact]
        public void Under_the_scale_bars_a_joined_walks_two_turns_are_equally_long()
        {
            var w = new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0);
            VoxelPlanet.FloorPoint(w.Position, out double sx, out double _, out double sz);
            double x = sx + 200_000, z = sz, ground = B.GroundOver(12, x, z);
            var target = B.NearestCellAt(12, x, ground, z, 4 * VoxelPlanet.CubeEdge(12));
            var plan = w.Plan(target.Value);
            Assert.True(plan.Ok, plan.Refusal);
            var s = new VoxelScales(B, 24, 0);
            void Apply(int k)
            {
                if (!w.TravelMode) w.UseTravelSeconds(VoxelLedger.TurnSeconds(w.TurnTier));
                long want = s.TurnSeconds(k);
                if (w.TravelTurnSeconds != want) w.UseTravelSeconds(want);
                w.RetimeTurnInProgress(want);
            }
            Apply(0);
            w.Issue(plan);
            int joins = 0;
            foreach (int k in new[] { 13, 14, 13, 17, 0, 14, 20, 11 })
            {
                Apply(k);
                bool join = w.HasOrder && w.RemainingDm > 0;
                long ending = w.CurrentTurnSeconds, next = w.TravelTurnSeconds;
                if (join) { joins++; Assert.Equal(ending, next); }
                w.AdvanceTurnSeconds();
                if (!w.HasOrder) break;
            }
            Assert.True(joins > 0);
        }
    }
}
