using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// TEST DOUBLE - NOT CARD GAMEPLAY. A scripted stand-in for a card-game port, used only by these tests to drive the accepted
    /// handoff and the inbound result path (duplicates, wrong ids, late results). It resolves nothing: it echoes one fixed, labelled
    /// outcome. It lives in the test project, is never shipped, and is never counted as card gameplay.
    internal sealed class ScriptedEncounterPortTestDouble : IEncounterPort
    {
        public const string Label = "TEST DOUBLE - not card gameplay";
        public string Name => "scripted port (" + Label + ")";
        public List<EncounterRequest> Received { get; } = new List<EncounterRequest>();

        public EncounterHandoff Submit(EncounterRequest request)
        {
            Received.Add(request);
            return new EncounterHandoff(EncounterHandoffStatus.Accepted, Name, Label);
        }

        public static EncounterResult ResultFor(EncounterRequest request) =>
            new EncounterResult(request.RequestId, EncounterResultKind.Resolved, "scripted", Label);
    }

    /// TEST DOUBLE - NOT CARD GAMEPLAY. A port that answers inside Submit (synchronously), to pin that the director keeps no stale
    /// handoff for an encounter that closed before Submit returned. Resolves nothing; echoes the labelled outcome.
    internal sealed class SynchronousEncounterPortTestDouble : IEncounterPort
    {
        public string Name => "synchronous port (" + ScriptedEncounterPortTestDouble.Label + ")";
        public BrickEncounters Director { get; set; }
        public EncounterApplyStatus? Answered { get; private set; }

        public EncounterHandoff Submit(EncounterRequest request)
        {
            Answered = Director.Apply(ScriptedEncounterPortTestDouble.ResultFor(request), request.Mode);
            return new EncounterHandoff(EncounterHandoffStatus.Accepted, Name, ScriptedEncounterPortTestDouble.Label);
        }
    }

    /// Round 18: the encounter slice (BrickEncounters) on the real walker and the demo's real world (the round-10 board inside its
    /// procedural ground), with the demo's own start and the wanderer where the demo puts it. Round 18 review: the return hands back
    /// the movement left in the turn and moving on spends it first (WalkOn); the return records the mode active when it closed.
    public class BrickEncounterTests
    {
        private readonly ITestOutputHelper _output;
        public BrickEncounterTests(ITestOutputHelper output) { _output = output; }

        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);

        // The demo's start (BrickChunkBootstrap.MarkerStart) and the slice's setup (BrickChunkBootstrap's encounter constants).
        private static readonly WalkCell Start = C(1, 0, 2);
        private static readonly WalkCell WandererCell = C(3, 1, 3);
        private static readonly ActorId UnitId = new ActorId("rpg.unit.1");
        private static readonly ActorId WandererId = new ActorId("rpg.npc.1");

        // The probe route: start -> [4,4] f3 passes the wanderer: [2,0] (out of contact), [2,1] rubble (contact), [3,2] (contact),
        // [3,3], [4,4] (out). 1.0 + 2.0 + 1.0 + 1.0 + 1.0 = 6.0 in all, one turn.
        private static readonly WalkCell Destination = C(4, 4, 3);
        private static readonly WalkCell ContactCell = C(2, 1, 3);
        private static readonly WalkCell[] RouteLeftAtContact = { C(2, 1, 3), C(3, 2, 3), C(3, 3, 3), C(4, 4, 3) };
        // The way home from [4,4]: [3,3] (out), [3,2] (contact), [2,1] (contact), [2,0] (out), [1,0]. 6.0 in all.
        private static readonly WalkCell Home = C(1, 0, 2);
        private static readonly WalkCell[] RouteHomeLeftAtContact = { C(3, 2, 3), C(2, 1, 3), C(2, 0, 3), C(1, 0, 2) };

        private static BrickWorld NewWorld() => new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());

        private static (BrickWalker walker, BrickEncounters enc, UnavailableEncounterPort port) Slice()
        {
            var walker = new BrickWalker(NewWorld(), Start);
            var port = new UnavailableEncounterPort();
            var enc = new BrickEncounters(walker, UnitId, new[] { new MapActor(WandererId, "wanderer", WandererCell) }, port);
            return (walker, enc, port);
        }

        private static (BrickWalker walker, BrickEncounters enc, ScriptedEncounterPortTestDouble port) SliceWithTestDouble()
        {
            var walker = new BrickWalker(NewWorld(), Start);
            var port = new ScriptedEncounterPortTestDouble();
            var enc = new BrickEncounters(walker, UnitId, new[] { new MapActor(WandererId, "wanderer", WandererCell) }, port);
            return (walker, enc, port);
        }

        private static string Route(IEnumerable<WalkCell> cells) => string.Join(" > ", cells);

        /// The demo's live loop, as BrickChunkBootstrap.Update runs it: each frame, live mode moves the order on itself (WalkOn) when
        /// the unit has an order, is not walking and is not stalled (BrickLive.ShouldAdvance), and the slice allows it. Counts the new
        /// turns live mode started and the same-turn walks (movement an encounter left).
        private static (int newTurns, int resumes) LiveTicks(BrickEncounters enc, int frames)
        {
            int newTurns = 0, resumes = 0;
            bool stalled = false;
            for (int f = 0; f < frames; f++)
            {
                if (!(BrickLive.ShouldAdvance(MoveMode.Live, enc.Walker.HasOrder, walking: false, stalled) && enc.AllowsLiveAdvance)) continue;
                int turn = enc.Walker.Turn;
                var step = enc.WalkOn(0, MoveMode.Live);
                if (enc.Walker.Turn != turn) newTurns++;
                else resumes++;
                stalled = BrickLive.Stalled(step, enc.Walker.HasOrder);
            }
            return (newTurns, resumes);
        }

        // ------------------------------------------------------------------ actors

        [Fact]
        public void TwoActorsWithDistinctIds()
        {
            var (_, enc, _) = Slice();
            Assert.Equal(UnitId, enc.Unit);
            Assert.Single(enc.Actors);
            Assert.Equal(WandererId, enc.Actors[0].Id);
            Assert.NotEqual(enc.Unit, enc.Actors[0].Id);
            Assert.Equal("rpg.unit.1", enc.Unit.Value);
            Assert.Equal("rpg.npc.1", enc.Actors[0].Id.Value);

            var world = NewWorld();
            Assert.Throws<ArgumentException>(() => new BrickEncounters(new BrickWalker(world, Start), UnitId,
                new[] { new MapActor(UnitId, "a second unit 1", WandererCell) }, new UnavailableEncounterPort()));
            Assert.Throws<ArgumentException>(() => new BrickEncounters(new BrickWalker(world, Start), UnitId,
                new[] { new MapActor(WandererId, "a", WandererCell), new MapActor(WandererId, "b", C(4, 4, 3)) }, new UnavailableEncounterPort()));
            Assert.Throws<ArgumentException>(() => new ActorId(" "));
            Assert.Throws<ArgumentException>(() => new BrickEncounters(new BrickWalker(world, Start), UnitId,
                new[] { new MapActor(WandererId, "nowhere", C(3, 1, 9)) }, new UnavailableEncounterPort()));
        }

        [Fact]
        public void TheWandererStandsOutOfContactWithTheStartAndIsArmed()
        {
            var (walker, enc, _) = Slice();
            var world = walker.World;
            Assert.True(world.IsCell(WandererCell));
            Assert.False(EncounterRule.InContact(world, Start, WandererCell));
            Assert.True(enc.IsArmed(WandererId));
            Assert.Equal(EncounterPhase.Roaming, enc.Phase);
            Assert.Same(enc, walker.StepGate);
            // The contact ring round the wanderer, as the rule gives it (the cells one Walk link from it, and its own).
            Assert.True(EncounterRule.InContact(world, ContactCell, WandererCell));
            Assert.True(EncounterRule.InContact(world, C(3, 2, 3), WandererCell));
            Assert.True(EncounterRule.InContact(world, WandererCell, WandererCell));
            Assert.False(EncounterRule.InContact(world, C(2, 0, 3), WandererCell));
            Assert.False(EncounterRule.InContact(world, C(3, 3, 3), WandererCell));
        }

        [Fact]
        public void AnActorInContactWithTheStartIsDisarmedUntilTheUnitWalksAway()
        {
            var walker = new BrickWalker(NewWorld(), ContactCell); // the unit starts next to the wanderer
            var enc = new BrickEncounters(walker, UnitId, new[] { new MapActor(WandererId, "wanderer", WandererCell) }, new UnavailableEncounterPort());
            Assert.False(enc.IsArmed(WandererId));
            var step = enc.Issue(C(3, 2, 3), MoveMode.TurnBased); // still in contact: no encounter
            Assert.True(step.Accepted && step.Arrived);
            Assert.Equal(0, enc.RequestsRaised);
            Assert.False(enc.IsArmed(WandererId));
            enc.Issue(C(3, 3, 3), MoveMode.TurnBased); // out of contact: armed again
            Assert.True(enc.IsArmed(WandererId));
            var back = enc.Issue(C(3, 2, 3), MoveMode.TurnBased); // back in: met
            Assert.Equal(1, enc.RequestsRaised);
            Assert.Equal(C(3, 2, 3), enc.Open.InitiatorCell);
            Assert.True(back.Arrived);
            Assert.StartsWith("arrived; met wanderer (rpg.npc.1)", back.Note);
        }

        // ------------------------------------------------------------------ what cannot start an encounter

        [Fact]
        public void PreviewsPlansAndForecastsNeverAskTheGate()
        {
            var (walker, enc, port) = Slice();
            var before = EncounterResume.Of(walker, MoveMode.TurnBased);
            // Every way the demo looks ahead: a hover's plan, a single link's preview, a turn forecast, the path tree.
            foreach (var target in new[] { Destination, ContactCell, WandererCell, C(3, 2, 3), Home })
            {
                var plan = walker.Plan(target);
                walker.Preview(target);
                if (plan.Path.Count >= 2) TurnForecast.For(walker.World, plan, BrickWalker.AllowanceTenths);
            }
            var through = walker.Plan(Destination);
            Assert.Equal(WalkPlanKind.Move, through.Kind);
            Assert.Contains(ContactCell, through.Path); // the previewed route does cross the wanderer's contact
            Assert.False(walker.NextStepPayable);       // a preview leaves no order behind
            Assert.Equal(0, enc.StepsChecked);
            Assert.Equal(0, enc.RequestsRaised);
            Assert.Equal(0, port.Offered);
            Assert.True(before.Matches(walker));
        }

        [Fact]
        public void StandingStillNeverStartsAnEncounter()
        {
            var (walker, enc, _) = Slice();
            // Live ticks with no order (WalkOn: a new turn each time), and explicit ends of turn (the end-turn key's AdvanceTurn), at every time tier.
            for (int tick = 0; tick < 6; tick++)
            {
                enc.WalkOn(tick % 3, tick % 2 == 0 ? MoveMode.TurnBased : MoveMode.Live);
                enc.AdvanceTurn(tick % 3, MoveMode.TurnBased);
            }
            Assert.Equal(13, walker.Turn);
            // An order to the unit's own cell is refused and walks nothing.
            var here = enc.Issue(Start, MoveMode.TurnBased);
            Assert.False(here.Accepted);
            Assert.Equal(0, enc.StepsChecked);
            Assert.Equal(0, enc.RequestsRaised);
            Assert.Equal(Start, walker.Position);
        }

        [Fact]
        public void EarlierSingleCommitsDoNotAskTheGate()
        {
            // Pinned as documented debt (D7): TryStep and TryMove (round 8 / 12 commits the demo no longer calls) bypass the gate.
            var (walker, enc, _) = Slice();
            var plan = walker.TryMove(C(3, 2, 3));
            Assert.True(plan.CanMove);
            Assert.Equal(0, enc.StepsChecked);
            Assert.Equal(0, enc.RequestsRaised);
        }

        // ------------------------------------------------------------------ one request per contact

        [Fact]
        public void AnAcceptedOrderStopsAtTheContactAndRaisesOneRequest()
        {
            var (walker, enc, port) = Slice();
            var plan = walker.Plan(Destination);
            _output.WriteLine($"planned: {Route(plan.Path)} for {plan.CostTenths}");
            Assert.Equal(new[] { Start, C(2, 0, 3), ContactCell, C(3, 2, 3), C(3, 3, 3), Destination }, plan.Path.ToArray());
            Assert.Equal(60, plan.CostTenths);

            var step = enc.Issue(Destination, MoveMode.TurnBased);
            _output.WriteLine($"walked: {Route(step.Walked)}; {step}");
            Assert.True(step.Accepted);
            Assert.False(step.Arrived);
            Assert.Equal(new[] { Start, C(2, 0, 3), ContactCell }, step.Walked.ToArray());
            Assert.Equal(30, step.SpentTenths);
            Assert.Equal("stopped: met wanderer (rpg.npc.1) on [3,1] f3", step.Note);
            Assert.Equal(2, enc.StepsChecked); // one per committed step, no more

            Assert.Equal(ContactCell, walker.Position);
            Assert.Equal(50, walker.RemainingTenths);
            Assert.Equal(1, walker.Turn);
            Assert.Equal(RouteLeftAtContact, walker.OrderPath.ToArray());
            Assert.True(walker.NextStepPayable); // the stop left movement that still pays the next step

            Assert.Equal(1, enc.RequestsRaised);
            Assert.Equal(EncounterPhase.Pending, enc.Phase);
            var request = enc.Open;
            Assert.Equal("rpg-encounter-0001", request.RequestId);
            Assert.Equal(1, request.Sequence);
            Assert.Equal(UnitId, request.Initiator);
            Assert.Equal(WandererId, request.Target);
            Assert.Equal(new[] { UnitId, WandererId }, request.Participants.ToArray());
            Assert.Equal(ContactCell, request.InitiatorCell);
            Assert.Equal(WandererCell, request.TargetCell);
            Assert.Equal(1, request.Turn);
            Assert.Equal(MoveMode.TurnBased, request.Mode);
            Assert.True(request.Resume.Matches(walker));
            Assert.Equal(RouteLeftAtContact, request.Resume.OrderPath.ToArray());
            Assert.False(enc.IsArmed(WandererId));

            Assert.Equal(1, port.Offered);
            Assert.Equal(EncounterHandoffStatus.Unavailable, enc.OpenHandoff.Status);
            Assert.Equal(UnavailableEncounterPort.MissingCapability, enc.OpenHandoff.Detail);
        }

        [Fact]
        public void ArrivingOnAContactCellRaisesItToo()
        {
            var (walker, enc, _) = Slice();
            var step = enc.Issue(ContactCell, MoveMode.TurnBased);
            Assert.True(step.Arrived);
            Assert.False(walker.HasOrder);
            Assert.StartsWith("arrived; met wanderer", step.Note);
            Assert.Equal(1, enc.RequestsRaised);
            Assert.Empty(enc.Open.Resume.OrderPath);
        }

        [Fact]
        public void RequestsAreDeterministic()
        {
            string Run()
            {
                var (walker, enc, _) = Slice();
                enc.Issue(Destination, MoveMode.TurnBased);
                enc.Withdraw(MoveMode.TurnBased);
                enc.WalkOn(0, MoveMode.TurnBased);
                enc.Issue(Home, MoveMode.Live);
                return string.Join(" | ", enc.Requests.Select(r => $"{r} :: {r.Resume}"));
            }
            string a = Run(), b = Run();
            _output.WriteLine(a);
            Assert.Equal(a, b);
            Assert.Contains("rpg-encounter-0001", a);
            Assert.Contains("rpg-encounter-0002", a);
        }

        [Fact]
        public void TwoActors_ResumingMeetsTheSecond_EachRequestedOnceAndRearmedBySeparation()
        {
            // A second actor on [4,2] f3: in contact with [3,2] and [3,3], not with the start, [2,0], [2,1] or [4,4].
            var second = new ActorId("rpg.npc.2");
            var walker = new BrickWalker(NewWorld(), Start);
            var enc = new BrickEncounters(walker, UnitId,
                new[] { new MapActor(second, "second", C(4, 2, 3)), new MapActor(WandererId, "wanderer", WandererCell) }, new UnavailableEncounterPort());
            Assert.True(enc.IsArmed(WandererId) && enc.IsArmed(second));

            enc.Issue(Destination, MoveMode.TurnBased); // the wanderer at [2,1]
            Assert.Equal("rpg-encounter-0001", enc.Open.RequestId);
            Assert.Equal(WandererId, enc.Open.Target);
            enc.Withdraw(MoveMode.TurnBased);

            var resumed = enc.WalkOn(0, MoveMode.TurnBased); // same turn: [3,2] meets the second actor at once
            Assert.Equal(new[] { ContactCell, C(3, 2, 3) }, resumed.Walked.ToArray());
            Assert.Equal(1, walker.Turn);
            Assert.Equal(40, walker.RemainingTenths);
            Assert.Equal("rpg-encounter-0002", enc.Open.RequestId);
            Assert.Equal(second, enc.Open.Target);
            Assert.Equal(new[] { UnitId, second }, enc.Open.Participants.ToArray());
            Assert.False(enc.IsArmed(WandererId)); // [3,2] is still in the wanderer's contact
            Assert.False(enc.IsArmed(second));
            enc.Withdraw(MoveMode.TurnBased);

            var last = enc.WalkOn(0, MoveMode.TurnBased); // [3,3]: the wanderer re-arms, the second stays disarmed; [4,4]: it re-arms
            Assert.True(last.Arrived);
            Assert.Equal(Destination, walker.Position);
            Assert.Equal(1, walker.Turn);
            Assert.Equal(20, walker.RemainingTenths);
            Assert.Equal(2, enc.RequestsRaised);
            Assert.True(enc.IsArmed(WandererId) && enc.IsArmed(second));
            Assert.Equal(1, enc.TimesMet(WandererId));
            Assert.Equal(1, enc.TimesMet(second));
        }

        // ------------------------------------------------------------------ the hold, in both modes

        [Fact]
        public void AnOpenEncounterHoldsOrdersAndTurnsInBothModes()
        {
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.TurnBased);
            var frozen = enc.Open.Resume;
            foreach (var mode in new[] { MoveMode.TurnBased, MoveMode.Live })
            {
                var moveOn = enc.WalkOn(0, mode); // live mode's own move-on
                Assert.False(moveOn.Accepted);
                Assert.Null(moveOn.Plan);
                Assert.Equal(BrickEncounters.PausedNote, moveOn.Note);
                Assert.Equal(WalkRefusalCode.Held, moveOn.Refusal.Code); // round 19 (D1): typed
                var endTurn = enc.AdvanceTurn(0, mode); // the end-turn key (Enter, round 19)
                Assert.False(endTurn.Accepted);
                Assert.Equal(WalkRefusalCode.Held, endTurn.Refusal.Code);
                var order = enc.Issue(Home, mode); // a new click order
                Assert.False(order.Accepted);
                Assert.Equal(WalkRefusalCode.Held, order.Refusal.Code);
                Assert.False(enc.CancelOrder()); // the order is part of what is handed back
                Assert.Equal(WalkRefusalCode.Held, enc.LastCommandRefusal.Code);
                Assert.False(enc.AllowsLiveAdvance);
                Assert.True(frozen.Matches(walker));
            }
            Assert.Equal(8, enc.CommandsHeld); // round 19: a held cancel counts too (4 commands x 2 modes)
            Assert.Equal(1, enc.RequestsRaised);
            Assert.Equal(2, enc.StepsChecked);
        }

        [Fact]
        public void LiveModeHoldsWhileOpen_ThenWalksOnInTheSameTurnWithTheMovementLeft()
        {
            // Round 18 review (both reviewers): the earlier version of this test pinned a NEW turn here (turn 2 with 8.0). The return
            // hands back 5.0 in turn 1 and the rest of the route costs 3.0, so live mode must finish it in turn 1 with 2.0 left.
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.Live); // met at [2,1] with 5.0 left; three steps (3.0) left
            Assert.True(walker.HasOrder);
            Assert.True(BrickLive.ShouldAdvance(MoveMode.Live, walker.HasOrder, false, false)); // without the hold, live would walk on
            Assert.Equal((0, 0), LiveTicks(enc, 30));
            Assert.Equal(1, walker.Turn);
            Assert.Equal(ContactCell, walker.Position);
            Assert.Equal(MoveMode.Live, enc.Open.Mode);

            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(MoveMode.Live));
            Assert.Equal((0, 1), LiveTicks(enc, 30)); // no new turn: [3,2] (in contact, not raised again), [3,3], [4,4]
            Assert.Equal(Destination, walker.Position);
            Assert.Equal(1, walker.Turn);
            Assert.Equal(20, walker.RemainingTenths);
            Assert.False(walker.HasOrder);
            Assert.Equal(1, enc.RequestsRaised);
            Assert.True(enc.IsArmed(WandererId)); // [3,3] is out of contact: armed again
        }

        [Theory]
        [InlineData("withdraw")]
        [InlineData("delivered result (test double)")]
        public void LiveContactWithMovementLeft_ResumesAndFinishesInTheSameTurn_WhicheverWayItCloses(string close)
        {
            var (walker, enc, _) = SliceWithTestDouble();
            enc.Issue(Destination, MoveMode.Live);
            var open = enc.Open;
            Assert.Equal(50, walker.RemainingTenths);
            Assert.Equal((0, 0), LiveTicks(enc, 10));
            var status = close == "withdraw" ? enc.Withdraw(MoveMode.Live)
                                             : enc.Apply(ScriptedEncounterPortTestDouble.ResultFor(open), MoveMode.Live);
            Assert.Equal(EncounterApplyStatus.Applied, status);
            Assert.True(enc.LastReturn.SameAs(open.Resume)); // handed back exactly (same mode: live both times)
            Assert.True(walker.NextStepPayable);
            Assert.Equal((0, 1), LiveTicks(enc, 10));
            Assert.Equal(Destination, walker.Position);
            Assert.Equal(1, walker.Turn);
            Assert.Equal(20, walker.RemainingTenths);
            Assert.Equal(1, enc.ResultsApplied);
        }

        [Fact]
        public void LiveModesOwnMoveOnCanMeetAnActor_AndThenHolds_AndResumesInThatTurn()
        {
            var (walker, enc, _) = Slice();
            var away = enc.Issue(C(-2, 0, 4), MoveMode.Live); // 3.0 west, away from the wanderer: 5.0 left
            Assert.True(away.Arrived);
            Assert.Equal(50, walker.RemainingTenths);
            var order = enc.Issue(Destination, MoveMode.Live); // the contact at [3,2] is 5.8 away: not this turn
            Assert.True(order.Accepted);
            Assert.False(order.Arrived);
            Assert.Equal(0, enc.RequestsRaised);
            Assert.False(walker.NextStepPayable); // the turn's movement is spent as far as it goes: the next part needs a new turn

            Assert.Equal((1, 0), LiveTicks(enc, 30)); // live mode starts turn 2, walks into contact, then holds
            Assert.Equal(1, enc.RequestsRaised);
            var open = enc.Open;
            Assert.Equal(MoveMode.Live, open.Mode);
            Assert.Equal(2, open.Turn);
            Assert.Equal(C(3, 2, 3), open.InitiatorCell);
            Assert.Equal(70, walker.RemainingTenths);
            Assert.True(open.Resume.Matches(walker));

            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(MoveMode.Live));
            Assert.Equal((0, 1), LiveTicks(enc, 30)); // still turn 2: [3,3] (out of contact), [4,4]
            Assert.Equal(Destination, walker.Position);
            Assert.Equal(2, walker.Turn);
            Assert.Equal(50, walker.RemainingTenths);
            Assert.Equal(1, enc.RequestsRaised);
        }

        [Fact]
        public void ContactWithNothingLeft_LiveStartsTheNextTurnOnlyBecauseTheNextStepDoesNotFit()
        {
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.TurnBased);
            enc.Withdraw(MoveMode.TurnBased);
            enc.WalkOn(0, MoveMode.TurnBased); // turn 1 goes on: arrives on [4,4] with 2.0 left
            Assert.Equal(20, walker.RemainingTenths);
            enc.Issue(Home, MoveMode.Live); // [3,3] 1.0, [3,2] 1.0: met with 0.0 left
            Assert.Equal(0, walker.RemainingTenths);
            Assert.Equal(RouteHomeLeftAtContact, walker.OrderPath.ToArray());
            Assert.False(walker.NextStepPayable); // [2,1] rubble costs 2.0
            enc.Withdraw(MoveMode.Live);
            Assert.Equal((1, 0), LiveTicks(enc, 30)); // turn 2 walks [2,1], [2,0], home
            Assert.Equal(Home, walker.Position);
            Assert.Equal(2, walker.Turn);
            Assert.Equal(2, enc.RequestsRaised);
        }

        [Fact]
        public void TurnBasedEndTurnAfterTheReturn_EndsTheTurn_TheMovementLeftIsNotSpentFirst()
        {
            // Round 19 (D10 revisited; supersedes round 18's "Space walks on with the movement left"): the end-turn key (Enter) is
            // AdvanceTurn: a new turn at once. The 5.0 handed back is not spent first (and, as at any end of turn, not carried).
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.TurnBased);
            enc.Withdraw(MoveMode.TurnBased);
            Assert.True(walker.NextStepPayable);
            Assert.Equal((ContactCell, 1, 50), (walker.Position, walker.Turn, walker.RemainingTenths));
            var end = enc.AdvanceTurn(0, MoveMode.TurnBased); // Enter
            Assert.True(end.Accepted);
            Assert.True(end.Arrived);
            Assert.Equal(new[] { ContactCell, C(3, 2, 3), C(3, 3, 3), Destination }, end.Walked.ToArray());
            Assert.Equal((Destination, 2, 50), (walker.Position, walker.Turn, walker.RemainingTenths)); // turn 2's 8.0 paid the 3.0
            Assert.Equal(1, enc.RequestsRaised); // [3,2] is still in contact: not raised again
            var again = enc.AdvanceTurn(0, MoveMode.TurnBased); // Enter with no order: a new turn, as always
            Assert.False(again.Accepted);
            Assert.Equal(WalkRefusalCode.NoOrder, again.Refusal.Code);
            Assert.Equal((3, 80), (walker.Turn, walker.RemainingTenths));
        }

        [Fact]
        public void TurnBasedResumeAfterTheReturn_AClickOnTheDestinationAgain_SpendsTheMovementLeftInTheSameTurn()
        {
            // Round 19: resuming is not ending the turn. A click on the destination again is a new order from where the unit
            // stands, walked with the 5.0 handed back in turn 1.
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.TurnBased);
            enc.Withdraw(MoveMode.TurnBased);
            int issued = walker.OrdersIssued;
            var click = enc.Issue(Destination, MoveMode.TurnBased);
            Assert.True(click.Arrived);
            Assert.Equal((Destination, 1, 20), (walker.Position, walker.Turn, walker.RemainingTenths));
            Assert.Equal(issued + 1, walker.OrdersIssued);
            Assert.Equal(1, enc.RequestsRaised);
        }

        [Fact]
        public void ResumeOrder_WalksOnInTheSameTurn_OrRefusesWithoutChangingAnything()
        {
            // Round 19: the walker's own resume (an API; no key calls it): the kept route on with the movement left in this turn.
            var (walker, enc, _) = Slice();
            Assert.Equal(WalkRefusalCode.NoOrder, walker.ResumeOrder().Refusal.Code); // nothing to resume
            enc.Issue(Destination, MoveMode.TurnBased);
            var frozen = enc.Open.Resume;
            Assert.Equal(WalkRefusalCode.Held, walker.ResumeOrder().Refusal.Code); // the encounter is open: held
            Assert.True(frozen.Matches(walker));
            enc.Withdraw(MoveMode.TurnBased);
            var resumed = walker.ResumeOrder();
            Assert.True(resumed.Accepted && resumed.Arrived);
            Assert.Null(resumed.Refusal);
            Assert.Null(walker.LastRefusal);
            Assert.Equal((Destination, 1, 20), (walker.Position, walker.Turn, walker.RemainingTenths));

            // The next step does not fit this turn: NeedsNewTurn, and nothing changes.
            var w = new BrickWalker(NewWorld(), Start);
            var order = w.Issue(C(-2, 0, 4)); // 3.0 west
            Assert.True(order.Arrived);
            var far = w.Issue(Destination); // the first steps east are paid; the next part needs a new turn
            Assert.True(far.Accepted && !far.Arrived);
            Assert.False(w.NextStepPayable);
            var before = (w.Position, w.Turn, w.RemainingTenths, w.OrderPath.ToArray(), w.Spent, w.Steps);
            var refused = w.ResumeOrder();
            Assert.False(refused.Accepted);
            Assert.Equal(WalkRefusalCode.NeedsNewTurn, refused.Refusal.Code);
            Assert.Contains("needs a new turn", refused.Refusal.Reason);
            Assert.Equal(before.Position, w.Position);
            Assert.Equal((before.Turn, before.RemainingTenths, before.Spent, before.Steps), (w.Turn, w.RemainingTenths, w.Spent, w.Steps));
            Assert.Equal(before.Item4, w.OrderPath.ToArray());
        }

        // ------------------------------------------------------------------ the mode recorded at the return

        [Fact]
        public void ModeSwitchedWhileHeld_TurnBasedToLive_TheReturnRecordsTheActiveMode()
        {
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.TurnBased); // entered turn-based
            var open = enc.Open;
            // The player presses L while held and does NOT switch back before withdrawing.
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(MoveMode.Live));
            Assert.Equal(MoveMode.Live, enc.LastReturn.Mode);
            Assert.Equal(MoveMode.TurnBased, enc.LastClosed.Resume.Mode);
            Assert.Same(open, enc.LastClosed);
            Assert.True(enc.LastReturn.SameStateAs(open.Resume));
            Assert.False(enc.LastReturn.SameAs(open.Resume)); // the mode differs, and the record says so
            string banner = BrickEncounterText.Banner(enc);
            _output.WriteLine(banner);
            Assert.Contains("live (entered turn-based)", banner);
            Assert.Equal((0, 1), LiveTicks(enc, 10)); // the active mode, live, walks on in the same turn
            Assert.Equal(Destination, walker.Position);
            Assert.Equal(1, walker.Turn);
        }

        [Fact]
        public void ModeSwitchedWhileHeld_LiveToTurnBased_TheReturnRecordsTheActiveMode()
        {
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.Live); // entered live
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(MoveMode.TurnBased));
            Assert.Equal(MoveMode.TurnBased, enc.LastReturn.Mode);
            Assert.Equal(MoveMode.Live, enc.LastClosed.Resume.Mode);
            Assert.Contains("turn-based (entered live)", BrickEncounterText.Banner(enc));
            Assert.Equal(ContactCell, walker.Position); // turn-based: nothing walks until the player moves it on
            Assert.True(walker.HasOrder);
            enc.WalkOn(0, MoveMode.TurnBased);
            Assert.Equal(Destination, walker.Position);
            Assert.Equal(1, walker.Turn);
        }

        // ------------------------------------------------------------------ results: exactly once

        [Fact]
        public void AResultIsAppliedExactlyOnce_WithTheLabelledTestDouble()
        {
            var (walker, enc, port) = SliceWithTestDouble();
            enc.Issue(Destination, MoveMode.TurnBased);
            var request = enc.Open;
            Assert.Single(port.Received);
            Assert.Same(request, port.Received[0]);
            Assert.True(enc.OpenHandoff.IsAccepted);
            Assert.Contains(ScriptedEncounterPortTestDouble.Label, enc.OpenHandoff.Detail);

            var wrong = new EncounterResult("rpg-encounter-9999", EncounterResultKind.Resolved, "scripted", ScriptedEncounterPortTestDouble.Label);
            Assert.Equal(EncounterApplyStatus.WrongRequest, enc.Apply(wrong, MoveMode.TurnBased));
            Assert.Same(request, enc.Open); // still open, nothing changed
            Assert.Equal(0, enc.ResultsApplied);

            var result = ScriptedEncounterPortTestDouble.ResultFor(request);
            Assert.Equal(EncounterApplyStatus.Applied, enc.Apply(result, MoveMode.TurnBased));
            Assert.Equal(1, enc.ResultsApplied);
            Assert.Equal(1, enc.TimesMet(WandererId));
            Assert.Null(enc.Open);
            Assert.Same(result, enc.LastResult);

            var after = EncounterResume.Of(walker, MoveMode.TurnBased);
            Assert.Equal(EncounterApplyStatus.AlreadyApplied, enc.Apply(result, MoveMode.TurnBased));                                     // the same delivery again
            Assert.Equal(EncounterApplyStatus.AlreadyApplied, enc.Apply(ScriptedEncounterPortTestDouble.ResultFor(request), MoveMode.Live)); // an equal copy
            Assert.Equal(EncounterApplyStatus.AlreadyApplied, enc.Apply(EncounterResult.Withdraw(request), MoveMode.TurnBased));             // a late withdrawal
            Assert.Equal(EncounterApplyStatus.NothingOpen, enc.Withdraw(MoveMode.TurnBased));
            Assert.Equal(EncounterApplyStatus.NothingOpen, enc.Apply(wrong, MoveMode.TurnBased));
            Assert.Equal(1, enc.ResultsApplied);
            Assert.Equal(1, enc.TimesMet(WandererId));
            Assert.Equal(6, enc.ResultsRefused);
            Assert.True(after.Matches(walker));

            // A second encounter: the first request's result still cannot close it.
            enc.WalkOn(0, MoveMode.TurnBased); // walk on (wanderer disarmed at [3,2], armed again at [3,3])
            enc.Issue(Home, MoveMode.TurnBased);
            var second = enc.Open;
            Assert.Equal("rpg-encounter-0002", second.RequestId);
            Assert.Equal(EncounterApplyStatus.AlreadyApplied, enc.Apply(result, MoveMode.TurnBased));
            Assert.Same(second, enc.Open);
            Assert.Equal(EncounterApplyStatus.Applied, enc.Apply(ScriptedEncounterPortTestDouble.ResultFor(second), MoveMode.TurnBased));
            Assert.Equal(2, enc.ResultsApplied);
            Assert.Equal(2, enc.TimesMet(WandererId));
            Assert.All(enc.Applied, r => Assert.Equal(EncounterResultKind.Resolved, r.Kind));
        }

        [Fact]
        public void ASynchronousPortThatAnswersInsideSubmit_LeavesNoStaleHandoff()
        {
            var walker = new BrickWalker(NewWorld(), Start);
            var port = new SynchronousEncounterPortTestDouble();
            var enc = new BrickEncounters(walker, UnitId, new[] { new MapActor(WandererId, "wanderer", WandererCell) }, port);
            port.Director = enc;
            enc.Issue(Destination, MoveMode.TurnBased);
            Assert.Equal(EncounterApplyStatus.Applied, port.Answered);
            Assert.Equal(1, enc.RequestsRaised);
            Assert.Equal(1, enc.ResultsApplied);
            Assert.Null(enc.Open);
            Assert.Null(enc.OpenHandoff); // the handoff belonged to an encounter that closed inside Submit
            Assert.Equal(EncounterPhase.Roaming, enc.Phase);
            Assert.Equal("rpg-encounter-0001", enc.LastClosed.RequestId);
        }

        // ------------------------------------------------------------------ the return

        [Fact]
        public void WithdrawingHandsBackPositionBudgetAndOrder_AndTheBudgetIsSpendable()
        {
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.TurnBased);
            var frozen = enc.Open.Resume;
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(MoveMode.TurnBased));
            Assert.Equal(EncounterResultKind.Withdrawn, enc.LastResult.Kind);
            Assert.Equal(EncounterResult.WithdrawSource, enc.LastResult.Source);
            Assert.True(enc.LastReturn.SameAs(frozen));
            Assert.True(frozen.Matches(walker));
            Assert.Equal(ContactCell, walker.Position);
            Assert.Equal(50, walker.RemainingTenths);
            Assert.Equal(RouteLeftAtContact, walker.OrderPath.ToArray());

            // The handed-back movement is spent this same turn by a new click too: the same destination again walks [3,2] (still in
            // contact: not met again), [3,3] (out: armed again) and [4,4], 3.0 of the 5.0 left.
            var again = enc.Issue(Destination, MoveMode.TurnBased);
            Assert.True(again.Accepted && again.Arrived);
            Assert.Equal(new[] { ContactCell, C(3, 2, 3), C(3, 3, 3), Destination }, again.Walked.ToArray());
            Assert.Equal(30, again.SpentTenths);
            Assert.Equal(1, walker.Turn);
            Assert.Equal(20, walker.RemainingTenths);
            Assert.Equal(1, enc.RequestsRaised);
            Assert.True(enc.IsArmed(WandererId));
        }

        [Fact]
        public void NoImmediateRetrigger_ButWalkingAwayAndBackMeetsAgain()
        {
            var (walker, enc, _) = Slice();
            enc.Issue(Destination, MoveMode.TurnBased);
            enc.Withdraw(MoveMode.TurnBased);
            // WalkOn five times (live mode's move-on; round 18's end-turn key): the first walks the order on in turn 1 (past the
            // wanderer, not met again); the rest are new turns.
            for (int i = 0; i < 5; i++) enc.WalkOn(0, MoveMode.TurnBased);
            Assert.Equal(1, enc.RequestsRaised);
            Assert.Equal(Destination, walker.Position);
            Assert.Equal(5, walker.Turn);
            Assert.True(enc.IsArmed(WandererId));
            // Back home past it: met again, a new request.
            var home = enc.Issue(Home, MoveMode.TurnBased);
            Assert.Equal(new[] { Destination, C(3, 3, 3), C(3, 2, 3) }, home.Walked.ToArray());
            Assert.Equal(2, enc.RequestsRaised);
            Assert.Equal("rpg-encounter-0002", enc.Open.RequestId);
            Assert.Equal(C(3, 2, 3), enc.Open.InitiatorCell);
            enc.Withdraw(MoveMode.TurnBased);
            enc.WalkOn(0, MoveMode.TurnBased); // the 6.0 left pays [2,1] (still in contact: not met again), [2,0], home
            Assert.Equal(Home, walker.Position);
            Assert.Equal(5, walker.Turn);
            Assert.Equal(2, enc.RequestsRaised);
            Assert.Equal(2, enc.TimesMet(WandererId));
        }

        // ------------------------------------------------------------------ the in-player probe's numbers, pinned here first

        [Fact]
        public void TheInPlayerProbeSequence()
        {
            // The legs BrickEncounterSelfTest drives with real input, as director calls (round 19: the end-turn key, Enter, is
            // AdvanceTurn; a click is Issue; live mode's own move-on is WalkOn).
            var (walker, enc, _) = Slice();
            // Leg A: turn-based, met at [2,1] with 5.0 left; withdrawn; a click on the destination again walks on in turn 1.
            enc.Issue(Destination, MoveMode.TurnBased);
            Assert.Equal((ContactCell, 1, 50), (walker.Position, walker.Turn, walker.RemainingTenths));
            enc.Withdraw(MoveMode.TurnBased);
            enc.Issue(Destination, MoveMode.TurnBased);
            Assert.Equal((Destination, 1, 20), (walker.Position, walker.Turn, walker.RemainingTenths));
            // Leg B: Enter (a new turn), live mode, home: met at [3,2] with 6.0 left; withdrawn; live walks home in turn 2.
            enc.AdvanceTurn(0, MoveMode.TurnBased);
            Assert.Equal((2, 80), (walker.Turn, walker.RemainingTenths));
            enc.Issue(Home, MoveMode.Live);
            Assert.Equal(("rpg-encounter-0002", C(3, 2, 3), 60), (enc.Open.RequestId, walker.Position, walker.RemainingTenths));
            Assert.Equal(RouteHomeLeftAtContact, walker.OrderPath.ToArray());
            enc.Withdraw(MoveMode.Live);
            Assert.Equal((0, 1), LiveTicks(enc, 30));
            Assert.Equal((Home, 2, 20), (walker.Position, walker.Turn, walker.RemainingTenths));
            // Leg C: turn-based, Enter (turn 3), [4,4]: met at [2,1] with 5.0 left; L while held; withdrawn in live; live walks on.
            enc.AdvanceTurn(0, MoveMode.TurnBased);
            enc.Issue(Destination, MoveMode.TurnBased);
            Assert.Equal(("rpg-encounter-0003", ContactCell, 3, 50), (enc.Open.RequestId, walker.Position, walker.Turn, walker.RemainingTenths));
            enc.Withdraw(MoveMode.Live);
            Assert.Equal((MoveMode.Live, MoveMode.TurnBased), (enc.LastReturn.Mode, enc.LastClosed.Resume.Mode));
            Assert.Equal((0, 1), LiveTicks(enc, 30));
            Assert.Equal((Destination, 3, 20), (walker.Position, walker.Turn, walker.RemainingTenths));
            // Leg D: live, home with 2.0 left: met at [3,2] with 0.0 left; withdrawn; live starts turn 4 (the next step does not fit).
            enc.Issue(Home, MoveMode.Live);
            Assert.Equal(("rpg-encounter-0004", C(3, 2, 3), 0), (enc.Open.RequestId, walker.Position, walker.RemainingTenths));
            enc.Withdraw(MoveMode.Live);
            Assert.Equal((1, 0), LiveTicks(enc, 30));
            Assert.Equal((Home, 4, 40), (walker.Position, walker.Turn, walker.RemainingTenths));
            Assert.Equal(4, enc.RequestsRaised);
            Assert.Equal(4, enc.ResultsApplied);
            Assert.Equal(4, enc.TimesMet(WandererId));
            // Leg E (round 19): turn-based, [4,4]: met at [2,1] with 1.0 left; withdrawn; Enter ENDS turn 4 (the 1.0 not spent) and
            // turn 5's 8.0 walks the route on: [3,2], [3,3], [4,4] for 3.0.
            enc.Issue(Destination, MoveMode.TurnBased);
            Assert.Equal(("rpg-encounter-0005", ContactCell, 4, 10), (enc.Open.RequestId, walker.Position, walker.Turn, walker.RemainingTenths));
            Assert.Equal(RouteLeftAtContact, walker.OrderPath.ToArray());
            enc.Withdraw(MoveMode.TurnBased);
            Assert.True(walker.NextStepPayable);
            enc.AdvanceTurn(0, MoveMode.TurnBased);
            Assert.Equal((Destination, 5, 50), (walker.Position, walker.Turn, walker.RemainingTenths));
            Assert.Equal(5, enc.RequestsRaised);
            // Leg F (round 19, the keys): Enter with no order, three times (held, the keypad's, both at once): one turn each.
            for (int i = 0; i < 3; i++) enc.AdvanceTurn(0, MoveMode.TurnBased);
            Assert.Equal((Destination, 8, 80), (walker.Position, walker.Turn, walker.RemainingTenths));
        }

        // ------------------------------------------------------------------ the walker without a gate is unchanged

        [Fact]
        public void WithoutAGateTheWalkerWalksAsBefore()
        {
            var plain = new BrickWalker(NewWorld(), Start);
            var step = plain.Issue(Destination);
            Assert.Null(plain.StepGate);
            Assert.True(step.Arrived);
            Assert.Equal("arrived", step.Note);
            Assert.Equal(60, step.SpentTenths);
            var far = new BrickWalker(NewWorld(), Start).Issue(C(7, 5, 3));
            Assert.StartsWith("stopped: the next step costs", far.Note);
        }

        [Fact]
        public void WithoutAGateStop_WalkOnIsExactlyAdvanceTurn()
        {
            // Two walkers, no gate: one moves on by WalkOn, the other by AdvanceTurn, over a long route at changing tiers. After every
            // commit the next step never fits, so the two stay identical step for step.
            var a = new BrickWalker(NewWorld(), Start);
            var b = new BrickWalker(NewWorld(), Start);
            foreach (var dest in new[] { C(7, 5, 3), C(-3, 2, 5), C(9, 6, 3) })
            {
                var ia = a.Issue(dest);
                var ib = b.Issue(dest);
                Assert.Equal(ia.Walked.ToArray(), ib.Walked.ToArray());
                for (int t = 0; t < 4; t++)
                {
                    Assert.False(a.NextStepPayable);
                    var sa = a.WalkOn(t % 2);
                    var sb = b.AdvanceTurn(t % 2);
                    Assert.Equal(sb.Walked.ToArray(), sa.Walked.ToArray());
                    Assert.Equal(sb.Note, sa.Note);
                    Assert.Equal((b.Position, b.Turn, b.RemainingTenths, b.TurnTier), (a.Position, a.Turn, a.RemainingTenths, a.TurnTier));
                }
            }
        }

        // ------------------------------------------------------------------ the words shown

        [Fact]
        public void TheBannerNamesTheBoundaryAndTheWayOut()
        {
            var (walker, enc, _) = Slice();
            string roaming = BrickEncounterText.Banner(enc);
            Assert.Contains("wanderer (rpg.npc.1) on [3,1] f3", roaming);
            enc.Issue(Destination, MoveMode.TurnBased);
            string open = BrickEncounterText.Banner(enc);
            _output.WriteLine(open);
            Assert.Contains("ENCOUNTER rpg-encounter-0001", open);
            Assert.Contains("rpg.unit.1 met wanderer (rpg.npc.1)", open);
            Assert.Contains("UNAVAILABLE", open);
            Assert.Contains(UnavailableEncounterPort.MissingCapability, open);
            Assert.Contains("withdraw", open);
            Assert.Contains("no new order, no end of turn, live mode waits", open);
            enc.Withdraw(MoveMode.TurnBased);
            string back = BrickEncounterText.Banner(enc);
            _output.WriteLine(back);
            Assert.Contains("Back on the map after rpg-encounter-0001 (withdrawn)", back);
            Assert.Contains("walk away to meet again", back);
            Assert.DoesNotContain("entered", back); // same mode in and out
            Assert.True(enc.LastReturn.Matches(walker));
        }
    }
}
