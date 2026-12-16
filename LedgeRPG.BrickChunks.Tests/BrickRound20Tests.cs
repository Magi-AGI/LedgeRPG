using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 20 (round 19 review, Gemini #1; round 19 backlog item 1): resuming an order through the encounter director
    /// (BrickEncounters.ResumeOrder) must raise the contact the resumed walk stops at, exactly once, for the right actors, and
    /// must be refused (Held) by the director while an encounter is open. Two actors, so the resume has a SECOND contact to meet
    /// (the round-19 tests resumed by WalkOn, or with one actor only). Round 20 adjudication: while roaming, it passes the
    /// walker's own refusals (NoOrder, NeedsNewTurn) through, and an accepted resume clears the last refusal.
    public class BrickRound20Tests
    {
        private readonly ITestOutputHelper _output;
        public BrickRound20Tests(ITestOutputHelper output) { _output = output; }

        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);

        // The demo's start and the slice's wanderer (BrickChunkBootstrap), as in BrickEncounterTests.
        private static readonly WalkCell Start = C(1, 0, 2);
        private static readonly WalkCell WandererCell = C(3, 1, 3);
        private static readonly ActorId UnitId = new ActorId("rpg.unit.1");
        private static readonly ActorId WandererId = new ActorId("rpg.npc.1");
        // A second actor on [4,2] f3: in contact with [3,2] and [3,3]; not with the start, [2,0], [2,1] or [4,4].
        private static readonly ActorId SecondId = new ActorId("rpg.npc.2");
        private static readonly WalkCell SecondCell = C(4, 2, 3);
        // The probe route start -> [4,4] f3: [2,0] 1.0, [2,1] rubble 2.0 (the wanderer's contact), [3,2] 1.0 (the second's
        // contact), [3,3] 1.0, [4,4] 1.0: 6.0 in one turn of 8.0.
        private static readonly WalkCell Destination = C(4, 4, 3);
        private static readonly WalkCell FirstContact = C(2, 1, 3);
        private static readonly WalkCell SecondContact = C(3, 2, 3);

        private static BrickWorld NewWorld() => new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());

        private static (BrickWalker walker, BrickEncounters enc, ScriptedEncounterPortTestDouble port) TwoActors()
        {
            var walker = new BrickWalker(NewWorld(), Start);
            var port = new ScriptedEncounterPortTestDouble();
            var enc = new BrickEncounters(walker, UnitId,
                new[] { new MapActor(SecondId, "second", SecondCell), new MapActor(WandererId, "wanderer", WandererCell) }, port);
            return (walker, enc, port);
        }

        [Theory]
        [InlineData(MoveMode.TurnBased)]
        [InlineData(MoveMode.Live)]
        public void ResumeOrder_IntoASecondContact_RaisesExactlyOneRequest_ForTheRightActors(MoveMode mode)
        {
            var (walker, enc, port) = TwoActors();
            Assert.True(enc.IsArmed(WandererId) && enc.IsArmed(SecondId));

            // First contact: the order meets the wanderer on [2,1] with 5.0 left; withdrawn, the map comes back as frozen.
            enc.Issue(Destination, mode);
            Assert.Equal(("rpg-encounter-0001", WandererId), (enc.Open.RequestId, enc.Open.Target));
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(mode));
            Assert.Null(enc.Open);
            Assert.Equal((FirstContact, 1, 50), (walker.Position, walker.Turn, walker.RemainingTenths));
            int raisedBefore = enc.RequestsRaised, offeredBefore = port.Received.Count;

            // The resume, through the director: walks on in the SAME turn with the 5.0 and stops at the second contact.
            var resumed = enc.ResumeOrder(mode);
            _output.WriteLine($"{mode}: resumed {string.Join(" > ", resumed.Walked)}; note '{resumed.Note}'; " +
                              $"requests {raisedBefore} -> {enc.RequestsRaised}; open {(enc.Open != null ? enc.Open.ToString() : "none")}");
            Assert.True(resumed.Accepted);
            Assert.Null(resumed.Refusal);
            Assert.Equal(new[] { FirstContact, SecondContact }, resumed.Walked.ToArray());                // the route walked
            Assert.Equal(SecondContact, walker.Position);                                                 // the position
            Assert.Equal((1, 40), (walker.Turn, walker.RemainingTenths));                                 // the budget: 5.0 - 1.0
            Assert.Equal(new[] { SecondContact, C(3, 3, 3), Destination }, walker.OrderPath.ToArray());   // the rest kept

            // Exactly ONE request raised by the resume, handed to the port once, for the right actors and cells.
            Assert.Equal(raisedBefore + 1, enc.RequestsRaised);
            Assert.Equal(offeredBefore + 1, port.Received.Count);
            var open = enc.Open;
            Assert.NotNull(open);
            Assert.Same(open, port.Received[port.Received.Count - 1]);
            Assert.Equal("rpg-encounter-0002", open.RequestId);
            Assert.Equal(UnitId, open.Initiator);                                                         // the initiator
            Assert.Equal(SecondId, open.Target);                                                          // the target
            Assert.Equal(new[] { UnitId, SecondId }, open.Participants.ToArray());
            Assert.Equal((SecondContact, SecondCell, 1, mode), (open.InitiatorCell, open.TargetCell, open.Turn, open.Mode));
            Assert.True(open.Resume.Matches(walker));
            Assert.False(enc.IsArmed(SecondId));

            // Held: while it is open, the director's ResumeOrder is refused (typed Held) and changes nothing.
            var frozen = open.Resume;
            int held = enc.CommandsHeld, asked = enc.StepsChecked;
            var refused = enc.ResumeOrder(mode);
            Assert.False(refused.Accepted);
            Assert.Equal(WalkRefusalCode.Held, refused.Refusal.Code);
            Assert.Equal(WalkRefusalCode.Held, enc.LastCommandRefusal.Code);
            Assert.Equal(held + 1, enc.CommandsHeld);
            Assert.True(frozen.Matches(walker));
            Assert.Equal((asked, raisedBefore + 1), (enc.StepsChecked, enc.RequestsRaised));
            Assert.Same(open, enc.Open);

            // Nothing is left behind: withdrawn, the next resume walks the rest to [4,4] in the same turn and raises nothing.
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(mode));
            Assert.Equal(WalkRefusalCode.Held, enc.LastCommandRefusal.Code);  // withdrawing leaves the held refusal recorded...
            var rest = enc.ResumeOrder(mode);
            Assert.True(rest.Arrived);
            Assert.Null(rest.Refusal);
            Assert.Null(enc.LastCommandRefusal);                              // ...and the accepted resume clears it
            Assert.Equal((Destination, 1, 20), (walker.Position, walker.Turn, walker.RemainingTenths));
            Assert.Equal(raisedBefore + 1, enc.RequestsRaised);
            Assert.Null(enc.Open);
        }

        [Theory]
        [InlineData(MoveMode.TurnBased)]
        [InlineData(MoveMode.Live)]
        public void ResumeOrder_WhileAnEncounterIsOpen_IsRefusedHeld_ByTheDirector_AndChangesNothing(MoveMode mode)
        {
            var (walker, enc, port) = TwoActors();
            enc.Issue(Destination, mode); // rpg-encounter-0001 is open (the wanderer, met on [2,1])
            var open = enc.Open;
            Assert.NotNull(open);
            int held = enc.CommandsHeld, asked = enc.StepsChecked, raised = enc.RequestsRaised, offered = port.Received.Count;

            var refused = enc.ResumeOrder(mode);
            _output.WriteLine($"{mode}: refused={!refused.Accepted} code={refused.Refusal?.Code}; held {held} -> {enc.CommandsHeld}; " +
                              $"last command refusal {(enc.LastCommandRefusal != null ? enc.LastCommandRefusal.ToString() : "none")}");

            Assert.False(refused.Accepted);
            Assert.Equal(WalkRefusalCode.Held, refused.Refusal.Code);
            Assert.Equal(BrickEncounters.PausedNote, refused.Note);
            Assert.Equal(held + 1, enc.CommandsHeld);                         // counted by the director, as every held command is
            Assert.Equal(WalkRefusalCode.Held, enc.LastCommandRefusal.Code);
            Assert.True(open.Resume.Matches(walker));                         // the walker exactly as frozen
            Assert.Equal((asked, raised, offered), (enc.StepsChecked, enc.RequestsRaised, port.Received.Count));
            Assert.Same(open, enc.Open);
        }

        // Round 20 adjudication (Gemini and Codex notes): while roaming, the director passes the walker's own refusal through.
        // LastCommandRefusal is that very refusal; a roaming refusal is not a hold, so CommandsHeld does not move; and the Raise
        // after it is a no-op: nothing walks, no step is asked, no request is raised, nothing is offered.
        [Theory]
        [InlineData(MoveMode.TurnBased)]
        [InlineData(MoveMode.Live)]
        public void ResumeOrder_WhileRoaming_PassesTheWalkersRefusalThrough_AndRaisesNothing(MoveMode mode)
        {
            // Nothing to resume: NoOrder.
            var (walker, enc, port) = TwoActors();
            string before = State(walker);
            var none = enc.ResumeOrder(mode);
            _output.WriteLine($"{mode}: no order -> {(none.Refusal != null ? none.Refusal.ToString() : "ACCEPTED")}");
            Assert.False(none.Accepted);
            Assert.Equal(WalkRefusalCode.NoOrder, none.Refusal.Code);
            Assert.NotNull(enc.LastCommandRefusal);
            Assert.Same(none.Refusal, enc.LastCommandRefusal);
            Assert.Equal((0, 0, 0, 0), (enc.CommandsHeld, enc.StepsChecked, enc.RequestsRaised, port.Received.Count));
            Assert.Null(enc.Open);
            Assert.Equal(before, State(walker));

            // The next step needs a new turn: NeedsNewTurn (the round-19 refusal table's route, here through the director).
            Assert.True(enc.Issue(C(-2, 0, 4), mode).Arrived);     // 3.0 west, away from both actors
            var far = enc.Issue(Destination, mode);                  // the first steps east are paid; the rest needs a new turn
            Assert.True(far.Accepted && !far.Arrived);
            Assert.False(walker.NextStepPayable);
            Assert.Null(enc.Open);                                   // no contact on the way: nothing was raised
            int held = enc.CommandsHeld, asked = enc.StepsChecked, raised = enc.RequestsRaised, offered = port.Received.Count;
            before = State(walker);
            var refused = enc.ResumeOrder(mode);
            _output.WriteLine($"{mode}: at {walker.Position} with {walker.RemainingTenths} tenths left -> " +
                              $"{(refused.Refusal != null ? refused.Refusal.ToString() : "ACCEPTED")}");
            Assert.False(refused.Accepted);
            Assert.Equal(WalkRefusalCode.NeedsNewTurn, refused.Refusal.Code);
            Assert.NotNull(enc.LastCommandRefusal);
            Assert.Same(refused.Refusal, enc.LastCommandRefusal);
            Assert.Equal((held, asked, raised, offered), (enc.CommandsHeld, enc.StepsChecked, enc.RequestsRaised, port.Received.Count));
            Assert.Null(enc.Open);
            Assert.Equal(before, State(walker));
        }

        private static string State(BrickWalker w) =>
            $"{w.Position} turn {w.Turn} tier {w.TurnTier} allowance {w.TurnAllowanceTenths} left {w.RemainingTenths} spent {w.SpentTenths} " +
            $"steps {w.Steps} moves {w.Moves} order [{string.Join(" ", w.OrderPath)}] issued {w.OrdersIssued} arrived {w.OrdersArrived} " +
            $"cancelled {w.OrdersCancelled}";
    }
}
