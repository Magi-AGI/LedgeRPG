using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 38 (the owner: "minimize those freezes and/or get a nice steady framerate of say 30 fps"): the frame-time instrumentation
    /// the round's before/after tables are built from. Pure C#, the Editor closed.
    public class VoxelRound38Tests
    {
        [Fact]
        public void Frame_statistics_are_nearest_rank_percentiles_with_misses_and_stalls_counted_from_the_actual_intervals()
        {
            // 100 frames: 1..100 ms. Nearest rank: p50 = 50, p95 = 95, p99 = 99, worst 100; over 33.3 ms: 34..100 = 67; over 250: 0
            var a = Enumerable.Range(1, 100).Select(i => (double)i).Reverse().ToList();
            var s = FrameStats.Of(a);
            Assert.Equal(100, s.Frames);
            Assert.Equal(50, s.P50Ms); Assert.Equal(95, s.P95Ms); Assert.Equal(99, s.P99Ms); Assert.Equal(100, s.WorstMs);
            Assert.Equal(67, s.Misses); Assert.Equal(0, s.Stalls);
            Assert.Equal(5.05, s.SampleSeconds, 6);
            // one 900 ms pause among 299 quick frames: the mean barely moves, the worst and the stall count show it
            var b = Enumerable.Repeat(10.0, 299).Concat(new[] { 900.0 }).ToList();
            var t = FrameStats.Of(b);
            Assert.True(t.MeanMs < 13.0);
            Assert.Equal(10.0, t.P99Ms);
            Assert.Equal(900.0, t.WorstMs);
            Assert.Equal(1, t.Misses); Assert.Equal(1, t.Stalls);
            Assert.Equal("no frames", FrameStats.Of(new List<double>()).Text());
        }

        [Fact]
        public void The_frame_probe_splits_a_frame_into_its_phases_and_measures_the_interval_between_frame_starts()
        {
            VoxelFrameProbe.Recording = true;
            VoxelFrameProbe.Take();
            VoxelFrameProbe.Begin();
            Thread.Sleep(20);                                   // input
            VoxelFrameProbe.Mark(VoxelFrameProbe.TerrainCollect);
            Thread.Sleep(40);                                   // terrain: collect faces
            VoxelFrameProbe.Mark(VoxelFrameProbe.PointerPlan);
            Thread.Sleep(10);                                   // pointer: route plan
            VoxelFrameProbe.Note(21, 17, 1234);
            VoxelFrameProbe.End();
            Assert.Equal(0, VoxelFrameProbe.CurrentFrameStartTicks);   // between frames: the watchdog sees no running frame
            Thread.Sleep(15);                                   // the rest of the frame (render, other)
            VoxelFrameProbe.Begin();                            // closes the first frame
            VoxelFrameProbe.End();
            var frames = VoxelFrameProbe.Take();
            VoxelFrameProbe.Recording = false;
            Assert.Single(frames);
            var f = frames[0];
            Assert.InRange(f.PhaseMs[VoxelFrameProbe.Input], 18, 60);
            Assert.InRange(f.PhaseMs[VoxelFrameProbe.TerrainCollect], 38, 90);
            Assert.InRange(f.PhaseMs[VoxelFrameProbe.PointerPlan], 8, 50);
            Assert.InRange(f.UpdateMs, f.PhaseMs.Sum() - 0.5, f.PhaseMs.Sum() + 0.5);   // the phases add up to the Update
            Assert.InRange(f.IntervalMs, f.UpdateMs + 13, f.UpdateMs + 80);             // the interval includes what follows the Update
            Assert.Equal(21, f.Zoom); Assert.Equal(17, f.Level); Assert.Equal(1234, f.Faces);
        }

        [Fact]
        public void The_watchdog_reads_the_running_frame_and_its_phase_from_another_thread()
        {
            VoxelFrameProbe.Begin();
            VoxelFrameProbe.Mark(VoxelFrameProbe.TerrainFill);
            int seenPhase = -2; double seenMs = 0;
            var t = new Thread(() => { Thread.Sleep(30); seenPhase = VoxelFrameProbe.CurrentPhase; seenMs = VoxelFrameProbe.MsSince(VoxelFrameProbe.CurrentFrameStartTicks); });
            t.Start(); t.Join();
            VoxelFrameProbe.End();
            Assert.Equal(VoxelFrameProbe.TerrainFill, seenPhase);
            Assert.InRange(seenMs, 25, 2000);
            Assert.Equal(-1, VoxelFrameProbe.CurrentPhase);
        }
        // ------------------------------------------------------------------ round 38 B: the wheel's room inside each level

        [Fact]
        public void The_wheel_moves_the_camera_a_quarter_level_a_detent_and_the_level_changes_only_past_its_band_in_both_directions()
        {
            var p = VoxelPlanet.Scaled(AstronomyFiles34.Data, true);
            int top = p.Top;
            double z = 10; int k = 10; var levels = new List<int>(); var dists = new List<double>();
            for (int i = 0; i < 12; i++)
            {
                z = VoxelDollyBand.Detent(z, +1, VoxelDollyBand.DetentsPerLevel, top);
                k = VoxelDollyBand.LevelOf(z, k, VoxelDollyBand.Hysteresis, top);
                levels.Add(k); dists.Add(VoxelZoom.CameraDistance(p, z));
            }
            // outbound: three detents of room in level 10 from its centre, then a level every four detents
            Assert.Equal(new[] { 10, 10, 11, 11, 11, 11, 12, 12, 12, 12, 13, 13 }, levels);
            for (int i = 1; i < dists.Count; i++) Assert.True(dists[i] > dists[i - 1] * 1.15 && dists[i] < dists[i - 1] * 1.22, "each detent moves the camera about 19 % (a quarter octave)");
            // inbound from there: the same room, and the level comes back down past each band
            var back = new List<int>();
            for (int i = 0; i < 12; i++) { z = VoxelDollyBand.Detent(z, -1, VoxelDollyBand.DetentsPerLevel, top); k = VoxelDollyBand.LevelOf(z, k, VoxelDollyBand.Hysteresis, top); back.Add(k); }
            Assert.Equal(new[] { 13, 13, 12, 12, 12, 12, 11, 11, 11, 11, 10, 10 }, back);   // the mirror of the way out
            Assert.Equal(10.0, z, 9);   // reversible: back exactly where it started
        }

        [Fact]
        public void A_single_detent_back_right_after_a_level_change_does_not_change_it_back_and_the_distance_never_jumps()
        {
            var p = VoxelPlanet.Scaled(AstronomyFiles34.Data, true);
            int top = p.Top;
            for (int start = 1; start < top - 2; start++)
            {
                double z = start; int k = start, changes = 0;
                while (k == start) { z = VoxelDollyBand.Detent(z, +1, VoxelDollyBand.DetentsPerLevel, top); k = VoxelDollyBand.LevelOf(z, k, VoxelDollyBand.Hysteresis, top); }
                Assert.Equal(start + 1, k);
                double zBack = VoxelDollyBand.Detent(z, -1, VoxelDollyBand.DetentsPerLevel, top);
                int kBack = VoxelDollyBand.LevelOf(zBack, k, VoxelDollyBand.Hysteresis, top);
                Assert.Equal(start + 1, kBack);                          // no thrash at the threshold
                for (int i = 0; i < 6; i++) { double z2 = VoxelDollyBand.Detent(zBack, i % 2 == 0 ? +1 : -1, VoxelDollyBand.DetentsPerLevel, top); int k2 = VoxelDollyBand.LevelOf(z2, kBack, VoxelDollyBand.Hysteresis, top); if (k2 != kBack) changes++; zBack = z2; kBack = k2; }
                Assert.Equal(0, changes);                                  // wiggling one detent either way round the threshold: no level change
                // the distance is the ladder's at the continuous zoom, so it is continuous across the level change
                double before = VoxelZoom.CameraDistance(p, z - 1e-9), after = VoxelZoom.CameraDistance(p, z + 1e-9);
                Assert.True(Math.Abs(after - before) <= 1e-6 * before + 1e-6);
            }
            // inside a level's band the level never changes; at its edge plus the hysteresis it does
            for (int lv = 1; lv < top; lv++)
            {
                foreach (double off in new[] { -0.625 + 1e-9, -0.5, -0.25, 0, 0.25, 0.5, 0.625 - 1e-9 }) Assert.Equal(lv, VoxelDollyBand.LevelOf(lv + off, lv, VoxelDollyBand.Hysteresis, top));
                Assert.Equal(lv + 1, VoxelDollyBand.LevelOf(lv + 0.625, lv, VoxelDollyBand.Hysteresis, top));
                Assert.Equal(lv - 1, VoxelDollyBand.LevelOf(lv - 0.625, lv, VoxelDollyBand.Hysteresis, top));
            }
        }

        // ------------------------------------------------------------------ round 38 C: the free camera's pivot

        [Fact]
        public void The_free_pivot_is_raised_out_of_the_ground_but_never_pulled_down_onto_it()
        {
            var p = VoxelPlanet.Scaled(AstronomyFiles34.Data, true);
            var g = p.Geo;
            g.AnchorCentre(8, out double wx, out double wz);                     // Wim: raised land
            const int L = 13; double s = VoxelPlanet.CubeEdge(L), margin = 0.5 * s;
            double r = Math.Sqrt(wx * wx + wz * wz);
            var lens = new OVec(wx, p.SurfaceHeight(r), wz);
            var ground = FreeCameraRules.GroundBelow(p, L, lens + new OVec(0, 3e6, 0));
            Assert.InRange(FreeCameraRules.HeightAboveGround(p, L, ground), -1e-6, 1e-6);           // on the drawn ground
            // under the ground (the bare lens point, below the raised land): raised to the ground plus the margin
            var under = FreeCameraRules.KeepAbove(p, L, lens, margin, out bool raised);
            double lift = FreeCameraRules.HeightAboveGround(p, L, lens);
            Assert.True(raised == (lift < margin));
            Assert.InRange(FreeCameraRules.HeightAboveGround(p, L, under), margin - 1, margin + 1 + (raised ? 0 : double.MaxValue / 4));
            // floating high above: left exactly where it is
            p.LocalUp(lens.X, lens.Y, lens.Z, out double ux, out double uy, out double uz, out double _);
            var high = new OVec(lens.X + ux * 2e6, lens.Y + uy * 2e6, lens.Z + uz * 2e6);
            var kept = FreeCameraRules.KeepAbove(p, L, high, margin, out bool moved);
            Assert.False(moved);
            Assert.Equal(high.X, kept.X); Assert.Equal(high.Y, kept.Y); Assert.Equal(high.Z, kept.Z);
        }

        // ------------------------------------------------------------------ round 38 review

        [Fact]
        public void The_free_pivot_is_kept_between_its_margin_and_its_ceiling_above_the_ground()
        {
            var p = VoxelPlanet.Scaled(AstronomyFiles34.Data, true);
            p.Geo.AnchorCentre(8, out double wx, out double wz);
            const int L = 13; double s = VoxelPlanet.CubeEdge(L), margin = 0.5 * s, ceiling = 40 * s;
            var ground = FreeCameraRules.GroundBelow(p, L, new OVec(wx, 3e6, wz));
            // within the band: left exactly where it is
            var mid = new OVec(ground.X, ground.Y + 10 * s, ground.Z);
            var a = FreeCameraRules.KeepWithin(p, L, mid, margin, ceiling, out bool r1, out bool l1);
            Assert.False(r1); Assert.False(l1); Assert.Equal(mid.Y, a.Y);
            // above the ceiling: lowered straight down onto it (the same plan point)
            var high = new OVec(ground.X, ground.Y + 500 * s, ground.Z);
            var b = FreeCameraRules.KeepWithin(p, L, high, margin, ceiling, out bool r2, out bool l2);
            Assert.False(r2); Assert.True(l2);
            Assert.Equal(high.X, b.X); Assert.Equal(high.Z, b.Z);
            Assert.InRange(FreeCameraRules.HeightAboveGround(p, L, b), ceiling - 1e-3, ceiling + 1e-3);
            // under the ground: raised to the margin (the ceiling is not consulted)
            var low = new OVec(ground.X, ground.Y - 3 * s, ground.Z);
            var c = FreeCameraRules.KeepWithin(p, L, low, margin, ceiling, out bool r3, out bool l3);
            Assert.True(r3); Assert.False(l3);
            Assert.InRange(FreeCameraRules.HeightAboveGround(p, L, c), margin - 1e-3, margin + 1e-3);
            // no ceiling (not above the margin): KeepAbove's rule alone
            var d = FreeCameraRules.KeepWithin(p, L, high, margin, 0, out bool r4, out bool l4);
            Assert.False(r4); Assert.False(l4); Assert.Equal(high.Y, d.Y);
        }

        [Fact]
        public void Time_another_script_reports_lands_in_the_frame_whose_interval_holds_it()
        {
            VoxelFrameProbe.Recording = true;
            VoxelFrameProbe.Begin();                // (closes a frame an earlier test left open)
            VoxelFrameProbe.Take();                 //  and drops it
            VoxelFrameProbe.External(3.0);          // before the demo's End (a script run earlier in the frame)
            VoxelFrameProbe.End();
            VoxelFrameProbe.External(4.5);          // after it (a script run later in the same frame)
            VoxelFrameProbe.Begin();                // closes the first frame
            VoxelFrameProbe.External(-1.0);         // nothing negative is added
            VoxelFrameProbe.End();
            VoxelFrameProbe.Begin();
            VoxelFrameProbe.End();
            var frames = VoxelFrameProbe.Take();
            VoxelFrameProbe.Recording = false;
            Assert.Equal(2, frames.Count);
            Assert.Equal(7.5, frames[0].ExternalMs, 9);
            Assert.Equal(0.0, frames[1].ExternalMs, 9);
        }
    }
}
