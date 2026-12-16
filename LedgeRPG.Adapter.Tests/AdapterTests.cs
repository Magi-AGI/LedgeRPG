using System.Collections.Generic;
using LedgeRPG.Adapter;
using LedgeRPG.Core.Determinism;
using LedgeRPG.Core.World;
using MagiGameServer.Contracts.Core;
using MagiGameServer.Contracts.Rules;
using Xunit;

namespace LedgeRPG.Adapter.Tests
{
    public class AdapterTests
    {
        private static readonly GameConfig DefaultConfig = new GameConfig
        {
            Seed = 42,
            SeatCount = 1,
            Options = new Dictionary<string, string>()
        };

        [Fact]
        public void ApplyLeavesInputStateUntouched()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var initial = (RPGState)module.CreateInitialState(DefaultConfig);

            int stepBefore = initial.Step;
            double energyBefore = initial.Energy;
            var posBefore = initial.AgentPos;

            adapter.Apply(initial, new RPGAction(RPGActionKind.Rest), out var advanced);

            Assert.Equal(stepBefore, initial.Step);
            Assert.Equal(energyBefore, initial.Energy);
            Assert.Equal(posBefore, initial.AgentPos);

            Assert.Equal(stepBefore + 1, advanced.Step);
        }

        [Fact]
        public void SnapshotStateReturnsReferenceIdentity()
        {
            // Identity is safe because RPGState wraps World at internal
            // visibility and Apply clones that World before mutating. If
            // that invariant ever changes (mutable collection leaks onto
            // RPGState's public surface, Apply stops cloning), this test
            // forces the deep-clone decision to be deliberate rather than
            // silent.
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var state = (RPGState)module.CreateInitialState(DefaultConfig);

            var snapshot = ((RulesAdapterBase<RPGState, RPGAction>)adapter).SnapshotState(state);

            Assert.Same(state, snapshot);
        }

        [Fact]
        public void SnapshotTakenPreApplyStaysPreApplyValuesPostApply()
        {
            // The takeback-log invariant Session depends on: stash a
            // SnapshotState result before Apply, advance the world, confirm
            // the snapshot still reports pre-apply observables. If Apply
            // ever mutates the input state instance, this test fails and
            // SnapshotState has to start deep-cloning.
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var state = (RPGState)module.CreateInitialState(DefaultConfig);

            var snapshot = ((RulesAdapterBase<RPGState, RPGAction>)adapter).SnapshotState(state);
            int stepBefore = snapshot.Step;
            double energyBefore = snapshot.Energy;
            var posBefore = snapshot.AgentPos;
            int foodBefore = snapshot.FoodRemaining;

            adapter.Apply(state, new RPGAction(RPGActionKind.Rest), out var advanced);

            Assert.Equal(stepBefore, snapshot.Step);
            Assert.Equal(energyBefore, snapshot.Energy);
            Assert.Equal(posBefore, snapshot.AgentPos);
            Assert.Equal(foodBefore, snapshot.FoodRemaining);
            Assert.NotSame(snapshot, advanced);
        }

        [Fact]
        public void ApplyReturnsAppliedOnValidAction()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var initial = (RPGState)module.CreateInitialState(DefaultConfig);

            var outcome = adapter.Apply(initial, new RPGAction(RPGActionKind.Rest), out _);

