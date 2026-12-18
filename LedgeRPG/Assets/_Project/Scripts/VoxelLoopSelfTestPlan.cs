using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Magi.LedgeRPG
{
    // LANE 3 (narrow 4X loop), slice 2: the in-player self-test's SCRIPT, what each of its inputs must do, the recording of a run and the
    // verdict on it. Pure C#, no UnityEngine: all of it is tested in .NET with the Editor closed, which leaves VoxelLoopSelfTest a thin
    // driver. The .NET tests play the same script through the same LoopPlanRun; only how a turn gets ended differs.
    //
    // PROVISIONAL, like VoxelLoop: every name is a placeholder, and the script is judged under BOTH placeholder scalings because which of
    // them is right, if either, is Q-3, the owner's open question. The costs here are the script's own, chosen so that a few turns are
    // enough to reach both halves of the decision. None of them is a proposal.

    /// What one queued input asks for.
    public enum LoopInputKind : byte { EndTurn = 0, Invest = 1, Draw = 2 }

    /// One queued input.
    public readonly struct LoopInput
    {
        public readonly LoopInputKind Kind;
        /// EndTurn: the camera level the turn is ended at. It sets the NEXT turn's tier (VoxelLedger.TierAt), never the ending one's.
        public readonly int CameraLevel;
        /// Invest, Draw: which site, counted from 1 in the order they were founded. 0 for an end of turn.
        public readonly int Site;

        private LoopInput(LoopInputKind kind, int cameraLevel, int site) { Kind = kind; CameraLevel = cameraLevel; Site = site; }
        public static LoopInput EndTurn(int cameraLevel) => new LoopInput(LoopInputKind.EndTurn, cameraLevel, 0);
        public static LoopInput Invest(int site) => new LoopInput(LoopInputKind.Invest, -1, site);
        public static LoopInput Draw(int site) => new LoopInput(LoopInputKind.Draw, -1, site);

        public override string ToString() =>
            Kind == LoopInputKind.EndTurn ? "end the turn at k " + CameraLevel.ToString(CultureInfo.InvariantCulture)
            : (Kind == LoopInputKind.Invest ? "invest at site " : "draw at site ") + Site.ToString(CultureInfo.InvariantCulture);
    }

    /// What one input must do. Written out by hand beside the script, never computed from VoxelLoop: it is what VoxelLoop is held to.
    public readonly struct LoopExpected
    {
        /// Null: the input is taken. Otherwise it is refused, and the recorded reason must hold these words.
        public readonly string Refusal;
        /// EndTurn: the stock that turn produced over all sites. Invest: the stock spent. Draw: the stock banked. Refused: 0.
        public readonly long Amount;
        /// Every site afterwards, "level/stock/banked", in the order they were founded.
        public readonly string Sites;

        private LoopExpected(string refusal, long amount, string sites) { Refusal = refusal; Amount = amount; Sites = sites; }
        public static LoopExpected Taken(long amount, string sites) => new LoopExpected(null, amount, sites);
        public static LoopExpected Refused(string because, string sites) => new LoopExpected(because, 0, sites);
    }

    /// The script under one placeholder scaling, with what it must do there.
    public sealed class LoopPlanCase
    {
        /// The scaling's name in LoopYields, which is also what the panel shows.
        public string Scaling { get; }
        public LoopYieldRule Rule { get; }
        public long InvestCostUnit { get; }
        public IReadOnlyList<LoopInput> Script { get; }
        public IReadOnlyList<LoopExpected> Expected { get; }

        public LoopPlanCase(string scaling, LoopYieldRule rule, long investCostUnit, IReadOnlyList<LoopInput> script, IReadOnlyList<LoopExpected> expected)
        {
            if (script.Count != expected.Count) throw new ArgumentException("every input needs its expected outcome, and only its own");
            Scaling = scaling; Rule = rule; InvestCostUnit = investCostUnit; Script = script; Expected = expected;
        }
    }

    /// One input as it was played. Plain public fields, so the player's JSON report can hold the rows as they are.
    [Serializable]
    public sealed class LoopPlanRow
    {
        public int step;             // its place in the script, from 1
        public string input;         // LoopInput's own words
        public int turn;             // the loop's turn when it was played
        public int site;             // 0 for an end of turn
        public int endedTier = -1;   // an end of turn: the tier of the turn that ended
        public bool taken;           // false: refused, and note says why
        public long amount;
        public string note = "";
        public string sites = "";    // every site afterwards, "level/stock/banked"
        public long loopSeconds;     // the loop's clock afterwards
        public long unitSeconds;     // the unit's clock afterwards, counted from the start of the run
        public bool changedUnit;     // an action altered the unit: never allowed
    }

    /// One line of the verdict.
    [Serializable]
    public sealed class LoopPlanCheck { public string name; public bool pass; public string detail; }

    /// Plays a case's inputs in order against a loop of its own and records every one. It never ends a turn itself. Whoever runs it does
    /// that (a test through VoxelWalker.AdvanceTurn, the self-test through the Enter key) and then reports the turn that ended. The unit
    /// is only read.
    public sealed class LoopPlanRun
    {
        private readonly Queue<LoopInput> _queue;
        private readonly VoxelWalker _unit;
        private readonly long _unitClockAtStart;
        private readonly List<LoopPlanRow> _rows = new List<LoopPlanRow>();

        public VoxelLoop Loop { get; }
        public IReadOnlyList<LoopPlanRow> Rows => _rows;
        /// Inputs still queued.
        public int Waiting => _queue.Count;
        /// Null when both sites were founded. Otherwise why not, and the run must not be played.
        public string Problem { get; }

        /// Site 1 is founded where the unit stands, site 2 on a cell it could step to next: real cells, whichever body is loaded.
        public LoopPlanRun(LoopPlanCase plan, VoxelPlanet planet, VoxelWalker unit)
        {
            _queue = new Queue<LoopInput>(plan.Script);
            _unit = unit;
            _unitClockAtStart = unit.SimulatedSeconds;
            Loop = new VoxelLoop(planet, plan.Rule) { InvestCostUnit = plan.InvestCostUnit };
            var first = Loop.FoundWhereStanding(unit, out _);
            var next = NextCell(planet, unit.Position);
            if (!first.Ok) Problem = "site 1: " + first.Note;
            else if (!next.HasValue) Problem = "site 2: no cell to step to from " + unit.Position;
            else
            {
                var second = Loop.Found(next.Value, out _);
                if (!second.Ok) Problem = "site 2: " + second.Note;
            }
        }

        /// The lowest, in VoxelCellId's own order, of the cells one step from this one. Null when there is none.
        public static VoxelCellId? NextCell(VoxelPlanet planet, VoxelCellId from)
        {
            VoxelCellId? best = null;
            foreach (var link in planet.LinksFrom(from))
                if (link.To != from && (!best.HasValue || link.To.CompareTo(best.Value) < 0)) best = link.To;
            return best;
        }

        /// The next input, left in the queue. False when the queue is empty.
        public bool Next(out LoopInput input)
        {
            bool any = _queue.Count > 0;
            input = any ? _queue.Peek() : default;
            return any;
        }

        /// Takes the next input when it is an action: applied to the loop and recorded, taken or refused. When the queue is empty, or a turn
        /// has to end first, it returns null and touches nothing.
        public LoopPlanRow PlayAction()
        {
            if (!Next(out var input) || input.Kind == LoopInputKind.EndTurn) return null;
            _queue.Dequeue();
            int turn = Loop.Turn;
            string unitBefore = _unit.StateKey();
            LoopSite site = input.Site >= 1 && input.Site <= Loop.Sites.Count ? Loop.Sites[input.Site - 1] : null;
            LoopOutcome did = input.Kind == LoopInputKind.Invest ? Loop.Invest(site) : Loop.Draw(site);
            var row = Record(input, turn, did.Ok, did.Amount, did.Note);
            row.changedUnit = _unit.StateKey() != unitBefore;
            return row;
        }

        /// Takes the next input when it is an end of turn. The unit's turn HAS ended by now; `endedTier` is the tier it was begun at
        /// (VoxelWalker.TurnTier, read before the end: afterwards it is already the next turn's). The loop is told once. When the queue
        /// is empty, or an action comes first, it returns null and touches nothing.
        public LoopPlanRow TurnEnded(int endedTier)
        {
            if (!Next(out var input) || input.Kind != LoopInputKind.EndTurn) return null;
            _queue.Dequeue();
            int turn = Loop.Turn;
            long produced = Loop.AdvanceTurn(endedTier);
            var row = Record(input, turn, true, produced, "");
            row.endedTier = endedTier;
            return row;
        }

        private LoopPlanRow Record(LoopInput input, int turn, bool taken, long amount, string note)
        {
            var row = new LoopPlanRow
            {
                step = _rows.Count + 1, input = input.ToString(), turn = turn, site = input.Site, taken = taken, amount = amount, note = note,
                sites = VoxelLoopSelfTestPlan.SitesText(Loop), loopSeconds = Loop.AccruedSeconds, unitSeconds = _unit.SimulatedSeconds - _unitClockAtStart,
            };
            _rows.Add(row);
            return row;
        }
    }

    /// The script, its two cases, and the verdict on a recorded run.
    public static class VoxelLoopSelfTestPlan
    {
        /// The same inputs, in the same order, under either scaling. The run must start in a tier-0 turn, as the game does; the script
        /// leaves it in one, so two runs can follow each other.
        public static readonly IReadOnlyList<LoopInput> Script = new[]
        {
            LoopInput.EndTurn(0),
            LoopInput.Invest(2),   // refused, too dear
            LoopInput.Draw(2),     // taken at that same site: a refusal uses nothing up
            LoopInput.EndTurn(0),
            LoopInput.Invest(1),   // taken: site 1 saved two turns for it
            LoopInput.Draw(1),     // refused: one action a site a turn
            LoopInput.EndTurn(4),  // ended from x16: the turn that ENDS is still tier 0, the next one is tier 1
            LoopInput.Invest(2),   // two sites in one turn, so the limit is each site's and not the turn's
            LoopInput.Draw(1),
            LoopInput.EndTurn(4),  // the first tier-1 turn ends
            LoopInput.Invest(1),   // here the scalings part: taken under one, too dear under the other
            LoopInput.Draw(2),
            LoopInput.EndTurn(0),  // the second tier-1 turn ends, and the next is tier 0 again
            LoopInput.Draw(1),
        };

        /// PLACEHOLDER A: production in proportion to the simulated seconds the turn spanned (6 a level at tier 0, 60 at tier 1).
        public static readonly LoopPlanCase BySimulatedSecond = new LoopPlanCase(nameof(LoopYields.PerSimulatedSecond), LoopYields.PerSimulatedSecond, 12, Script, new[]
        {
            LoopExpected.Taken(12, "1/6/0 1/6/0"),
            LoopExpected.Refused("needs 12, has 6", "1/6/0 1/6/0"),
            LoopExpected.Taken(6, "1/6/0 1/0/6"),
            LoopExpected.Taken(12, "1/12/0 1/6/6"),
            LoopExpected.Taken(12, "2/0/0 1/6/6"),
            LoopExpected.Refused("one action a turn", "2/0/0 1/6/6"),
            LoopExpected.Taken(18, "2/12/0 1/12/6"),
            LoopExpected.Taken(12, "2/12/0 2/0/6"),
            LoopExpected.Taken(12, "2/0/12 2/0/6"),
            LoopExpected.Taken(240, "2/120/12 2/120/6"),
            LoopExpected.Taken(24, "3/96/12 2/120/6"),
            LoopExpected.Taken(120, "3/96/12 2/0/126"),
            LoopExpected.Taken(300, "3/276/12 2/120/126"),
            LoopExpected.Taken(276, "3/0/288 2/120/126"),
        });

        /// PLACEHOLDER B: a turn is a turn (1 a level at every tier). Its invest costs less, because 12 would take 12 turns to save.
        public static readonly LoopPlanCase ByTurn = new LoopPlanCase(nameof(LoopYields.PerTurnFlat), LoopYields.PerTurnFlat, 2, Script, new[]
        {
            LoopExpected.Taken(2, "1/1/0 1/1/0"),
            LoopExpected.Refused("needs 2, has 1", "1/1/0 1/1/0"),
            LoopExpected.Taken(1, "1/1/0 1/0/1"),
            LoopExpected.Taken(2, "1/2/0 1/1/1"),
            LoopExpected.Taken(2, "2/0/0 1/1/1"),
            LoopExpected.Refused("one action a turn", "2/0/0 1/1/1"),
            LoopExpected.Taken(3, "2/2/0 1/2/1"),
            LoopExpected.Taken(2, "2/2/0 2/0/1"),
            LoopExpected.Taken(2, "2/0/2 2/0/1"),
            LoopExpected.Taken(4, "2/2/2 2/2/1"),
            LoopExpected.Refused("needs 4, has 2", "2/2/2 2/2/1"),
            LoopExpected.Taken(2, "2/2/2 2/0/3"),
            LoopExpected.Taken(4, "2/4/2 2/2/3"),
            LoopExpected.Taken(4, "2/0/6 2/2/3"),
        });

        /// Both, always: neither scaling is the default.
        public static readonly IReadOnlyList<LoopPlanCase> Cases = new[] { BySimulatedSecond, ByTurn };

        /// Every site, "level/stock/banked", in the order they were founded.
        public static string SitesText(VoxelLoop loop)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < loop.Sites.Count; i++)
            {
                var s = loop.Sites[i];
                if (i > 0) sb.Append(' ');
                sb.Append(s.InvestLevel.ToString(CultureInfo.InvariantCulture)).Append('/').Append(s.Stock.ToString(CultureInfo.InvariantCulture))
                  .Append('/').Append(s.Banked.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// The verdict: every check on a recorded run, passed or failed, with what was wrong. It reads the rows and the case, nothing else,
        /// so a run recorded in the player is judged exactly as one recorded in .NET.
        public static List<LoopPlanCheck> Evaluate(LoopPlanCase plan, IReadOnlyList<LoopPlanRow> rows)
        {
            var checks = new List<LoopPlanCheck>();
            int both = Math.Min(plan.Script.Count, rows.Count);

            var wrong = new List<string>();
            if (rows.Count != plan.Script.Count) wrong.Add($"{I(plan.Script.Count)} inputs queued, {I(rows.Count)} recorded");
            for (int i = 0; i < both; i++)
                if (rows[i].step != i + 1 || rows[i].input != plan.Script[i].ToString())
                    wrong.Add($"step {I(i + 1)}: '{plan.Script[i]}' was queued, '{rows[i].input}' is recorded (as step {I(rows[i].step)})");
            Close(checks, "every queued input was played once, in the order it was queued", wrong, $"{I(rows.Count)} inputs, none left out");

            wrong = new List<string>();
            for (int i = 0; i < both; i++)
            {
                var want = plan.Expected[i]; var got = rows[i];
                if (got.taken != (want.Refusal == null) || got.amount != want.Amount || got.sites != want.Sites)
                    wrong.Add($"step {I(i + 1)} ({got.input}): expected {(want.Refusal == null ? "taken" : "refused")}, {I(want.Amount)}, then {want.Sites}; " +
                              $"recorded {(got.taken ? "taken" : "refused")}, {I(got.amount)}, then {got.sites}");
            }
            if (both < plan.Script.Count) wrong.Add($"{I(plan.Script.Count - both)} expected outcomes have no row");
            Close(checks, "every input did what the script says: taken or refused, its amount, and every site's level, stock and bank afterwards", wrong,
                  rows.Count > 0 ? "at the end " + rows[rows.Count - 1].sites : "");

            // each turn is charged at the tier it BEGAN at: the one the turn before it was ended at
            wrong = new List<string>();
            int tier = 0, ended = 0; long seconds = 0;
            for (int i = 0; i < both; i++)
            {
                if (plan.Script[i].Kind == LoopInputKind.EndTurn)
                {
                    seconds += VoxelLedger.TurnSeconds(tier);
                    ended++;
                    if (rows[i].endedTier != tier) wrong.Add($"step {I(i + 1)}: the turn that ended began at tier {I(tier)}, the loop was told tier {I(rows[i].endedTier)}");
                    tier = VoxelLedger.TierAt(plan.Script[i].CameraLevel);
                }
                if (rows[i].loopSeconds != seconds || rows[i].unitSeconds != seconds)
                    wrong.Add($"step {I(i + 1)}: {I(seconds)} s have passed, the loop's clock has {I(rows[i].loopSeconds)} s and the unit's {I(rows[i].unitSeconds)} s");
            }
            if (ended == 0) wrong.Add("no turn ended");
            Close(checks, "each turn was counted once, at the tier it began at, and after every input the loop's clock was the unit's", wrong, $"{I(ended)} turns, {I(seconds)} s");

            wrong = new List<string>();
            int taken = 0, second = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].site == 0) continue;
                bool before = false;
                for (int j = 0; j < i; j++) if (rows[j].site == rows[i].site && rows[j].turn == rows[i].turn && rows[j].taken) before = true;
                if (rows[i].taken) taken++;
                if (!before) continue;
                second++;
                if (rows[i].taken) wrong.Add($"step {I(i + 1)}: a second action was taken at site {I(rows[i].site)} in turn {I(rows[i].turn)}");
            }
            if (taken == 0) wrong.Add("no action was taken at all");
            if (second == 0) wrong.Add("no second action was asked for, so the limit was never tried");
            Close(checks, "one action a site a turn: a second one asked for in the same turn was refused", wrong, $"{I(taken)} actions taken; a second one was tried {I(second)} time(s) and never taken");

            wrong = new List<string>();
            int refused = 0;
            for (int i = 0; i < both; i++)
            {
                string why = plan.Expected[i].Refusal;
                if (why == null) continue;
                refused++;
                if (rows[i].taken || rows[i].note == null || !rows[i].note.Contains(why)) wrong.Add($"step {I(i + 1)}: expected the reason '{why}', recorded '{rows[i].note}'");
            }
            if (refused == 0) wrong.Add("no refusal was reached");
            Close(checks, "every refused input is in the record with its reason, not dropped", wrong, $"{I(refused)} refusals");

            wrong = new List<string>();
            foreach (var r in rows) if (r.changedUnit) wrong.Add($"step {I(r.step)} ({r.input}) changed the unit");
            if (rows.Count == 0) wrong.Add("nothing was played");
            Close(checks, "no action changed the unit: its place, order, movement, turn and clock", wrong, "unchanged by every action");
            return checks;
        }

        private static void Close(List<LoopPlanCheck> checks, string name, List<string> wrong, string fine) =>
            checks.Add(new LoopPlanCheck { name = name, pass = wrong.Count == 0, detail = wrong.Count == 0 ? fine : string.Join("; ", wrong) });

        private static string I(long v) => v.ToString(CultureInfo.InvariantCulture);
    }
}
