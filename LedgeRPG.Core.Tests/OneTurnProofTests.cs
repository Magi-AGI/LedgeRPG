using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using LedgeRPG.Core.Determinism;
using LedgeRPG.Core.World;
using Xunit;
using Xunit.Abstractions;
using CoreWorld = LedgeRPG.Core.World.World;

namespace LedgeRPG.Core.Tests
{
    /// Track B one-turn proof, RULES LEG.
    ///
    /// Runs against the real LedgeRPG.Core.World with no Unity process. Uses the
    /// exact configuration serialized on LedgeRPGBootstrap in
    /// LedgeRPG/Assets/Scenes/LedgeRPGMain.unity, so this leg and the
    /// standalone-player self-test (LedgeRPGSelfTest) exercise the same seeded
    /// world and derive the same plan from it.
    ///
    /// The plan (which first move is legal, which move from the reached hex is
    /// blocked, which second move is legal) is derived from the generated grid by
    /// OneTurnPlan.Find, not hard-coded. A world-gen change re-plans; the tests
    /// fail loudly only if the grid stops offering the needed geometry.
    /// (At ee5b87d, seed 42 gives: start (7,1); MoveSW to (6,2); MoveSE from
    /// (6,2) into the obstacle at (7,2); MoveN from (6,2) to (6,1).)
    ///
    /// "No state change" is asserted mechanically: WorldState.Diff compares every
    /// instance field World declares (auto-property backing fields and the private
    /// _grid / _visited collections) between a Clone() taken before the attempt
    /// and the world after it, plus GridSnapshot() through the public API. Each
    /// obligation is stated as the exact set of state members allowed to change.
    ///
    /// Restatements forced by what Core actually models (single-agent V0):
    ///  - "movement allowance" is World.Energy, charged MoveEnergyCost (0.05) per
    ///    successful move. Step also advances toward StepLimit.
    ///  - "end the turn" is RPGActionKind.Rest. Core has NO turn concept and NO
    ///    allowance replenishment: Rest advances Step and nothing else, and Energy
    ///    only regenerates via Examine on a Food tile. So "move again with a
    ///    replenished allowance" is NOT provable; "move again after the turn ends,
    ///    from the hex reached" IS, and is what these tests prove.
    ///  - "illegal move" has two distinct refusal mechanisms in Core:
    ///      * a BLOCKED move (obstacle or off-grid) does not throw; it returns
    ///        MovementBlockedDelta + a no-op PositionDelta, charges no energy and
    ///        leaves position / food / grid / visited untouched, BUT Step has
    ///        already advanced (ApplyAction increments Step before dispatching);
    ///      * a genuinely INVALID action (undefined enum value, or any action after
    ///        termination) throws InvalidActionException before Step increments,
    ///        so the whole state, Step included, is unchanged.
    ///    The handoff's "byte-for-byte unchanged (position, budget, step count,
    ///    rng state)" is therefore only true for the invalid-action mechanism.
    ///    (World keeps no RNG after construction, so "rng state" is vacuous; the
    ///    reflection diff would show any RNG field if one were ever added.)
    public class OneTurnProofTests
    {
        internal const long SceneSeed = 42;
        internal const int SceneGridSize = 8;
        internal const int SceneFoodCount = 5;
        internal const int SceneObstacleCount = 8;
        internal const int SceneStepLimit = 100;

        // Member names WorldState.Diff reports (backing fields are normalized to
        // their property names; private fields keep their declared names).
        private const string AgentPos = "AgentPos";
        private const string Energy = "Energy";
        private const string Step = "Step";
        private const string Visited = "_visited";

        private readonly ITestOutputHelper _output;

        public OneTurnProofTests(ITestOutputHelper output)
        {
            _output = output;
        }

        internal static CoreWorld NewSceneWorld()
            => new CoreWorld(SceneSeed, SceneGridSize, SceneFoodCount, SceneObstacleCount, SceneStepLimit);

