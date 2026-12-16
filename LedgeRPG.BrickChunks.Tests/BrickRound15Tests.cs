using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 15 (owner: "we need to be able to re-center ourselves"; Amendment 1: "WASD for panning the camera makes more sense, with
    /// the middle mouse to turn/tilt as we have it now"; Amendment 2: "a live-action mode where the character can move smoothly
    /// along the path we've designated for them, without waiting for us to advance the turn"). The pan's arithmetic (BrickPan) on a
    /// pinhole camera like the demo's (60 degrees of vertical field, 16:9) at the demo's zoom distances, turns and tilts; the
    /// focus moved onto the ground along the line of sight (the demo's ReanchorFocus) in the orbit's own arithmetic (BrickOrbit);
    /// the movement mode (BrickLive) driving the real walker (BrickWalker) on the round-10 board; and that no view input reaches
    /// the walker.
    public class BrickRound15Tests
    {
        private readonly ITestOutputHelper _output;
        public BrickRound15Tests(ITestOutputHelper output) { _output = output; }

        private static readonly BrickWalkGrid Grid = new BrickWalkGrid(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());

        /// A pinhole camera: yaw about +y, pitch down from level (Unity's Euler(pitch, yaw, 0)), vertical field 60 degrees.
        private sealed class Cam
        {
            public double X, Y, Z, Yaw, Pitch, W = 1280, H = 720, FovDeg = 60;

            public (double x, double y, double z) Forward
            {
                get
                {
                    double t = Yaw * Math.PI / 180, p = Pitch * Math.PI / 180;
                    return (Math.Sin(t) * Math.Cos(p), -Math.Sin(p), Math.Cos(t) * Math.Cos(p));
                }
            }

            public (double x, double y, double z) Right
            {
                get
                {
                    double t = Yaw * Math.PI / 180;
                    return (Math.Cos(t), 0, -Math.Sin(t));
                }
            }

            public (double x, double y, double z) Up
            {
                get
                {
                    double t = Yaw * Math.PI / 180, p = Pitch * Math.PI / 180;
                    return (Math.Sin(t) * Math.Sin(p), Math.Cos(p), Math.Cos(t) * Math.Sin(p));
                }
            }

            /// Where a world point is drawn (pixels from the bottom left).
            public (double u, double v) Project(double x, double y, double z)
            {
                double tan = Math.Tan(FovDeg * Math.PI / 360);
                var f = Forward; var r = Right; var up = Up;
                double px = x - X, py = y - Y, pz = z - Z;
                double depth = px * f.x + py * f.y + pz * f.z;
                double sx = (px * r.x + py * r.y + pz * r.z) / depth, sy = (px * up.x + py * up.y + pz * up.z) / depth;
                return ((sx / (tan * W / H) + 1) * W / 2, (sy / tan + 1) * H / 2);
            }

            /// A camera looking at (fx, fy, fz) from `distance`, at this yaw and pitch (the demo's zoom poses look at the focus).
            public static Cam Looking(double fx, double fy, double fz, double distance, double yaw, double pitch)
            {
                var c = new Cam { Yaw = yaw, Pitch = pitch };
                var f = c.Forward;
                c.X = fx - f.x * distance; c.Y = fy - f.y * distance; c.Z = fz - f.z * distance;
                return c;
            }
        }

        // The demo's camera distances at x1, x2, x4, x8 .. x128 (round 14's ladder), its zoom pitches, and turns of the orbit.
        private static readonly double[] Distances = { 9.195, 17.656, 31.593, 63.186, 126.372, 252.744, 505.488, 1010.975 };
        private static readonly double[] Yaws = { 0, 37.5, 90, 180, 270 };
        private static readonly double[] Pitches = { 30, 60, 80, 88 };

        /// The camera's right and forward flattened onto the ground, as the demo passes them to KeyDelta (forward: the camera's up
        /// when it looks straight down).
        private static (double rx, double rz, double fx, double fz) Axes(Cam cam)
        {
            var r = cam.Right; var f = cam.Forward;
            if (Math.Abs(f.y) > 0.999) f = cam.Up;
            return (r.x, r.z, f.x, f.z);
        }

        [Fact]
        public void Conformance_WASDPanAlongTheView_FromEveryTurnAndTilt_WAwayFromTheViewer()
        {
            int cases = 0;
            foreach (double yaw in Yaws)
                foreach (double pitch in Pitches.Concat(new[] { 89.99 }))
                {
                    var cam = Cam.Looking(0, 1, 0, 63.186, yaw, pitch);
                    var (rx, rz, fx, fz) = Axes(cam);
                    double rl = Math.Sqrt(rx * rx + rz * rz), fl = Math.Sqrt(fx * fx + fz * fz);
                    foreach (var (key, right, forward) in new[] { ("W", 0.0, 1.0), ("S", 0.0, -1.0), ("D", 1.0, 0.0), ("A", -1.0, 0.0) })
                    {
                        var (dx, dz) = BrickPan.KeyDelta(rx, rz, fx, fz, right, forward, 63.186, 0.25);
                        double alongForward = (dx * fx + dz * fz) / fl, alongRight = (dx * rx + dz * rz) / rl;
                        double pace = BrickPan.KeyPaceOfDistance * 63.186 * 0.25;
                        Assert.Equal(forward * pace, alongForward, 9);
                        Assert.Equal(right * pace, alongRight, 9);
                        // W moves the focus (and the camera) the way the camera looks, on the ground: the view goes away from the viewer.
                        if (key == "W") Assert.True(dx * cam.Forward.x + dz * cam.Forward.z > 0 || pitch > 89, $"yaw {yaw}, pitch {pitch}: W goes the way the camera looks");
                        cases++;
                    }
                }
            _output.WriteLine($"{cases} key presses (5 turns x 5 tilts x W/A/S/D): each moved the focus exactly along the camera's own forward or right, flattened");
        }

        [Fact]
        public void Conformance_WASDCrossTheSameShareOfTheScreen_AtEveryZoom()
        {
            var pixels = new List<double>();
            foreach (double d in Distances)
            {
                var cam = Cam.Looking(500, 1, 500, d, 30, 60);
                var before = cam.Project(500, 1, 500);
                var (rx, rz, fx, fz) = Axes(cam);
                var (dx, dz) = BrickPan.KeyDelta(rx, rz, fx, fz, 1, 0, d, 0.5); // D held half a second
                cam.X += dx; cam.Z += dz;                                     // the camera moves with the focus
                var after = cam.Project(500, 1, 500);
                pixels.Add(Math.Sqrt((after.u - before.u) * (after.u - before.u) + (after.v - before.v) * (after.v - before.v)));
            }
            _output.WriteLine("D held 0.5 s: the old focus moves across the screen by (px), x1 .. x128: " + string.Join(", ", pixels.Select(p => p.ToString("0.000"))));
            foreach (double p in pixels) Assert.InRange(p, pixels[0] * (1 - 1e-9), pixels[0] * (1 + 1e-9));
            Assert.InRange(pixels[0], 100, 600); // a sensible pace: a few hundred pixels a second on a 720-line screen
            Assert.Equal((0.0, 0.0), BrickPan.KeyDelta(1, 0, 0, 1, 0, 0, 10, 1));
        }

        [Fact]
        public void Conformance_TheLineOfSightMeetsTheGroundAtTheFocus_AndARayThatMissesMovesNothing()
        {
            foreach (double d in Distances)
                foreach (double yaw in Yaws)
                    foreach (double pitch in Pitches)
                    {
                        var cam = Cam.Looking(120.5, 6.0, -40.25, d, yaw, pitch);
                        var f = cam.Forward;
                        Assert.True(BrickPan.PlaneHit(cam.X, cam.Y, cam.Z, f.x, f.y, f.z, 6.0, 1e9, out double hx, out double hz));
                        Assert.Equal(120.5, hx, 6);
                        Assert.Equal(-40.25, hz, 6);
                    }
            Assert.False(BrickPan.PlaneHit(0, 10, 0, 0, 0.2, 1, 1, 1e9, out _, out _));          // looking up
            Assert.False(BrickPan.PlaneHit(0, 10, 0, 0, 0, 1, 1, 1e9, out _, out _));            // level
            Assert.False(BrickPan.PlaneHit(0, -5, 0, 0, -1, 0, 1, 1e9, out _, out _));           // below the plane, looking down
            Assert.False(BrickPan.PlaneHit(0, 10, 0, 0, -0.01, 1, 1, 100, out _, out _));        // near the horizon: 900 away, reach 100
            Assert.True(BrickPan.PlaneHit(0, 10, 0, 0, -1, 0, 1, 100, out double x, out double z));
            Assert.Equal(0, x, 12);
            Assert.Equal(0, z, 12);
        }

        /// The demo's camera (review fix, Codex 1 / AGY 1), in the orbit's own arithmetic (BrickOrbit.Apply is the demo's quaternion):
        /// the zoom pose B looks along f at its home aim A (on home's plane); the focus is F = A + pan (pan 3D); the camera is
        /// F + q(B - A): the zoom pose's own offset from the focus, turned.
        private static (double x, double y, double z) Camera((double x, double y, double z) b, (double x, double y, double z) a,
                                                              (double x, double y, double z) focus, double yaw, double tilt)
        {
            var o = BrickOrbit.Apply(b.x - a.x, b.y - a.y, b.z - a.z, yaw, tilt);
            return (focus.x + o.x, focus.y + o.y, focus.z + o.z);
        }

        [Fact]
        public void Conformance_TheCameraKeepsTheZoomPosesOffsetFromTheFocus_AnElevatedFocusIsAlwaysInFrontAndBelow_AndTheSettleIsADolly()
        {
            // The zoom poses at x1, x2 (60 degrees down) and x4 .. x128 (80 down), at their round-14 distances, over home's plane y = 1.
            var poses = new List<((double, double, double) b, (double, double, double) a, (double, double, double) f, double d)>();
            foreach (var (d, pitch) in new[] { (9.195, 60.0), (17.656, 60.0), (31.593, 80.0), (63.186, 80.0), (252.744, 80.0), (1010.975, 80.0) })
            {
                double p = pitch * Math.PI / 180;
                var f = (0.0, -Math.Sin(p), Math.Cos(p));
                var a = (3.0, 1.0, 5.0);
                poses.Add(((a.Item1 - f.Item1 * d, a.Item2 - f.Item2 * d, a.Item3 - f.Item3 * d), a, f, d));
            }
            int cases = 0;
            foreach (var (b, a, f, d) in poses)
                foreach (double focusY in new[] { 1.0, 6.0, 39.0, 200.0 })
                    foreach (double yaw in new[] { 0.0, 35.0, -120.0 })
                        foreach (double tilt in new[] { 0.0, -10.0, 8.0 })
                        {
                            var focus = (1216.0, focusY, 1216.0);
                            var c = Camera(b, a, focus, yaw, tilt);
                            var look = BrickOrbit.Apply(f.Item1, f.Item2, f.Item3, yaw, tilt);
                            // The focus is in front of the camera at the pose's own distance, and below it: never behind, never above.
                            double ahead = (focus.Item1 - c.Item1) * look.x + (focus.Item2 - c.Item2) * look.y + (focus.Item3 - c.Item3) * look.z;
                            Assert.Equal(d, ahead, 6);
                            Assert.True(c.Item2 > focusY, $"camera above the focus (y {c.Item2} over {focusY})");
                            // The settle: the focus moved along the line of sight by s; the camera moves with it, so the line of sight
                            // still passes through the same ground point G (the middle of the view stays on it).
                            double s = 4.25;
                            var g = (focus.Item1 + look.x * 10, focus.Item2 + look.y * 10, focus.Item3 + look.z * 10);
                            var focus2 = (focus.Item1 + look.x * s, focus.Item2 + look.y * s, focus.Item3 + look.z * s);
                            var c2 = Camera(b, a, focus2, yaw, tilt);
                            var toG = (g.Item1 - c2.Item1, g.Item2 - c2.Item2, g.Item3 - c2.Item3);
                            // Its distance from the line of sight: |toG x look| (look is a unit vector).
                            double cx = toG.Item2 * look.z - toG.Item3 * look.y, cy = toG.Item3 * look.x - toG.Item1 * look.z, cz = toG.Item1 * look.y - toG.Item2 * look.x;
                            double off = Math.Sqrt(cx * cx + cy * cy + cz * cz);
                            Assert.True(off < 1e-9 * Math.Max(1, d), $"the ground point stays on the line of sight ({off})");
                            cases++;
                        }
            _output.WriteLine($"{cases} views (6 zoom poses x 4 focus heights up to 200 x 3 turns x 3 tilts): the focus in front at the pose's distance and below the camera; the settle a dolly");
        }

        [Fact]
        public void Conformance_TheFocusStaysInTheWorld_AndTheGroundIsResampledOnlyOnceItHasMovedAQuarterAway()
        {
            Assert.Equal((-1600.0, 1602.0), BrickPan.Clamp(-5000, 9000, -1600, 1602, -1600, 1602));
            Assert.Equal((10.0, -20.0), BrickPan.Clamp(10, -20, -1600, 1602, -1600, 1602));
            double half = 384;
            Assert.False(BrickPan.NeedsResample(96, -96, 0, 0, half));
            Assert.True(BrickPan.NeedsResample(96.001, 0, 0, 0, half));
            Assert.True(BrickPan.NeedsResample(0, -96.001, 0, 0, half));
        }

        // ------------------------------------------------------------------ the movement mode (Amendment 2)

        [Fact]
        public void Conformance_TurnBasedNeverAdvancesByItself_LiveOnlyAtAStopWithAnOrderLeft_AndAStallWaits()
        {
            foreach (bool hasOrder in new[] { false, true })
                foreach (bool walking in new[] { false, true })
                    foreach (bool stalled in new[] { false, true })
                    {
                        Assert.False(BrickLive.ShouldAdvance(MoveMode.TurnBased, hasOrder, walking, stalled));
                        Assert.Equal(hasOrder && !walking && !stalled, BrickLive.ShouldAdvance(MoveMode.Live, hasOrder, walking, stalled));
                    }
            var here = new WalkCell(new BrickChunk(1, 7), 1);
            Assert.True(BrickLive.Stalled(new OrderStep(null, new[] { here }, 0, false, true, "waits"), hasOrder: true));
            Assert.False(BrickLive.Stalled(new OrderStep(null, new[] { here, here }, 10, false, true, "stopped"), hasOrder: true));
            Assert.False(BrickLive.Stalled(new OrderStep(null, new[] { here }, 0, true, true, "arrived"), hasOrder: false));
            Assert.Equal(MoveMode.Live, BrickLive.Toggle(MoveMode.TurnBased));
            Assert.Equal(MoveMode.TurnBased, BrickLive.Toggle(MoveMode.Live));
            Assert.NotEqual(BrickLive.Describe(MoveMode.Live), BrickLive.Describe(MoveMode.TurnBased));
            Assert.Contains("L:", BrickLive.Describe(MoveMode.Live));
            Assert.Contains(BrickControls.EndTurnKey, BrickLive.Describe(MoveMode.TurnBased)); // round 19: Enter (was Space)
        }

        /// The walker's whole observable state.
        private static string State(BrickWalker w) =>
            $"{w.Position} spent {w.SpentTenths} steps {w.Steps} moves {w.Moves} turn {w.Turn} tier {w.TurnTier} left {w.RemainingTenths}/{w.TurnAllowanceTenths} " +
            $"order [{string.Join(" ", w.OrderPath)}] issued {w.OrdersIssued} arrived {w.OrdersArrived} cancelled {w.OrdersCancelled}";

        /// A start and a destination on the board whose order takes at least three turns from a whole turn (the most turns found,
        /// then the first in the grid's order: deterministic).
        private static (WalkCell start, WalkCell dest, int turns) ThreeTurnOrder()
        {
            var cells = Grid.Cells.OrderBy(c => c.Column.Column).ThenBy(c => c.Column.Row).ThenBy(c => c.Floor).ToList();
            (WalkCell, WalkCell, int) best = default;
            foreach (var start in cells.Take(60))
            {
                var w = new BrickWalker(Grid, start);
                foreach (var dest in cells)
                {
                    var plan = w.Plan(dest);
                    if (plan.Kind != WalkPlanKind.TooFar) continue;
                    int turns = TurnForecast.For(Grid, plan, w.RemainingTenths).Turns;
                    if (turns > best.Item3) best = (start, dest, turns);
                    if (turns >= 3) return (start, dest, turns);
                }
            }
            return best;
        }

        /// The demo's frame loop, reduced to what moves an order on: each frame, in live mode, BrickLive decides whether the
        /// next turn starts (the demo's walk animation is over by the next frame here); a turn that walked nothing stops it.
        private static List<OrderStep> RunFrames(BrickWalker w, MoveMode mode, int frames, ref bool stalled)
        {
            var steps = new List<OrderStep>();
            for (int i = 0; i < frames; i++)
            {
                if (!BrickLive.ShouldAdvance(mode, w.HasOrder, walking: false, stalled)) continue;
                var step = w.AdvanceTurn(0);
                stalled = BrickLive.Stalled(step, w.HasOrder);
                steps.Add(step);
            }
            return steps;
        }

        [Fact]
        public void Conformance_TheSameRouteWalkedInBothModes_SameStopsAndMovement_ArrivedOnce_LiveWithNoSpace()
        {
            var (start, dest, turns) = ThreeTurnOrder();
            Assert.True(turns >= 3, $"a board order of at least three turns ({start} -> {dest}: {turns})");

            // Turn-based: the click, then a Space per turn (AdvanceTurn), until it arrives.
            var tb = new BrickWalker(Grid, start);
            var first = tb.Issue(dest);
            var tbStops = new List<WalkCell> { tb.Position };
            bool stalled = false;
            Assert.Empty(RunFrames(tb, MoveMode.TurnBased, 50, ref stalled)); // turn-based: nothing moves on by itself
            int spaces = 0;
            while (tb.HasOrder && spaces < 10) { tb.AdvanceTurn(0); tbStops.Add(tb.Position); spaces++; }

            // Live: the same click, then frames only: no Space.
            var live = new BrickWalker(Grid, start);
            live.Issue(dest);
            var liveStops = new List<WalkCell> { live.Position };
            stalled = false;
            foreach (var step in RunFrames(live, MoveMode.Live, 50, ref stalled)) liveStops.Add(step.Walked[step.Walked.Count - 1]);

            _output.WriteLine($"{start} -> {dest}, {turns} turns: turn-based stops {string.Join(" ", tbStops)} ({spaces} Spaces); live stops {string.Join(" ", liveStops)}");
            Assert.Equal(tbStops, liveStops);
            Assert.Equal(State(tb), State(live));
            Assert.Equal(1, live.OrdersArrived);
            Assert.Equal(turns - 1, spaces);
            Assert.Equal(first.Plan.CostTenths, live.SpentTenths);
            Assert.False(stalled);
        }

        [Fact]
        public void Conformance_SwitchingModesMidOrder_PreservesPositionProgressAndMovement_NoRefill_ArrivesOnce()
        {
            var (start, dest, turns) = ThreeTurnOrder();
            Assert.True(turns >= 3);
            // The reference: turn-based all the way (the click and a Space per turn).
            var reference = new BrickWalker(Grid, start);
            reference.Issue(dest);
            var referenceAfterStop2 = "";
            for (int i = 0; reference.HasOrder; i++) { reference.AdvanceTurn(0); if (i == 0) referenceAfterStop2 = State(reference); }

            var w = new BrickWalker(Grid, start);
            w.Issue(dest);                                     // turn-based: leg 1, then it waits at stop 1
            bool stalled = false;
            var mode = MoveMode.TurnBased;
            Assert.Empty(RunFrames(w, mode, 20, ref stalled));
            string atStop1 = State(w);
            mode = BrickLive.Toggle(mode);                     // L at stop 1: the switch itself touches nothing
            Assert.Equal(atStop1, State(w));
            var moved = RunFrames(w, mode, 1, ref stalled);    // the next frame: live starts the next turn, Space's own
            Assert.Single(moved);
            Assert.Equal(referenceAfterStop2, State(w));      // exactly where one Space would have put it: no refill, no second charge
            mode = BrickLive.Toggle(mode);                     // L mid-leg (the walker's leg is already committed): touches nothing
            string afterSwitchBack = State(w);
            Assert.Empty(RunFrames(w, mode, 20, ref stalled)); // turn-based again: it waits at stop 2
            Assert.Equal(afterSwitchBack, State(w));
            while (w.HasOrder) w.AdvanceTurn(0);               // Space to arrive
            Assert.Equal(State(reference), State(w));
            Assert.Equal(1, w.OrdersArrived);
        }

        [Fact]
        public void Conformance_ACancelInLiveMode_StopsTheOrder_NoTurnPassesAfterIt_NothingRefunded()
        {
            var (start, dest, turns) = ThreeTurnOrder();
            Assert.True(turns >= 3);
            var w = new BrickWalker(Grid, start);
            w.Issue(dest);                                       // live: the click walks leg 1
            var atStop1 = (w.Position, w.SpentTenths, w.Steps, w.Moves, w.Turn, w.RemainingTenths);
            Assert.True(w.CancelOrder());                        // Esc / right-click (the demo's CancelOrder)
            bool stalled = false;
            Assert.Empty(RunFrames(w, MoveMode.Live, 50, ref stalled)); // no order: live mode starts no turn
            Assert.False(w.HasOrder);
            Assert.Equal(1, w.OrdersCancelled);
            Assert.Equal(0, w.OrdersArrived);
            Assert.Equal(atStop1, (w.Position, w.SpentTenths, w.Steps, w.Moves, w.Turn, w.RemainingTenths)); // nothing refunded or spent
        }

        [Fact]
        public void Conformance_ViewInputsSpendNothing_ThePanAndOrbitArithmeticNeverTouchesTheWalker()
        {
            // Structural: what BrickPan and BrickOrbit take and give is numbers (and BrickOrbit's own angles): no walker, world,
            // cell, order or plan can reach them.
            var gameTypes = new[] { typeof(BrickWalker), typeof(IWalkWorld), typeof(WalkCell), typeof(OrderStep), typeof(WalkPlan), typeof(BrickChunk) };
            foreach (var type in new[] { typeof(BrickPan), typeof(BrickOrbit) })
                foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var used = m.GetParameters().Select(p => p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType).Append(m.ReturnType);
                    foreach (var t in used)
                        Assert.DoesNotContain(t, gameTypes);
                }
            // Behavioural: an order waiting; every view operation many times over; the walker exactly as it was.
            var (start, dest, _) = ThreeTurnOrder();
            var w = new BrickWalker(Grid, start);
            w.Issue(dest);
            string before = State(w);
            var orbit = new BrickOrbit();
            for (int i = 0; i < 200; i++)
            {
                BrickPan.KeyDelta(1, 0, 0, 1, i % 3 - 1, (i / 3) % 3 - 1, 50 + i, 0.016);
                BrickPan.Clamp(i * 40.0, -i * 40.0, -1600, 1602, -1600, 1602);
                BrickPan.NeedsResample(i, -i, 0, 0, 384);
                BrickPan.PlaneHit(0, 30, 0, 0.1, -1, 0.3, i * 0.1, 1e9, out _, out _);
                orbit.Turn(i % 2 == 0 ? BrickOrbit.KeyTurnDeg : -BrickOrbit.DragDegPerPixel * 7, i % 5 == 0 ? BrickOrbit.KeyTiltDeg : 0, 60, 60);
                if (i % 50 == 0) orbit.Reset();
            }
            Assert.Equal(before, State(w));
        }
    }
}
