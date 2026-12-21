using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3: the walker's behaviour with travel mode OFF, as one trace, so a change to VoxelWalker can be held to the walker as it was.
    /// LANE4X_WALKER_GOLDEN_WRITE=FILE writes the trace (made once, from the walker before the travel hooks); LANE4X_WALKER_GOLDEN=FILE
    /// compares against it, line by line. Without either the trace is only built.
    [Collection(VoxelTravelTestsAccess.Collection)] // one shared VoxelPlanet, whose caches are not thread-safe: never in parallel
    public class VoxelWalkerGoldenTraceTests
    {
        private static readonly Lazy<VoxelPlanet> Pilot = new Lazy<VoxelPlanet>(() => new VoxelPlanet());
        private static VoxelPlanet P => Pilot.Value;
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);

        private static string S(VoxelStep s) =>
            $"accepted {s.Accepted} arrived {s.Arrived} steps {s.StepsWalked} spent {s.SpentDm} costs [{string.Join(",", s.Costs)}] walked [{string.Join(" ", s.Walked)}] note '{s.Note}'";

        private static string F(List<VoxelTurnStop> stops, string none) =>
            none != null ? "none '" + none + "'" : string.Join(" ", stops.Select(t => $"[{t.Turn} #{t.PathIndex} {t.Cell} spent {t.SpentDm} left {t.LeftDm} budget {t.BudgetDm}]"));

        /// A level-0 cell `hops` links away from `from`, always taking the last link (the links are sorted, so this is fixed).
        private static VoxelCellId Hops(VoxelPlanet p, VoxelCellId from, int hops)
        {
            var at = from;
            for (int i = 0; i < hops; i++) { var links = p.LinksFrom(at); if (links.Count == 0) break; at = links[links.Count - 1].To; }
            return at;
        }

        internal static string Trace()
        {
            var sb = new StringBuilder();
            void Line(string s) => sb.Append(s).Append('\n');

            // 1. the pilot ball: 1 m walks, every early tier, a forecast, a cancel
            {
                var w = new VoxelWalker(P, P.FromBoardCell(StartBoardCell), 0);
                Line("pilot start: " + w.StateKey());
                var target = Hops(P, w.Position, 9);
                var plan = w.Plan(target);
                Line($"pilot plan to {target}: ok {plan.Ok} steps {plan.StepCount} cost {plan.CostDm} refusal '{plan.Refusal}'");
                foreach (long allowance in new long[] { 60, 600, 6000 }) Line($"pilot forecast at {allowance}: " + F(w.Forecast(plan, allowance, out string none), none));
                Line("issue: " + S(w.Issue(plan)) + " | " + w.StateKey());
                foreach (int tier in new[] { 0, 0, 1, 0, 2 }) { var s = w.AdvanceTurn(tier); Line($"turn at tier {tier}: " + S(s) + " | " + w.StateKey()); }
                var back = w.Plan(P.FromBoardCell(StartBoardCell));
                Line("issue back: " + S(w.Issue(back)) + " | " + w.StateKey());
                Line("order forecast at 60: " + F(w.OrderForecast(60, out string n2), n2));
                Line("cancel: " + w.Cancel() + " | " + w.StateKey());
                Line("cancel again: " + w.Cancel());
                Line("idle turn at tier 3: " + S(w.AdvanceTurn(3)) + " | " + w.StateKey());
            }

            // 2. the shipped body: a 1 m walk on the board, the 10 km level-10 order, the first island's level-17 order
            {
                var B = VoxelTravelTestsAccess.Body;
                var w = new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0);
                Line("body start: " + w.StateKey());
                var near = Hops(B, w.Position, 12);
                var p0 = w.Plan(near);
                Line($"body 1 m plan to {near}: ok {p0.Ok} steps {p0.StepCount} cost {p0.CostDm} refusal '{p0.Refusal}'");
                Line("issue: " + S(w.Issue(p0)) + " | " + w.StateKey());
                for (int i = 0; i < 4 && w.HasOrder; i++) Line("turn at tier 0: " + S(w.AdvanceTurn(0)) + " | " + w.StateKey());

                var (u, plan) = VoxelTravelTests.RealTenKmOrder(B);
                Line($"10 km plan: steps {plan.StepCount} cost {plan.CostDm} level {plan.RouteLevel} costs [{string.Join(",", plan.StepCosts)}]");
                foreach (int tier in new[] { 3, 4 }) Line($"forecast at tier {tier}: " + F(u.Forecast(plan, VoxelLedger.TurnBudgetDm(tier), out string none), none));
                Line("issue: " + S(u.Issue(plan)) + " | " + u.StateKey());
                foreach (int tier in new[] { 3, 3, 4 }) { if (!u.HasOrder) break; Line($"turn at tier {tier}: " + S(u.AdvanceTurn(tier)) + " | " + u.StateKey()); }
                for (int tier = 0; tier <= 7; tier++) Line($"idle turn at tier {tier}: " + S(u.AdvanceTurn(tier)) + " | " + u.StateKey());

                var (u2, plan2) = VoxelTravelTests.RealTenKmOrder(B);
                u2.AdvanceTurn(3);
                Line("10 km issued at the start of a tier-3 turn: " + S(u2.Issue(plan2)) + " | " + u2.StateKey());
                Line("order forecast at tier 3: " + F(u2.OrderForecast(VoxelLedger.TurnBudgetDm(3), out string n3), n3));
                Line("cancel mid-route: " + u2.Cancel() + " | " + u2.StateKey());

                var island = B.NearestCellAt(17, 2_097_152, B.GroundOver(17, 2_097_152, 917_504), 917_504, 4 * VoxelPlanet.CubeEdge(17));
                var w3 = new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0);
                var p3 = w3.Plan(island.Value);
                Line($"island plan to {island}: ok {p3.Ok} steps {p3.StepCount} cost {p3.CostDm}");
                Line("issue: " + S(w3.Issue(p3)) + " | " + w3.StateKey());
                Line("turn at tier 6: " + S(w3.AdvanceTurn(6)) + " | " + w3.StateKey());
            }
            return sb.ToString();
        }

        [Fact]
        public void The_walker_with_travel_off_matches_its_golden_trace()
        {
            string trace = Trace();
            Assert.Contains("arrived True", trace);
            string write = Environment.GetEnvironmentVariable("LANE4X_WALKER_GOLDEN_WRITE");
            if (!string.IsNullOrEmpty(write)) File.WriteAllText(write, trace);
            string golden = Environment.GetEnvironmentVariable("LANE4X_WALKER_GOLDEN");
            if (string.IsNullOrEmpty(golden)) return;
            var want = File.ReadAllText(golden).Split('\n');
            var got = trace.Split('\n');
            for (int i = 0; i < Math.Max(want.Length, got.Length); i++)
                Assert.True(i < want.Length && i < got.Length && want[i] == got[i],
                    $"line {i + 1} differs. Golden [{(i < want.Length ? want[i] : "(none)")}], now [{(i < got.Length ? got[i] : "(none)")}]");
        }
    }

    /// The shipped body, shared with the travel tests' loader.
    internal static class VoxelTravelTestsAccess
    {
        /// The xunit collection of every test class that uses Body: they run one after another, never in parallel.
        public const string Collection = "the shared scaled body";
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(() =>
        {
            string Resource(string path)
            {
                for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                {
                    string file = Path.Combine(dir.FullName, "LedgeRPG", "Assets", "_Project", "Resources", path);
                    if (File.Exists(file)) return File.ReadAllText(file);
                }
                throw new FileNotFoundException(path);
            }
            var data = VoxelAstronomy.Parse(Resource(VoxelAstronomy.ResourcePath + ".csv"), Resource(VoxelAstronomy.ConstantsResourcePath + ".json"), Resource(VoxelAstronomy.ProfileResourcePath + ".csv"));
            return VoxelPlanet.Scaled(data, true);
        });
        public static VoxelPlanet Body => Shared.Value;
    }
}
