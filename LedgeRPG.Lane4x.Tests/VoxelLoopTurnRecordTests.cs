using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3 (narrow 4X loop), slice 2: the turn-by-turn record, made by playing the self-test's own script against the real rules and
    /// written by the program, never by hand. The test makes the record and checks it on every run; it writes a file only when the
    /// environment variable below names one. .NET ONLY: it says nothing about Unity, and the record says so itself.
    public class VoxelLoopTurnRecordTests
    {
        /// The file to write the record to. Unset or empty: nothing is written anywhere.
        public const string PathVariable = "LANE4X_TURN_RECORD";

        private const string Command = "dotnet test LedgeRPG.Lane4x.Tests/LedgeRPG.Lane4x.Tests.csproj --no-restore -p:UnityPluginsPath=obj/plugins/ --filter FullyQualifiedName~VoxelLoopTurnRecordTests";

        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(() => new VoxelPlanet());
        private static VoxelPlanet P => Shared.Value;

        private static string Make(string path)
        {
            var sb = new StringBuilder();
            void Line(string s = "") => sb.Append(s).Append('\n');

            Line("LANE 3 (narrow 4X loop), slice 2: TURN-BY-TURN RECORD");
            Line("Written by the program: VoxelLoopTurnRecordTests in LedgeRPG.Lane4x.Tests, under " + RuntimeInformation.FrameworkDescription + ", not by hand.");
            Line("THIS IS .NET EXECUTION ONLY. IT IS NOT A UNITY SELF-TEST RUN: no Unity, no player, no frame, no key press.");
            Line("To write it again, from the root of the checkout, in a POSIX shell, after one restore:");
            Line("  " + PathVariable + "=\"" + (string.IsNullOrEmpty(path) ? "<the file to write>" : path) + "\" " + Command);
            Line("(the -p switch keeps the build from rewriting the committed plugin DLL)");
            Line();
            Line("BOTH SCALINGS BELOW ARE PLACEHOLDERS. Q-3 IS OPEN. NEITHER IS A PROPOSAL AND NEITHER IS CANON.");
            Line("The names (site, stock, level, Invest, Draw) and the costs are placeholders too.");
            Line("The inputs are VoxelLoopSelfTestPlan.Script, the same for both. The unit's turns end through VoxelWalker.AdvanceTurn.");
            Line("Sites read level/stock/banked. \"Open\" is the decision each site is waiting for: Invest or Draw, one of them, once a turn.");

            var banked = new long[VoxelLoopSelfTestPlan.Cases.Count]; var seconds = new long[banked.Length];
            for (int c = 0; c < banked.Length; c++)
            {
                var plan = VoxelLoopSelfTestPlan.Cases[c];
                var unit = new VoxelWalker(P, P.FromBoardCell(new WalkCell(new BrickChunk(1, 0), 2)), 0);
                var run = new LoopPlanRun(plan, P, unit);
                Line();
                Line("=== scaling " + plan.Scaling + " (PLACEHOLDER, injected); raising a site from level L costs " + plan.InvestCostUnit + " x L ===");
                Line(plan.Scaling == nameof(LoopYields.PerSimulatedSecond) ? "    a turn produces its simulated seconds x level, so its tier decides how much"
                                                                           : "    a turn produces its level, so its tier and its length change nothing");
                Line("    site 1 at " + run.Loop.Sites[0].Cell + ", where the unit stands; site 2 at " + run.Loop.Sites[1].Cell + ", a step away");
                Line();
                while (run.Next(out var input))
                {
                    LoopPlanRow row;
                    if (input.Kind == LoopInputKind.EndTurn)
                    {
                        int began = unit.TurnTier;
                        unit.AdvanceTurn(VoxelLedger.TierAt(input.CameraLevel));
                        row = run.TurnEnded(began);
                        Line($"turn {row.turn} ENDS  step {row.step,2}  {row.input}: a tier-{row.endedTier} turn, {VoxelLedger.TurnSeconds(row.endedTier)} s; the sites produced {row.amount}");
                        Line($"             sites {row.sites}");
                        Line($"             clocks: unit {row.unitSeconds} s, loop {row.loopSeconds} s -> {(row.unitSeconds == row.loopSeconds ? "AGREE" : "DISAGREE")}");
                        Line($"turn {run.Loop.Turn} opens, tier {unit.TurnTier}");
                        for (int s = 0; s < run.Loop.Sites.Count; s++) Line($"             open at site {s + 1}: {VoxelLoopPanel.Pending(run.Loop, run.Loop.Sites[s])}");
                    }
                    else
                    {
                        row = run.PlayAction();
                        Line($"             step {row.step,2}  {row.input}: {(row.taken ? "TAKEN, " + row.amount + " (" + row.note + ")" : "REFUSED (" + row.note + ")")}");
                        Line($"             sites {row.sites}{(row.changedUnit ? "  THE UNIT CHANGED" : "")}");
                    }
                }
                banked[c] = run.Loop.TotalBanked(); seconds[c] = run.Loop.AccruedSeconds;

                Line();
                Line("    the panel after the last input, word for word:");
                var panel = new VoxelLoopPanel(plan.Scaling);
                panel.Refresh(run.Loop, unit);
                foreach (string l in panel.Lines) Line("      | " + l);
                Line();
                Line("    the verdict (VoxelLoopSelfTestPlan.Evaluate):");
                foreach (var k in VoxelLoopSelfTestPlan.Evaluate(plan, run.Rows)) Line($"      {(k.pass ? "PASS" : "FAIL")}  {k.name}: {k.detail}");
            }

            Line();
            Line("=== the two side by side ===");
            for (int c = 0; c < banked.Length; c++)
                Line($"    {VoxelLoopSelfTestPlan.Cases[c].Scaling}: {VoxelLoopSelfTestPlan.Script.Count} inputs, {seconds[c]} s of simulated time, {banked[c]} banked, at an invest cost of {VoxelLoopSelfTestPlan.Cases[c].InvestCostUnit} a level");
            Line("    The inputs and the time are the same. The totals are not a fair race between the two: the costs differ as well.");
            Line("    What a turn should be worth is Q-3, and this record does not answer it.");
            return sb.ToString();
        }

        private static bool WriteIfAsked(string path, string text)
        {
            if (string.IsNullOrEmpty(path)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return true;
        }

        [Fact]
        public void The_record_plays_both_placeholders_turn_by_turn_comes_out_the_same_every_time_and_is_written_when_asked()
        {
            string path = Environment.GetEnvironmentVariable(PathVariable);
            string record = Make(path);
            Assert.Equal(record, Make(path));

            string[] lines = record.Split('\n');
            Assert.Contains("THIS IS .NET EXECUTION ONLY. IT IS NOT A UNITY SELF-TEST RUN", record);
            Assert.Contains("Q-3 IS OPEN. NEITHER IS A PROPOSAL AND NEITHER IS CANON.", record);
            Assert.Contains("--filter FullyQualifiedName~" + nameof(VoxelLoopTurnRecordTests), record);
            foreach (string scaling in new[] { "PerSimulatedSecond", "PerTurnFlat" })
                Assert.Equal(1, lines.Count(l => l.StartsWith("=== scaling " + scaling + " (PLACEHOLDER, injected)")));
            // per case: 5 turns, each with the two clocks compared; 9 actions, taken or refused; 6 checks
            Assert.Equal(10, lines.Count(l => l.EndsWith("-> AGREE")));
            Assert.DoesNotContain("DISAGREE", record);
            Assert.Equal(18, lines.Count(l => l.Contains(": TAKEN, ") || l.Contains(": REFUSED (")));
            Assert.Equal(5, lines.Count(l => l.Contains(": REFUSED (")));
            Assert.Contains(lines, l => l.Contains("invest at site 2: REFUSED (needs 12, has 6)"));
            Assert.Contains(lines, l => l.Contains(": Invest 12 or Draw 12"));
            Assert.Equal(12, lines.Count(l => l.StartsWith("      PASS  ")));
            Assert.DoesNotContain("FAIL", record);
            Assert.DoesNotContain("THE UNIT CHANGED", record);
            Assert.Contains("    PerSimulatedSecond: 14 inputs, 138 s of simulated time, 414 banked, at an invest cost of 12 a level", lines);
            Assert.Contains("    PerTurnFlat: 14 inputs, 138 s of simulated time, 9 banked, at an invest cost of 2 a level", lines);

            Assert.Equal(!string.IsNullOrEmpty(path), WriteIfAsked(path, record));
        }

        [Fact]
        public void Without_a_path_nothing_is_written()
        {
            Assert.False(WriteIfAsked(null, "x"));
            Assert.False(WriteIfAsked("", "x"));
        }
    }
}