        private static OneTurnPlan ScenePlan(CoreWorld world, BlockKind kind)
        {
            var plan = OneTurnPlan.Find(world, kind);
            Assert.True(plan != null,
                $"seed {world.Seed} no longer offers a legal first move whose reached hex has a {kind}-blocked " +
                "neighbour and a legal second move; world gen changed — re-probe and update the scene/test seed");
            return plan;
        }

        private static void AssertChanged(CoreWorld before, CoreWorld after, params string[] expectedMembers)
        {
            var expected = expectedMembers.OrderBy(m => m, StringComparer.Ordinal).ToList();
            var actual = WorldState.Diff(before, after);
            Assert.True(expected.SequenceEqual(actual),
                $"changed members: expected [{string.Join(", ", expected)}] but got [{string.Join(", ", actual)}]");
        }

        // ------------------------------------------------------------------
        // The seeded scene grid offers the geometry the proof needs.
        // ------------------------------------------------------------------

        [Fact]
        public void ScenePlan_SeededSceneGridOffersTheOneTurnGeometry()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            var offGrid = ScenePlan(world, BlockKind.OffGrid);

            _output.WriteLine($"scene config: seed={SceneSeed} grid={SceneGridSize} food={SceneFoodCount} " +
                              $"obstacles={SceneObstacleCount} stepLimit={SceneStepLimit}");
            _output.WriteLine("obstacle plan: " + plan);
            _output.WriteLine("off-grid plan: " + offGrid);

            Assert.Equal(world.AgentPos, plan.Start);
            Assert.Equal(plan.Start.Translate(Offset(plan.FirstMove)), plan.Reached);
            Assert.True(world.InBounds(plan.BlockedTarget));
            Assert.Equal(TileType.Obstacle, world.TileAt(plan.BlockedTarget));
            Assert.False(world.InBounds(offGrid.BlockedTarget));
            Assert.NotEqual(plan.Start, plan.SecondTarget);
        }

        // ------------------------------------------------------------------
        // Obligation 1: a legal move spends movement.
        // ------------------------------------------------------------------

        [Fact]
        public void LegalMove_MovesToTheExpectedNeighbour_AndSpendsExactlyMoveEnergyCost()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            var before = world.Clone();

            var deltas = world.ApplyAction(plan.FirstMove);

            Assert.Equal(plan.Reached, world.AgentPos);
            Assert.NotEqual(before.AgentPos, world.AgentPos);
            // Exactly MoveEnergyCost: same arithmetic as World.ApplyMove, compared bit-for-bit.
            Assert.Equal(before.Energy - CoreWorld.MoveEnergyCost, world.Energy);
            Assert.Equal(before.Step + 1, world.Step);

            var position = Assert.Single(deltas.OfType<PositionDelta>());
            Assert.Equal(plan.Start, position.From);
            Assert.Equal(plan.Reached, position.To);
            Assert.NotEqual(position.From, position.To);

            var energy = Assert.Single(deltas.OfType<EnergyDelta>());
            Assert.Equal(-CoreWorld.MoveEnergyCost, energy.Delta);
            Assert.Equal(before.Energy, energy.From);
            Assert.Equal(world.Energy, energy.To);

            Assert.DoesNotContain(deltas, d => d is MovementBlockedDelta);

