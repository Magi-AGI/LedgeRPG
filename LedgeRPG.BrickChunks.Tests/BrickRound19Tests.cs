using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// TEST DOUBLE - NOT CARD GAMEPLAY. A port that, inside Submit (while the encounter it was handed is open), calls every walker
    /// mutator: the reentrancy probe for D7. Resolves nothing; returns the labelled handoff.
    internal sealed class ReentrantEncounterPortTestDouble : IEncounterPort
    {
        public string Name => "reentrant port (" + ScriptedEncounterPortTestDouble.Label + ")";
        public BrickWalker Walker { get; set; }
        public BrickEncounters Director { get; set; }
        public List<KeyValuePair<string, WalkRefusal>> Calls { get; } = new List<KeyValuePair<string, WalkRefusal>>();
        public int StepsCheckedBefore { get; private set; } = -1;
        public int StepsCheckedAfter { get; private set; } = -1;
        public bool MatchedFrozenAfter { get; private set; }

        public EncounterHandoff Submit(EncounterRequest request)
        {
            StepsCheckedBefore = Director.StepsChecked;
            Calls.AddRange(BrickRound19Tests.CallEveryMutator(Walker, request.Resume.OrderPath.Count >= 2 ? request.Resume.OrderPath[1] : Walker.Position,
                                                               request.TargetCell));
            StepsCheckedAfter = Director.StepsChecked;
            MatchedFrozenAfter = request.Resume.Matches(Walker);
            return new EncounterHandoff(EncounterHandoffStatus.Accepted, Name, ScriptedEncounterPortTestDouble.Label);
        }
    }

    /// Round 19: the end-turn key (Enter; Space reserved), D1 (typed refusals, local to the RPG lane) and D7 (the walker's own hold
    /// while an encounter is open: every mutating entry point refused, nothing changed, no reentrancy).
    public class BrickRound19Tests
    {
        private readonly ITestOutputHelper _output;
        public BrickRound19Tests(ITestOutputHelper output) { _output = output; }

        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);

        private static readonly WalkCell Start = C(1, 0, 2);          // the demo's start (round 8's way down)
        private static readonly WalkCell WandererCell = C(3, 1, 3);
        private static readonly ActorId UnitId = new ActorId("rpg.unit.1");
        private static readonly ActorId WandererId = new ActorId("rpg.npc.1");
        private static readonly WalkCell Destination = C(4, 4, 3);
        private static readonly WalkCell ContactCell = C(2, 1, 3);
        // Round 8's scene inside the round-10 board: the deck on the slab over the tunnel, the road beside it.
        private static readonly WalkCell Deck = C(1, 2, 5);
        private static readonly WalkCell TunnelCell = C(1, 2, 1);
        private static readonly WalkCell RoadSouth = C(1, 1, 1);
        private static readonly WalkCell NotACellThere = C(1, 2, 3); // inside the slab

        private static BrickWorld NewWorld() => new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
        private static BrickWalkGrid NewGrid() => new BrickWalkGrid(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());

        /// A low tunnel next to open ground: the one-cube step between them has no headroom (round 8's headroom test).
        private static BrickTerrain HeadroomTerrain()
        {
            var terrain = new BrickTerrain();
            terrain.Fill(0, 0, BrickTerrainKind.Tunnel, null, null, BrickTerrainKind.Rock);
            terrain.Fill(1, 0, BrickTerrainKind.Ground, BrickTerrainKind.Ground);
            return terrain;
        }

        /// A tiny world whose pillar top no path reaches (round 14's NoPath example).
        private static BrickWalker PillarWalker()
        {
            var pillar = new BrickTerrain();
            pillar.Fill(0, 0, BrickTerrainKind.Rock, BrickTerrainKind.Ground);
            for (int c = 2; c <= 4; c++) pillar.Fill(c, 0, BrickTerrainKind.Rock, BrickTerrainKind.Rock, BrickTerrainKind.Rock, BrickTerrainKind.Rock, BrickTerrainKind.Ground);
            pillar.Fill(1, 0, BrickTerrainKind.Rock, BrickTerrainKind.Ground);
            var cols = Enumerable.Range(0, 5).Select(c => new BrickChunk(c, 0)).ToList();
            return new BrickWalker(new BrickWalkGrid(pillar, cols), C(0, 0, 2));
        }

        private static (BrickWalker walker, BrickEncounters enc) Slice()
        {
            var walker = new BrickWalker(NewWorld(), Start);
            var enc = new BrickEncounters(walker, UnitId, new[] { new MapActor(WandererId, "wanderer", WandererCell) }, new UnavailableEncounterPort());
            return (walker, enc);
        }

        private static string State(BrickWalker w) =>
            $"{w.Position} turn {w.Turn} tier {w.TurnTier} allowance {w.TurnAllowanceTenths} left {w.RemainingTenths} spent {w.SpentTenths} " +
            $"steps {w.Steps} moves {w.Moves} order [{string.Join(" ", w.OrderPath)}] issued {w.OrdersIssued} arrived {w.OrdersArrived} " +
            $"cancelled {w.OrdersCancelled}";

        /// Every mutating entry point of BrickWalker, called once, with its refusal (null if it was accepted). The order matters only
        /// for the record: each call is expected to be refused and to change nothing.
        internal static List<KeyValuePair<string, WalkRefusal>> CallEveryMutator(BrickWalker w, WalkCell step, WalkCell destination) =>
            new List<KeyValuePair<string, WalkRefusal>>
            {
                new KeyValuePair<string, WalkRefusal>("TryStep", w.TryStep(step).Refusal),
                new KeyValuePair<string, WalkRefusal>("TryMove", w.TryMove(destination).Refusal),
                new KeyValuePair<string, WalkRefusal>("EndTurn()", w.EndTurn()),
                new KeyValuePair<string, WalkRefusal>("EndTurn(int)", w.EndTurn(1)),
                new KeyValuePair<string, WalkRefusal>("Issue", w.Issue(destination).Refusal),
                new KeyValuePair<string, WalkRefusal>("ContinueOrder", w.ContinueOrder().Refusal),
                new KeyValuePair<string, WalkRefusal>("AdvanceTurn", w.AdvanceTurn(2).Refusal),
                new KeyValuePair<string, WalkRefusal>("WalkOn", w.WalkOn(2).Refusal),
                new KeyValuePair<string, WalkRefusal>("ResumeOrder", w.ResumeOrder().Refusal),
                new KeyValuePair<string, WalkRefusal>("CancelOrder", w.CancelOrder() ? null : w.LastRefusal),
            };

        /// The mutating entry points CallEveryMutator covers, by name (overloads once).
        private static readonly string[] Mutators =
            { "TryStep", "TryMove", "EndTurn", "Issue", "ContinueOrder", "AdvanceTurn", "WalkOn", "ResumeOrder", "CancelOrder" };

        // ------------------------------------------------------------------ the end-turn key (Deliverable 1)

        [Fact]
        public void Controls_EnterEndsTheTurn_SpaceIsReserved_TheEndTurnKeyNeverSpendsTheMovementLeft()
        {
            Assert.True(BrickControls.EnterEndsTurn);
            Assert.Equal("Enter", BrickControls.EndTurnKey);
            Assert.Equal("Space", BrickControls.ReservedKey);
            Assert.False(BrickControls.EndTurnSpendsMovementLeft); // D10 since round 19: the key ends the turn
            foreach (var mode in new[] { MoveMode.TurnBased, MoveMode.Live })
            {
                Assert.Contains("Enter", BrickLive.Describe(mode));
                Assert.DoesNotContain("Space", BrickLive.Describe(mode));
            }
        }

        // ------------------------------------------------------------------ AC1: every refusal path is typed and worded

        [Fact]
        public void AC1_EveryRefusalPath_GivesATypedCodeAndItsOwnWords_AndChangesNothing()
        {
            var rows = new List<(string path, WalkRefusal refusal, WalkRefusalCode expect)>();

            // The link rule, in both worlds that implement it (BrickWalkGrid: the board; BrickWorld: the board in its ground).
            foreach (var (name, world, headroom) in new (string, IWalkWorld, IWalkWorld)[]
            {
                ("BrickWalkGrid", NewGrid(), new BrickWalkGrid(HeadroomTerrain(), new[] { new BrickChunk(0, 0), new BrickChunk(1, 0) })),
                ("BrickWorld", NewWorld(), new BrickWorld(HeadroomTerrain(), new List<BrickChunk> { new BrickChunk(0, 0), new BrickChunk(1, 0) })),
            })
            {
                rows.Add(($"{name}.Classify start not a cell", world.Classify(NotACellThere, Start).Refusal, WalkRefusalCode.StartNotACell));
                rows.Add(($"{name}.Classify not a cell", world.Classify(Start, NotACellThere).Refusal, WalkRefusalCode.NotACell));
                rows.Add(($"{name}.Classify already there", world.Classify(Start, Start).Refusal, WalkRefusalCode.AlreadyThere));
                rows.Add(($"{name}.Classify same column", world.Classify(Deck, TunnelCell).Refusal, WalkRefusalCode.SameColumn));
                rows.Add(($"{name}.Classify not next to it", world.Classify(Start, C(2, 3, 3)).Refusal, WalkRefusalCode.NotAdjacent));
                rows.Add(($"{name}.Classify step too high", world.Classify(RoadSouth, Deck).Refusal, WalkRefusalCode.StepTooHigh));
                rows.Add(($"{name}.Classify step too low", world.Classify(Deck, RoadSouth).Refusal, WalkRefusalCode.StepTooLow));
                rows.Add(($"{name}.Classify no headroom", headroom.Classify(C(0, 0, 1), C(1, 0, 2)).Refusal, WalkRefusalCode.NoHeadroom));
            }

            // The walker's own refusals.
            var walker = new BrickWalker(NewWorld(), Start);
            var s0 = State(walker);
            rows.Add(("TryStep onto a link that is blocked", walker.TryStep(Deck).Refusal, WalkRefusalCode.NotAdjacent));
            rows.Add(("TryMove: here", walker.TryMove(Start).Refusal, WalkRefusalCode.AlreadyThere));
            rows.Add(("TryMove: not a cell", walker.TryMove(NotACellThere).Refusal, WalkRefusalCode.NotACell));
            rows.Add(("TryMove: too far", walker.TryMove(C(10, -4, 3)).Refusal, WalkRefusalCode.TooFar));
            rows.Add(("Issue: here", walker.Issue(Start).Refusal, WalkRefusalCode.AlreadyThere));
            rows.Add(("Issue: not a cell", walker.Issue(NotACellThere).Refusal, WalkRefusalCode.NotACell));
            rows.Add(("ContinueOrder: no order", walker.ContinueOrder().Refusal, WalkRefusalCode.NoOrder));
            rows.Add(("ResumeOrder: no order", walker.ResumeOrder().Refusal, WalkRefusalCode.NoOrder));
            rows.Add(("CancelOrder: no order", walker.CancelOrder() ? null : walker.LastRefusal, WalkRefusalCode.NoOrder));
            Assert.Equal(s0, State(walker));

            var pillar = PillarWalker();
            var p0 = State(pillar);
            rows.Add(("TryMove: no path", pillar.TryMove(C(3, 0, 5)).Refusal, WalkRefusalCode.NoPath));
            rows.Add(("Issue: no path", pillar.Issue(C(3, 0, 5)).Refusal, WalkRefusalCode.NoPath));
            Assert.Equal(p0, State(pillar));

            var poor = new BrickWalker(NewGrid(), C(1, -4, 3));
            Assert.Equal(70, poor.TryMove(C(8, -4, 3)).CostTenths);
            Assert.True(poor.TryStep(C(9, -4, 3)).IsWalk);
            var q0 = State(poor);
            rows.Add(("TryStep: not enough movement", poor.TryStep(C(10, -4, 3)).Refusal, WalkRefusalCode.NotEnoughMovement));
            Assert.Equal(q0, State(poor));

            var far = new BrickWalker(NewWorld(), Start);
            Assert.True(far.Issue(C(-2, 0, 4)).Arrived);
            Assert.True(far.Issue(Destination).Accepted);
            var f0 = State(far);
            rows.Add(("ResumeOrder: the next step needs a new turn", far.ResumeOrder().Refusal, WalkRefusalCode.NeedsNewTurn));
            Assert.Equal(f0, State(far));

            // Held: the walker's own hold (each mutator), and the director's commands.
            var (held, enc) = Slice();
            enc.Issue(Destination, MoveMode.TurnBased);
            var frozen = State(held);
            foreach (var call in CallEveryMutator(held, C(3, 2, 3), Destination))
                rows.Add(($"walker {call.Key} while an encounter is open", call.Value, WalkRefusalCode.Held));
            rows.Add(("director Issue while open", enc.Issue(Destination, MoveMode.TurnBased).Refusal, WalkRefusalCode.Held));
            rows.Add(("director WalkOn while open", enc.WalkOn(0, MoveMode.Live).Refusal, WalkRefusalCode.Held));
            rows.Add(("director AdvanceTurn while open", enc.AdvanceTurn(0, MoveMode.TurnBased).Refusal, WalkRefusalCode.Held));
            rows.Add(("director CancelOrder while open", enc.CancelOrder() ? null : enc.LastCommandRefusal, WalkRefusalCode.Held));
            Assert.Equal(frozen, State(held));

            foreach (var row in rows)
            {
                _output.WriteLine($"{row.path}: {(row.refusal != null ? row.refusal.ToString() : "ACCEPTED")}");
                Assert.True(row.refusal != null, $"{row.path}: no refusal");
                Assert.True(row.expect == row.refusal.Code, $"{row.path}: {row.refusal.Code}, expected {row.expect}");
                Assert.False(string.IsNullOrWhiteSpace(row.refusal.Reason), row.path);
                Assert.NotEqual(row.refusal.Code.ToString(), row.refusal.Reason); // its own words, not the fallback
            }
            // Every code is reached by some path.
            var missing = Enum.GetValues(typeof(WalkRefusalCode)).Cast<WalkRefusalCode>().Except(rows.Select(r => r.expect)).ToList();
            Assert.True(missing.Count == 0, "codes no path reaches: " + string.Join(", ", missing));

            // The director's refused results: a status code and its own words.
            var (_, roaming) = Slice();
            var none = roaming.Withdraw(MoveMode.TurnBased);
            Assert.Equal((EncounterApplyStatus.NothingOpen, "no encounter is open: nothing to withdraw from"), (none, roaming.LastRefusalReason));
            var late = new EncounterResult("rpg-encounter-0009", EncounterResultKind.Resolved, "late", "test");
            Assert.Equal(EncounterApplyStatus.NothingOpen, roaming.Apply(late, MoveMode.TurnBased));
            Assert.Contains("rpg-encounter-0009", roaming.LastRefusalReason);
            roaming.Issue(Destination, MoveMode.TurnBased);
            Assert.Equal(EncounterApplyStatus.WrongRequest, roaming.Apply(late, MoveMode.TurnBased));
            Assert.Equal("the open encounter is rpg-encounter-0001, not rpg-encounter-0009", roaming.LastRefusalReason);
            var first = roaming.Open;
            Assert.Equal(EncounterApplyStatus.Applied, roaming.Withdraw(MoveMode.TurnBased));
            Assert.Equal(EncounterApplyStatus.AlreadyApplied, roaming.Apply(EncounterResult.Withdraw(first), MoveMode.TurnBased));
            Assert.Contains("applied already", roaming.LastRefusalReason);
        }

        [Fact]
        public void AC1_AcceptedCommandsClearTheLastRefusal()
        {
            var (walker, enc) = Slice();
            walker.ContinueOrder();
            Assert.Equal(WalkRefusalCode.NoOrder, walker.LastRefusal.Code);
            var step = enc.Issue(C(2, 0, 3), MoveMode.TurnBased); // one step, out of contact
            Assert.True(step.Accepted);
            Assert.Null(step.Refusal);
            Assert.Null(walker.LastRefusal);
            Assert.Null(enc.LastCommandRefusal);
            Assert.Null(walker.EndTurn());
            Assert.Null(walker.LastRefusal);
        }

        // ------------------------------------------------------------------ AC6: the hold, every mutator, both modes

        [Fact]
        public void AC6_TheMutatorTableIsTheWalkersRealPublicSurface()
        {
            // Every public method of BrickWalker that is not a query is in the table (a new mutator must join it). Plan and Preview
            // are queries (no state change; pinned by PreviewsPlansAndForecastsNeverAskTheGate); StepGate's setter is guarded.
            var queries = new HashSet<string> { "Plan", "Preview" };
            var methods = typeof(BrickWalker).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName).Select(m => m.Name).Distinct().Where(n => !queries.Contains(n)).OrderBy(n => n).ToArray();
            Assert.Equal(Mutators.OrderBy(n => n).ToArray(), methods);
            var setters = typeof(BrickWalker).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod != null && p.SetMethod.IsPublic).Select(p => p.Name).ToArray();
            Assert.Equal(new[] { "StepGate" }, setters);
        }

        [Theory]
        [InlineData(MoveMode.TurnBased)]
        [InlineData(MoveMode.Live)]
        public void AC6_WhileAnEncounterIsOpen_EveryWalkerMutatorIsHeld_TheWalkerEqualsTheFrozenResume(MoveMode mode)
        {
            var (walker, enc) = Slice();
            enc.Issue(Destination, mode);
            var open = enc.Open;
            Assert.NotNull(open);
            Assert.True(walker.IsHeld);
            string before = State(walker);
            int asked = enc.StepsChecked, raised = enc.RequestsRaised, held = enc.CommandsHeld;
            var calls = CallEveryMutator(walker, C(3, 2, 3), Destination);
            foreach (var call in calls)
            {
                _output.WriteLine($"{mode} {call.Key}: {(call.Value != null ? call.Value.ToString() : "ACCEPTED")}");
                Assert.True(call.Value != null && call.Value.Code == WalkRefusalCode.Held, $"{call.Key}: {call.Value}");
                Assert.Equal(BrickEncounters.PausedNote, call.Value.Reason);
            }
            Assert.Equal(Mutators.Length + 1, calls.Count); // EndTurn twice (both overloads)
            Assert.True(open.Resume.Matches(walker));
            Assert.True(EncounterResume.Of(walker, mode).SameAs(open.Resume));
            Assert.Equal(before, State(walker));
            Assert.Equal((asked, raised, held), (enc.StepsChecked, enc.RequestsRaised, enc.CommandsHeld)); // the gate never asked; no request
            Assert.Same(open, enc.Open);
            // The gate holding the walker cannot be swapped out from under it.
            Assert.Throws<InvalidOperationException>(() => walker.StepGate = null);
            Assert.Same(enc, walker.StepGate);

            // Closed: the same walker moves again (the hold was the encounter's, nothing else).
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(mode));
            Assert.False(walker.IsHeld);
            var on = walker.ResumeOrder();
            Assert.True(on.Accepted && on.Arrived);
            Assert.Equal((Destination, 1, 20), (walker.Position, walker.Turn, walker.RemainingTenths));
        }

        [Fact]
        public void AC6_NoReentrancy_APortThatCallsTheWalkerInsideSubmit_IsHeld_AndTheGateIsNeverAskedAgain()
        {
            var walker = new BrickWalker(NewWorld(), Start);
            var port = new ReentrantEncounterPortTestDouble { Walker = walker };
            var enc = new BrickEncounters(walker, UnitId, new[] { new MapActor(WandererId, "wanderer", WandererCell) }, port);
            port.Director = enc;
            var step = enc.Issue(Destination, MoveMode.TurnBased); // raises rpg-encounter-0001; the port calls back into the walker
            Assert.True(step.Accepted);
            Assert.Equal(1, enc.RequestsRaised);
            Assert.Equal(Mutators.Length + 1, port.Calls.Count);
            foreach (var call in port.Calls)
                Assert.True(call.Value != null && call.Value.Code == WalkRefusalCode.Held, $"{call.Key} inside Submit: {call.Value}");
            Assert.Equal(port.StepsCheckedBefore, port.StepsCheckedAfter);
            Assert.True(port.MatchedFrozenAfter);
            Assert.True(enc.Open.Resume.Matches(walker));
            Assert.Equal((ContactCell, 1, 50), (walker.Position, walker.Turn, walker.RemainingTenths));
        }

        [Fact]
        public void WithoutAnEncounterOpen_NothingIsHeld_AndWithoutAGateTheWalkerIsAsBefore()
        {
            var plain = new BrickWalker(NewWorld(), Start);
            Assert.False(plain.IsHeld);
            var (walker, enc) = Slice();
            Assert.False(walker.IsHeld);
            Assert.True(enc.Issue(C(2, 0, 3), MoveMode.TurnBased).Accepted);
            Assert.True(plain.Issue(C(2, 0, 3)).Accepted);
            Assert.Equal(State(plain), State(walker));
        }
    }
}
