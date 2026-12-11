using System.Collections.Generic;
using System.Linq;
using LedgeRPG.Core.Determinism;
using LedgeRPG.Core.World;
using MagiGameServer.Contracts.Core;
using MagiGameServer.Contracts.Rules;
using Xunit;

namespace LedgeRPG.Adapter.Tests
{
    /// Track B one-turn proof seen through the Adapter's IRulesAdapter surface.
    /// Same scene configuration and same
    /// grid-derived plan as LedgeRPG.Core.Tests.OneTurnProofTests and the
    /// standalone-player self-test.
    ///
    /// Pins a wire-level semantic the owner should know about:
    /// MagiGameServer.Contracts documents ApplyOutcome.Rejected as "the rules
    /// refused (e.g. illegal move)", but LedgeRPG V0 reports a BLOCKED move as
    /// ApplyOutcome.Applied, because Core treats it as a step-consuming no-op
    /// (paper-server rule). Only genuinely invalid actions (unknown action, or
    /// any action after termination) come back Rejected with the caller's
    /// snapshot untouched. This test documents the behaviour; it does not change it.
    public class OneTurnAdapterTests
    {
        private static readonly GameConfig SceneConfig = new GameConfig
        {
            Seed = 42,
            SeatCount = 1,
            Options = new Dictionary<string, string>
            {
                ["gridSize"] = "8",
                ["foodCount"] = "5",
                ["obstacleCount"] = "8",
                ["stepLimit"] = "100"
            }
        };

        private static readonly RPGActionKind[] Moves =
            RPGActions.All.Where(RPGActions.IsMove).ToArray();

        [Fact]
        public void OneTurn_ThroughTheRulesAdapter_BlockedIsApplied_InvalidIsRejected()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var s0 = (RPGState)module.CreateInitialState(SceneConfig);
            var (first, blocked, second) = Plan(s0);
            var start = s0.AgentPos;
            var reached = Target(start, first);

            // 1. Legal move: Applied, new snapshot, moved one hex, spent MoveEnergyCost.
            Assert.Equal(ApplyOutcome.Applied, adapter.Apply(s0, new RPGAction(first), out var s1));
            Assert.NotSame(s0, s1);
            Assert.Equal(reached, s1.AgentPos);
            Assert.Equal(s0.Energy - World.MoveEnergyCost, s1.Energy);
            Assert.Equal(1, s1.Step);
            Assert.Equal(0, s0.Step);              // copy-on-apply: the input snapshot is untouched
            Assert.Equal(start, s0.AgentPos);

            // 2. Blocked move: Applied (NOT Rejected). Position/energy/food/grid
            //    unchanged, Step advanced, so the state hash moves.
            Assert.Equal(ApplyOutcome.Applied, adapter.Apply(s1, new RPGAction(blocked), out var s2));
            Assert.Equal(s1.AgentPos, s2.AgentPos);
            Assert.Equal(s1.Energy, s2.Energy);
            Assert.Equal(s1.FoodRemaining, s2.FoodRemaining);
            Assert.Equal(s1.VisitedCount, s2.VisitedCount);
            Assert.True(s1.Grid.Select(c => (c.Coord, c.Type)).SequenceEqual(s2.Grid.Select(c => (c.Coord, c.Type))));
            Assert.Equal(s1.Step + 1, s2.Step);
            Assert.NotEqual(adapter.GetStateHash(s1), adapter.GetStateHash(s2));

            // 3. Invalid actions: Rejected, and the very same snapshot comes back.
            long h2 = adapter.GetStateHash(s2);
            Assert.Equal(ApplyOutcome.Rejected, adapter.Apply(s2, new RPGAction((RPGActionKind)999), out var s2Bogus));
            Assert.Same(s2, s2Bogus);
            Assert.Null(RPGAction.FromWireName("move-UP"));   // unknown wire name parses to null ...
            Assert.Equal(ApplyOutcome.Rejected, adapter.Apply(s2, null, out var s2Null));  // ... and is Rejected
            Assert.Same(s2, s2Null);
            Assert.Equal(h2, adapter.GetStateHash(s2));

            // 4. End the turn: Rest is Applied and advances Step only.
            Assert.Equal(ApplyOutcome.Applied, adapter.Apply(s2, new RPGAction(RPGActionKind.Rest), out var s3));
            Assert.Equal(s2.Step + 1, s3.Step);
            Assert.Equal(s2.AgentPos, s3.AgentPos);
            Assert.Equal(s2.Energy, s3.Energy);

            // 5. Move again from the hex reached: Applied, spends again.
            Assert.Equal(reached, s3.AgentPos);
            Assert.Equal(ApplyOutcome.Applied, adapter.Apply(s3, new RPGAction(second), out var s4));
            Assert.Equal(Target(reached, second), s4.AgentPos);
            Assert.Equal(s3.Energy - World.MoveEnergyCost, s4.Energy);
            Assert.Equal(4, s4.Step);
        }

        [Fact]
        public void OneTurn_ThroughTheRulesAdapter_SameSeedReplaysToTheSameHashes()
        {
            Assert.Equal(ReplayHashes(), ReplayHashes());
        }

        private static List<long> ReplayHashes()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var state = (RPGState)module.CreateInitialState(SceneConfig);
            var (first, blocked, second) = Plan(state);
            var hashes = new List<long> { adapter.GetStateHash(state) };
            foreach (var kind in new[] { first, blocked, RPGActionKind.Rest, second })
            {
                adapter.Apply(state, new RPGAction(kind), out state);
                hashes.Add(adapter.GetStateHash(state));
            }
            return hashes;
        }

        // Same derivation as OneTurnPlan.Find (obstacle variant) in Core.Tests:
        // first legal move in RPGActions.All order whose reached hex has an
        // obstacle neighbour and a legal second move that is not the start hex.
        private static (RPGActionKind first, RPGActionKind blocked, RPGActionKind second) Plan(RPGState s)
        {
            var start = s.AgentPos;
            foreach (var first in Moves)
            {
                var reached = Target(start, first);
                if (!Passable(s, reached)) continue;
                var blocked = Moves.Where(m => InBounds(s, Target(reached, m)) && s.TileAt(Target(reached, m)) == TileType.Obstacle)
                                   .Cast<RPGActionKind?>().FirstOrDefault();
                var second = Moves.Where(m => Passable(s, Target(reached, m)) && Target(reached, m) != start)
                                  .Cast<RPGActionKind?>().FirstOrDefault();
                if (blocked.HasValue && second.HasValue) return (first, blocked.Value, second.Value);
            }
            Assert.Fail($"seed {s.Seed} no longer offers the one-turn geometry; re-probe");
            return default;
        }

        private static HexCoord Target(HexCoord from, RPGActionKind move)
            => from.Translate(Directions.Offset(RPGActions.ToDirection(move)));

        private static bool InBounds(RPGState s, HexCoord c)
            => c.Q >= 0 && c.Q < s.GridSize && c.R >= 0 && c.R < s.GridSize;

        private static bool Passable(RPGState s, HexCoord c)
            => InBounds(s, c) && s.TileAt(c) != TileType.Obstacle;
    }
}