            // Moving changes position, energy, step and the visited set — nothing else
            // (no food consumed, no grid change, no termination).
            AssertChanged(before, world, AgentPos, Energy, Step, Visited);
        }

        // ------------------------------------------------------------------
        // Obligation 2: an illegal move is refused without changing state.
        // Two refusal mechanisms exist; both are covered.
        // ------------------------------------------------------------------

        [Fact]
        public void BlockedMove_IntoObstacle_IsRefused_OnlyStepAdvances()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            world.ApplyAction(plan.FirstMove);
            var before = world.Clone();

            var deltas = world.ApplyAction(plan.BlockedMove);

            Assert.Equal(2, deltas.Count);
            var blocked = Assert.IsType<MovementBlockedDelta>(deltas[0]);
            Assert.Equal(Directions.ToWireName(RPGActions.ToDirection(plan.BlockedMove)), blocked.Direction);
            Assert.Equal(plan.Reached, blocked.At);
            var noOp = Assert.IsType<PositionDelta>(deltas[1]);
            Assert.Equal(plan.Reached, noOp.From);
            Assert.Equal(plan.Reached, noOp.To);

            // Position, energy (bit-for-bit, no arithmetic happened), food, grid,
            // visited set, termination flags: all unchanged.
            Assert.Equal(before.AgentPos, world.AgentPos);
            Assert.Equal(before.Energy, world.Energy);
            Assert.Equal(before.FoodRemaining, world.FoodRemaining);

            // CORRECTION TO THE HANDOFF (§7.3 "byte-for-byte unchanged ... step count"):
            // a blocked move is not an exception path. World.ApplyAction increments
            // Step before dispatching the move, so the refused move still consumes a
            // step. This is the paper-server rule, not a bug, and it is asserted here
            // explicitly rather than hidden.
            Assert.Equal(before.Step + 1, world.Step);
            AssertChanged(before, world, Step);
        }

        [Fact]
        public void BlockedMove_OffGrid_IsRefused_OnlyStepAdvances()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.OffGrid);
            world.ApplyAction(plan.FirstMove);
            var before = world.Clone();

            var deltas = world.ApplyAction(plan.BlockedMove);

            Assert.Equal(2, deltas.Count);
            Assert.IsType<MovementBlockedDelta>(deltas[0]);
            var noOp = Assert.IsType<PositionDelta>(deltas[1]);
            Assert.Equal(noOp.From, noOp.To);
            Assert.Equal(before.Energy, world.Energy);

            // Same correction as the obstacle case: only Step moves.
            Assert.Equal(before.Step + 1, world.Step);
            AssertChanged(before, world, Step);
        }

        [Fact]
        public void InvalidAction_UndefinedEnumValue_Throws_AndNothingChangesIncludingStep()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            world.ApplyAction(plan.FirstMove);
            var before = world.Clone();

            Assert.Throws<InvalidActionException>(() => world.ApplyAction((RPGActionKind)999));

            // The only mechanism that is byte-for-byte unchanged: Step included.
            Assert.Equal(before.Step, world.Step);
            AssertChanged(before, world /* nothing */);
        }

        [Fact]
        public void InvalidAction_AfterTermination_Throws_AndNothingChangesIncludingStep()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            world.ApplyAction(plan.FirstMove);
            while (!world.Done)
                world.ApplyAction(RPGActionKind.Rest);
            Assert.Equal(TerminalReason.StepLimit, world.TerminalReason);
            Assert.Equal(plan.Reached, world.AgentPos);
            var before = world.Clone();

            // SecondMove is geometrically legal from the reached hex, and is still
            // refused because the episode is over.
            Assert.Throws<InvalidActionException>(() => world.ApplyAction(plan.SecondMove));

            Assert.Equal(before.Step, world.Step);
            AssertChanged(before, world /* nothing */);
        }

        // ------------------------------------------------------------------
        // Obligation 3: end the turn.
        // Rest is the only turn-advance primitive Core exposes. There is no turn
        // boundary and no allowance replenishment, so the assertion is that Rest
        // advances Step and changes nothing else — Energy in particular stays spent.
        // ------------------------------------------------------------------

        [Fact]
        public void Rest_EndsTheTurn_AdvancesStepOnly_AndDoesNotReplenishEnergy()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            world.ApplyAction(plan.FirstMove);
            var before = world.Clone();

            var deltas = world.ApplyAction(RPGActionKind.Rest);

            Assert.Empty(deltas);
            Assert.Equal(before.Step + 1, world.Step);
            Assert.Equal(before.Energy, world.Energy);
            Assert.True(world.Energy < 1.0, "Rest must not replenish the spent move cost");
            AssertChanged(before, world, Step);
        }

        // ------------------------------------------------------------------
        // Obligation 4: move again, from the hex reached.
        // (the owner's wording "from the hex reached" is followed; the handoff's "from
        // the same hex with a replenished allowance" is not modelled by Core.)
        // ------------------------------------------------------------------

        [Fact]
        public void MoveAgain_FromTheHexReached_AfterRest_SucceedsAndSpendsAgain()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            world.ApplyAction(plan.FirstMove);
            world.ApplyAction(RPGActionKind.Rest);
            Assert.Equal(plan.Reached, world.AgentPos);
            var before = world.Clone();

            var deltas = world.ApplyAction(plan.SecondMove);

            Assert.Equal(plan.SecondTarget, world.AgentPos);
            var position = Assert.Single(deltas.OfType<PositionDelta>());
            Assert.Equal(plan.Reached, position.From);
            Assert.Equal(plan.SecondTarget, position.To);
            var energy = Assert.Single(deltas.OfType<EnergyDelta>());
            Assert.Equal(-CoreWorld.MoveEnergyCost, energy.Delta);
            Assert.Equal(before.Energy - CoreWorld.MoveEnergyCost, world.Energy);
            AssertChanged(before, world, AgentPos, Energy, Step, Visited);
        }

        // ------------------------------------------------------------------
        // The whole sequence on one world, in the owner's order. The standalone-player
        // self-test drives the same moves through the keyboard path (it cannot
        // produce the undefined-enum action, which no key maps to).
        // ------------------------------------------------------------------

        [Fact]
        public void OneTurn_EndToEnd_TheSequenceThePlayerSelfTestDrives()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            _output.WriteLine("plan: " + plan);

            var s0 = world.Clone();
            world.ApplyAction(plan.FirstMove);
            AssertChanged(s0, world, AgentPos, Energy, Step, Visited);
            Assert.Equal(1, world.Step);
            Assert.Equal(1.0 - CoreWorld.MoveEnergyCost, world.Energy);
            Assert.Equal(plan.Reached, world.AgentPos);

            var s1 = world.Clone();
            world.ApplyAction(plan.BlockedMove);
            AssertChanged(s1, world, Step);
            Assert.Equal(2, world.Step);

            var s2 = world.Clone();
            Assert.Throws<InvalidActionException>(() => world.ApplyAction((RPGActionKind)999));
            AssertChanged(s2, world /* nothing */);
            Assert.Equal(2, world.Step);

            var s3 = world.Clone();
            Assert.Empty(world.ApplyAction(RPGActionKind.Rest));
            AssertChanged(s3, world, Step);
            Assert.Equal(3, world.Step);

            Assert.Equal(plan.Reached, world.AgentPos);
            var s4 = world.Clone();
            world.ApplyAction(plan.SecondMove);
            AssertChanged(s4, world, AgentPos, Energy, Step, Visited);
            Assert.Equal(4, world.Step);
            Assert.Equal((1.0 - CoreWorld.MoveEnergyCost) - CoreWorld.MoveEnergyCost, world.Energy);
            Assert.Equal(plan.SecondTarget, world.AgentPos);

            Assert.False(world.Done);
            Assert.Equal(SceneFoodCount, world.FoodRemaining);
            Assert.Equal(3, world.VisitedCount);
            _output.WriteLine($"final: step={world.Step} energy={world.Energy.ToString("R", CultureInfo.InvariantCulture)} " +
                              $"agent={world.AgentPos} visited={world.VisitedCount} hash=0x{WorldState.Hash(world):x16}");
        }

        // ------------------------------------------------------------------
        // Determinism guard: the same seed replays to the same state hash at every
        // step. WorldState.Hash is FNV-1a 64 over a canonical dump of every World
        // field (a superset of LedgeRPGRulesAdapter.GetStateHash's fields: it also
        // covers the visited set).
        // ------------------------------------------------------------------

        [Fact]
        public void Determinism_SameSeedReplaysToTheSameStateHashAtEveryStep()
        {
            var first = ReplayHashes();
            var second = ReplayHashes();

            for (int i = 0; i < first.Count; i++)
                _output.WriteLine($"hash[{i}] 0x{first[i]:x16}");

            Assert.Equal(first, second);

            // index: 0 start, 1 legal move, 2 blocked move, 3 invalid attempt, 4 rest, 5 move again
            Assert.Equal(first[2], first[3]);   // the refused invalid action changed nothing
            var applied = new[] { first[0], first[1], first[2], first[4], first[5] };
            Assert.Equal(applied.Length, applied.Distinct().Count()); // every applied action changed state

            var otherSeed = new CoreWorld(SceneSeed + 1, SceneGridSize, SceneFoodCount, SceneObstacleCount, SceneStepLimit);
            Assert.NotEqual(first[0], WorldState.Hash(otherSeed));
        }

        private static List<ulong> ReplayHashes()
        {
            var world = NewSceneWorld();
            var plan = ScenePlan(world, BlockKind.Obstacle);
            var hashes = new List<ulong> { WorldState.Hash(world) };
            world.ApplyAction(plan.FirstMove);
            hashes.Add(WorldState.Hash(world));
            world.ApplyAction(plan.BlockedMove);
            hashes.Add(WorldState.Hash(world));
            Assert.Throws<InvalidActionException>(() => world.ApplyAction((RPGActionKind)999));
            hashes.Add(WorldState.Hash(world));
            world.ApplyAction(RPGActionKind.Rest);
            hashes.Add(WorldState.Hash(world));
            world.ApplyAction(plan.SecondMove);
            hashes.Add(WorldState.Hash(world));
            return hashes;
        }

        private static HexCoord Offset(RPGActionKind move) => Directions.Offset(RPGActions.ToDirection(move));
    }

    internal enum BlockKind
    {
        Obstacle,
        OffGrid
    }

    /// Derives the one-turn geometry from a generated grid. Deterministic:
    /// moves are tried in RPGActions.All order. Mirrored line-for-line by
    /// LedgeRPGSelfTest.Plan in the Unity client so both legs pick the same moves.
    internal sealed class OneTurnPlan
    {
        public HexCoord Start;
        public RPGActionKind FirstMove;
        public HexCoord Reached;
        public RPGActionKind BlockedMove;
        public HexCoord BlockedTarget;
        public BlockKind Block;
        public RPGActionKind SecondMove;
        public HexCoord SecondTarget;

        public static OneTurnPlan Find(CoreWorld world, BlockKind kind)
        {
            var moves = RPGActions.All.Where(RPGActions.IsMove).ToList();
            var start = world.AgentPos;
            foreach (var first in moves)
            {
                var reached = Target(start, first);
                if (!Passable(world, reached)) continue;

                RPGActionKind? blocked = null;
                foreach (var m in moves)
                {
                    var t = Target(reached, m);
                    bool match = kind == BlockKind.Obstacle
                        ? world.InBounds(t) && world.TileAt(t) == TileType.Obstacle
                        : !world.InBounds(t);
                    if (match) { blocked = m; break; }
                }
                if (blocked == null) continue;

                // Prefer a second move that does not simply walk back to the start.
                RPGActionKind? second = null;
                foreach (var m in moves)
                {
                    var t = Target(reached, m);
                    if (Passable(world, t) && t != start) { second = m; break; }
                }
                if (second == null) continue;

                return new OneTurnPlan
                {
                    Start = start,
                    FirstMove = first,
                    Reached = reached,
                    BlockedMove = blocked.Value,
                    BlockedTarget = Target(reached, blocked.Value),
                    Block = kind,
                    SecondMove = second.Value,
                    SecondTarget = Target(reached, second.Value)
                };
            }
            return null;
        }

        private static HexCoord Target(HexCoord from, RPGActionKind move)
            => from.Translate(Directions.Offset(RPGActions.ToDirection(move)));

        private static bool Passable(CoreWorld world, HexCoord c)
            => world.InBounds(c) && world.TileAt(c) != TileType.Obstacle;

        public override string ToString()
            => $"start {Start}; {FirstMove} -> {Reached}; {BlockedMove} -> {BlockedTarget} blocked ({Block}); " +
               $"Rest; {SecondMove} -> {SecondTarget}";
    }

    /// Mechanical whole-state comparison and hashing for World, by reflection
    /// over every instance field it declares. Unknown field types throw, so a
    /// future World field cannot silently escape the "no state change" checks.
    internal static class WorldState
    {
        private static readonly FieldInfo[] Fields = typeof(CoreWorld)
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .OrderBy(f => MemberName(f), StringComparer.Ordinal)
            .ToArray();

        /// Sorted names of the members whose values differ between a and b.
        public static IReadOnlyList<string> Diff(CoreWorld a, CoreWorld b)
        {
            var changed = new List<string>();
            foreach (var f in Fields)
                if (!ValueEquals(f.GetValue(a), f.GetValue(b)))
                    changed.Add(MemberName(f));

            // Public-API cross-check of the grid (the _grid field comparison above
            // already covers it; this keeps the claim true through GridSnapshot()).
            var gridA = a.GridSnapshot().Select(c => (c.Coord, c.Type));
            var gridB = b.GridSnapshot().Select(c => (c.Coord, c.Type));
            if (!gridA.SequenceEqual(gridB))
                changed.Add("GridSnapshot()");

            changed.Sort(StringComparer.Ordinal);
            return changed;
        }

        /// FNV-1a 64 over the canonical dump of every field.
        public static ulong Hash(CoreWorld w)
        {
            ulong h = 14695981039346656037UL;
            foreach (byte b in Encoding.UTF8.GetBytes(Canonical(w)))
            {
                unchecked
                {
                    h ^= b;
                    h *= 1099511628211UL;
                }
            }
            return h;
        }

        public static string Canonical(CoreWorld w)
        {
            var sb = new StringBuilder();
            foreach (var f in Fields)
                sb.Append(MemberName(f)).Append('=').Append(Encode(f.GetValue(w))).Append(';');
            return sb.ToString();
        }

        private static string MemberName(FieldInfo f)
        {
            // Auto-property backing fields are named "<Prop>k__BackingField".
            var n = f.Name;
            int close = n.IndexOf('>');
            return n.StartsWith("<", StringComparison.Ordinal) && close > 1 ? n.Substring(1, close - 1) : n;
        }

        private static bool ValueEquals(object x, object y)
        {
            if (x == null || y == null) return x == null && y == null;
            if (x is IDictionary dx && y is IDictionary dy)
            {
                if (dx.Count != dy.Count) return false;
                foreach (DictionaryEntry e in dx)
                    if (!dy.Contains(e.Key) || !ValueEquals(e.Value, dy[e.Key])) return false;
                return true;
            }
            if (x is HashSet<HexCoord> sx && y is HashSet<HexCoord> sy)
                return sx.SetEquals(sy);
            var t = x.GetType();
            if (t.IsPrimitive || t.IsEnum || t == typeof(HexCoord) || t == typeof(string))
                return x.Equals(y);
            throw new NotSupportedException(
                $"WorldState cannot compare a World field of type {t}; extend it so that state is checked.");
        }

        private static string Encode(object v)
        {
            switch (v)
            {
                case null: return "null";
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case bool b: return b ? "true" : "false";
                case HexCoord c: return c.ToString();
                case Enum e: return e + "(" + Convert.ToInt64(e, CultureInfo.InvariantCulture) + ")";
                case IDictionary dict:
                    return "{" + string.Join(",", dict.Keys.Cast<HexCoord>().OrderBy(k => k)
                        .Select(k => k + ":" + Encode(dict[k]))) + "}";
                case HashSet<HexCoord> set:
                    return "[" + string.Join(",", set.OrderBy(k => k)) + "]";
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                default: return v.ToString();
            }
        }
    }
}