            Assert.Equal(ApplyOutcome.Applied, outcome);
        }

        [Fact]
        public void ApplyReturnsRejectedOnUnknownEnumValue()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var initial = (RPGState)module.CreateInitialState(DefaultConfig);

            var outcome = adapter.Apply(
                initial,
                new RPGAction((RPGActionKind)999),
                out var unchanged);

            Assert.Equal(ApplyOutcome.Rejected, outcome);
            Assert.Same(initial, unchanged);
        }

        [Fact]
        public void TryApply_KeepsCoresRefusalMessage_ForTheRpgLanesOwnCallers()
        {
            // Round 19 (D1, AC2): Apply drops why Core refused; TryApply hands it back, typed, with the original exception.
            var module = new LedgeRPGGameModule();
            var adapter = (LedgeRPGRulesAdapter)module.Rules;
            var initial = (RPGState)module.CreateInitialState(DefaultConfig);

            var outcome = adapter.TryApply(initial, new RPGAction((RPGActionKind)999), out var unchanged, out var refusal);

            Assert.Equal(ApplyOutcome.Rejected, outcome);
            Assert.Same(initial, unchanged);
            Assert.Equal(RulesRefusalCode.RulesRefused, refusal.Code);
            Assert.Equal("unknown action: 999", refusal.Reason);
            Assert.IsType<LedgeRPG.Core.InvalidActionException>(refusal.Cause);
            Assert.Equal(refusal.Cause.Message, refusal.Reason);
            Assert.Equal("LedgeRPG.Core.InvalidActionException", refusal.CauseType);
            // The shared contract is unchanged: Apply says the same, and nothing more.
            Assert.Equal(outcome, adapter.Apply(initial, new RPGAction((RPGActionKind)999), out var again));
            Assert.Same(initial, again);
        }

        [Fact]
        public void TryApply_NullAction_IsTyped_AndAnAppliedActionHasNoRefusal()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (LedgeRPGRulesAdapter)module.Rules;
            var initial = (RPGState)module.CreateInitialState(DefaultConfig);

            Assert.Equal(ApplyOutcome.Rejected, adapter.TryApply(initial, null, out var same, out var none));
            Assert.Same(initial, same);
            Assert.Equal(RulesRefusalCode.NullAction, none.Code);
            Assert.False(string.IsNullOrWhiteSpace(none.Reason));
            Assert.Null(none.Cause);

            Assert.Equal(ApplyOutcome.Applied, adapter.TryApply(initial, new RPGAction(RPGActionKind.Rest), out var rested, out var ok));
            Assert.Null(ok);
            Assert.Equal(initial.Step + 1, rested.Step);
            // Stateless: nothing about the last call is kept on the adapter (no property to read; the same input, the same answer).
            Assert.Equal(ApplyOutcome.Rejected, adapter.TryApply(initial, null, out _, out var second));
            Assert.Equal(none.Reason, second.Reason);
        }

        [Fact]
        public void TryApply_AfterTheEpisodeEnded_CarriesCoresTerminationMessage()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (LedgeRPGRulesAdapter)module.Rules;
            var state = (RPGState)module.CreateInitialState(DefaultConfig);
            for (int i = 0; i < 10000 && !state.Done; i++)
                Assert.Equal(ApplyOutcome.Applied, adapter.TryApply(state, new RPGAction(RPGActionKind.Rest), out state, out _));
            Assert.True(state.Done);

            Assert.Equal(ApplyOutcome.Rejected, adapter.TryApply(state, new RPGAction(RPGActionKind.Rest), out var after, out var refusal));
            Assert.Same(state, after);
            Assert.Equal(RulesRefusalCode.RulesRefused, refusal.Code);
            Assert.StartsWith("episode already terminated (", refusal.Reason);
        }

        [Fact]
        public void ApplyReturnsRejectedOnNullAction()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var initial = (RPGState)module.CreateInitialState(DefaultConfig);

            var outcome = adapter.Apply(initial, null, out var unchanged);

            Assert.Equal(ApplyOutcome.Rejected, outcome);
            Assert.Same(initial, unchanged);
        }

        [Fact]
        public void GetStateHashIsStableAcrossCalls()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var state = (RPGState)module.CreateInitialState(DefaultConfig);

            long h1 = adapter.GetStateHash(state);
            long h2 = adapter.GetStateHash(state);
            Assert.Equal(h1, h2);
        }

        [Fact]
        public void GetStateHashDiffersAfterApply()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var initial = (RPGState)module.CreateInitialState(DefaultConfig);

            long initialHash = adapter.GetStateHash(initial);
            adapter.Apply(initial, new RPGAction(RPGActionKind.Rest), out var advanced);
            long advancedHash = adapter.GetStateHash(advanced);

            Assert.NotEqual(initialHash, advancedHash);
        }

        [Fact]
        public void GetStateHashMatchesAcrossTwoIdenticallySeededInitials()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var a = (RPGState)module.CreateInitialState(DefaultConfig);
            var b = (RPGState)module.CreateInitialState(DefaultConfig);

            Assert.Equal(adapter.GetStateHash(a), adapter.GetStateHash(b));
        }

        [Fact]
        public void ProjectStateForReturnsIdentityInV0()
        {
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var state = (RPGState)module.CreateInitialState(DefaultConfig);

            var projected = adapter.ProjectStateFor(state, new SeatId(0));

            Assert.Same(state, projected);
        }

        [Fact]
        public void GetStateHashForSeatEqualsGetStateHashInV0()
        {
            // Default RulesAdapterBase.GetStateHashForSeat implementation is
            // GetStateHash(ProjectStateFor(state, seat)) — in V0 projection is
            // identity so the two should agree exactly.
            var module = new LedgeRPGGameModule();
            var adapter = (IRulesAdapter<RPGState, RPGAction>)module.Rules;
            var state = (RPGState)module.CreateInitialState(DefaultConfig);

            long canonical = adapter.GetStateHash(state);
            long seatView = adapter.GetStateHashForSeat(state, new SeatId(0));

            Assert.Equal(canonical, seatView);
        }

        [Fact]
        public void NonGenericApplyDelegatesToTypedApply()
        {
            // Sanity-check the object-shape bridge in RulesAdapterBase: the
            // server registry holds IRulesAdapter (non-generic) and we need
            // that path to round-trip correctly.
            var module = new LedgeRPGGameModule();
            IRulesAdapter nonGeneric = module.Rules;
            object state = module.CreateInitialState(DefaultConfig);
            object action = new RPGAction(RPGActionKind.Rest);

            var outcome = nonGeneric.Apply(state, action, out var advanced);

            Assert.Equal(ApplyOutcome.Applied, outcome);
            Assert.IsType<RPGState>(advanced);
            Assert.Equal(1, ((RPGState)advanced).Step);
        }
    }
}
