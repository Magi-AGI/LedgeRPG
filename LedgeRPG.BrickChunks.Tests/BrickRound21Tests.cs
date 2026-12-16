using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 21.
    /// D-A: the resume route as the demo builds it. BrickSliceActors is the very list BrickChunkBootstrap gives its director: the
    ///   default slice (--encounter-slice) is the wanderer alone, unchanged; the opt-in resume route (--encounter-resume) adds a second
    ///   actor that the kept route meets one step after the wanderer, so the resume key (BrickControls.ResumeKey) shows the director's
    ///   ResumeOrder raising a second contact, exactly once, with no reissue.
    /// D-B: the kept route cannot be changed from outside the walker; the walker's public surface is pinned by SIGNATURE.
    /// D-C: the director's public surface is pinned by signature; every director commit is held while an encounter is open (one
    ///   generated row per commit, so a new commit cannot miss the table); every walker mutator has a director commit, or a stated
    ///   reason why the slice never calls it.
    /// Round 21 adjudication: no interface of the kept route, nor of an encounter's frozen copy of it, leads back to a list a caller
    ///   can change (Codex: ICollection.SyncRoot on .NET 10); the signature includes generic arity; the held table is bound call by
    ///   call to the pinned signatures.
    public class BrickRound21Tests
    {
        private readonly ITestOutputHelper _output;
        public BrickRound21Tests(ITestOutputHelper output) { _output = output; }

        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);

        // The demo's start (BrickChunkBootstrap.MarkerStart) and the route to [4,4] f3: [2,0] 1.0, [2,1] rubble 2.0 (the wanderer's
        // contact), [3,2] 1.0 (the second actor's contact), [3,3] 1.0, [4,4] 1.0: 6.0 in one turn of 8.0.
        private static readonly WalkCell Start = C(1, 0, 2);
        private static readonly WalkCell Destination = C(4, 4, 3);
        private static readonly WalkCell FirstContact = C(2, 1, 3);
        private static readonly WalkCell SecondContact = C(3, 2, 3);

        private static BrickWorld NewWorld() => new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());

        /// The slice exactly as the demo builds it: its unit id and its actor list (BrickSliceActors), here with a test double port.
        private static (BrickWalker walker, BrickEncounters enc, ScriptedEncounterPortTestDouble port) Demo(bool resumeRoute)
        {
            var walker = new BrickWalker(NewWorld(), Start);
            var port = new ScriptedEncounterPortTestDouble();
            var enc = new BrickEncounters(walker, BrickSliceActors.UnitId, BrickSliceActors.Actors(resumeRoute), port);
            return (walker, enc, port);
        }

        // ------------------------------------------------------------------ D-A: the resume route

        [Fact]
        public void DA_TheDefaultSliceIsTheWandererAlone_TheResumeRouteAddsASecondActor()
        {
            var plain = BrickSliceActors.Actors(resumeRoute: false);
            Assert.Equal(new[] { ("rpg.npc.1", "wanderer", C(3, 1, 3)) }, plain.Select(a => (a.Id.Value, a.Name, a.Cell)).ToArray());
            var route = BrickSliceActors.Actors(resumeRoute: true);
            _output.WriteLine("resume route actors: " + string.Join("; ", route.Select(a => a.ToString())));
            Assert.Equal(new[] { ("rpg.npc.1", "wanderer", C(3, 1, 3)), ("rpg.npc.2", BrickSliceActors.SecondName, C(4, 2, 3)) },
                         route.Select(a => (a.Id.Value, a.Name, a.Cell)).ToArray());
            Assert.Equal("--encounter-resume", BrickSliceActors.ResumeRouteArg);
            Assert.Equal("rpg.unit.1", BrickSliceActors.UnitId.Value);
        }

        [Fact]
        public void DA_TheResumeKeyIsNamedOnce_NeitherTheEndTurnKeyNorTheReservedKey()
        {
            _output.WriteLine($"resume key '{BrickControls.ResumeKey}', end-turn key '{BrickControls.EndTurnKey}', reserved '{BrickControls.ReservedKey}'");
            Assert.False(string.IsNullOrEmpty(BrickControls.ResumeKey), "the resume key has no name for the HUD");
            Assert.NotEqual(BrickControls.EndTurnKey, BrickControls.ResumeKey);
            Assert.NotEqual(BrickControls.ReservedKey, BrickControls.ResumeKey);
        }

        [Theory]
        [InlineData(MoveMode.TurnBased)]
        [InlineData(MoveMode.Live)]
        public void DA_TheResumeRoute_ResumesThroughTheDirector_IntoTheSecondActor_RaisedOnce_WithoutAReissue(MoveMode mode)
        {
            var (walker, enc, port) = Demo(resumeRoute: true);

            // Before any order the resume is refused by the director (NoOrder), and nothing changes.
            var none = enc.ResumeOrder(mode);
            Assert.False(none.Accepted);
            Assert.NotNull(none.Refusal);
            Assert.Equal(WalkRefusalCode.NoOrder, none.Refusal.Code);
            Assert.Same(none.Refusal, enc.LastCommandRefusal);
            Assert.Equal((Start, 1, 80, 0), (walker.Position, walker.Turn, walker.RemainingTenths, enc.RequestsRaised));

            // 1. The order to [4,4] meets the wanderer on [2,1] with 5.0 left.
            enc.Issue(Destination, mode);
            var first = enc.Open;
            Assert.NotNull(first);
            Assert.Equal(("rpg-encounter-0001", BrickSliceActors.WandererId), (first.RequestId, first.Target));
            Assert.Equal((FirstContact, 1, 50), (walker.Position, walker.Turn, walker.RemainingTenths));
            int issued = walker.OrdersIssued;

            // 2. Withdrawn: the map exactly as frozen (cell, turn, movement left, the route kept).
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(mode));
            Assert.Null(enc.Open);
            Assert.True(first.Resume.Matches(walker));
            Assert.Equal(new[] { FirstContact, SecondContact, C(3, 3, 3), Destination }, walker.OrderPath.ToArray());

            // 3-5. ONE resume through the director: the same turn, one step, the second actor met and raised exactly once.
            var resumed = enc.ResumeOrder(mode);
            _output.WriteLine($"{mode}: resumed {string.Join(" > ", resumed.Walked)}; note '{resumed.Note}'; requests {enc.RequestsRaised}; " +
                              $"open {(enc.Open != null ? enc.Open.ToString() : "none")}");
            Assert.True(resumed.Accepted);
            Assert.Equal(new[] { FirstContact, SecondContact }, resumed.Walked.ToArray());
            var second = enc.Open;
            Assert.NotNull(second);
            Assert.Equal(2, enc.RequestsRaised);
            Assert.Equal(2, port.Received.Count);
            Assert.Same(second, port.Received[1]);
            Assert.Equal("rpg-encounter-0002", second.RequestId);
            Assert.Equal(BrickSliceActors.UnitId, second.Initiator);
            Assert.Equal(BrickSliceActors.SecondId, second.Target);
            Assert.Equal((SecondContact, BrickSliceActors.SecondCell, 1, mode), (second.InitiatorCell, second.TargetCell, second.Turn, second.Mode));
            Assert.Equal((SecondContact, 1, 40), (walker.Position, walker.Turn, walker.RemainingTenths));
            Assert.Equal(new[] { SecondContact, C(3, 3, 3), Destination }, walker.OrderPath.ToArray());
            Assert.Equal(issued, walker.OrdersIssued);                       // a resume, not a reissue
            Assert.True(second.Resume.Matches(walker));

            // A resume while it is open: refused Held by the director, nothing changes.
            int held = enc.CommandsHeld;
            var refused = enc.ResumeOrder(mode);
            Assert.Equal(WalkRefusalCode.Held, refused.Refusal.Code);
            Assert.Equal(held + 1, enc.CommandsHeld);
            Assert.True(second.Resume.Matches(walker));
            Assert.Equal(2, enc.RequestsRaised);

            // Withdrawn, the next resume walks the rest to [4,4] in the same turn and raises nothing more.
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(mode));
            var rest = enc.ResumeOrder(mode);
            Assert.True(rest.Arrived);
            Assert.Equal((Destination, 1, 20), (walker.Position, walker.Turn, walker.RemainingTenths));
            Assert.Equal(2, enc.RequestsRaised);
            Assert.Equal(issued, walker.OrdersIssued);
            Assert.True(enc.IsArmed(BrickSliceActors.WandererId) && enc.IsArmed(BrickSliceActors.SecondId));
        }

        [Fact]
        public void DA_TheDefaultSlice_KeepsRound19sClickResume_WithOneEncounterOnly()
        {
            var (walker, enc, _) = Demo(resumeRoute: false);
            enc.Issue(Destination, MoveMode.TurnBased);
            Assert.Equal(("rpg-encounter-0001", BrickSliceActors.WandererId), (enc.Open.RequestId, enc.Open.Target));
            Assert.Equal(EncounterApplyStatus.Applied, enc.Withdraw(MoveMode.TurnBased));
            var click = enc.Issue(Destination, MoveMode.TurnBased); // round 19's resume: a click on the destination again
            Assert.True(click.Arrived);
            Assert.Equal((Destination, 1, 20), (walker.Position, walker.Turn, walker.RemainingTenths));
            Assert.Equal((1, 2), (enc.RequestsRaised, walker.OrdersIssued));
        }

        // ------------------------------------------------------------------ D-B: the kept route, and the walker's surface by signature

        [Fact]
        public void DB_TheKeptRoute_IsReadOnlyOutsideTheWalker_AndStaysTheWalkersLiveView()
        {
            var walker = new BrickWalker(NewWorld(), Start);
            Assert.True(walker.Issue(C(-2, 0, 4)).Arrived);
            Assert.True(walker.Issue(Destination).Accepted); // the first steps east are paid; the rest is kept for the next turn
            Assert.True(walker.HasOrder);
            var view = walker.OrderPath;
            var route = view.ToArray();
            _output.WriteLine($"OrderPath is a {view.GetType().Name}; route {string.Join(" > ", route)}");
            Assert.False(view is List<WalkCell>, "OrderPath hands out the walker's own List: a caller can cast it back and change the kept route");
            if (view is IList<WalkCell> list)
            {
                Assert.True(list.IsReadOnly, "OrderPath is an IList<WalkCell> that accepts changes");
                Assert.Throws<NotSupportedException>(() => list.Add(Start));
                Assert.Throws<NotSupportedException>(() => list.Insert(0, Start));
                Assert.Throws<NotSupportedException>(() => list.RemoveAt(0));
                Assert.Throws<NotSupportedException>(() => list.Clear());
                Assert.Throws<NotSupportedException>(() => { list[0] = Start; });
            }
            Assert.Equal(route, walker.OrderPath.ToArray());

            // The view is the walker's own, read-only: it follows the order as the walker moves it on, and a new order.
            Assert.Equal(WalkRefusalCode.NeedsNewTurn, walker.ResumeOrder().Refusal.Code);
            Assert.True(walker.AdvanceTurn(0).Accepted);
            Assert.Equal(walker.OrderPath.ToArray(), view.ToArray());
            Assert.NotEqual(route, view.ToArray());
            Assert.True(walker.Issue(C(-2, 0, 4)).Accepted);
            Assert.Equal(walker.OrderPath.ToArray(), view.ToArray());
        }

        /// The collection interfaces through which a caller could change a list, or reach one that can: ICollection (its SyncRoot),
        /// IList, ICollection<T>, IList<T>, ISet<T>, IDictionary<,>. A read-only view of cells implements none of them.
        private static bool IsCollectionInterface(Type i) =>
            i == typeof(System.Collections.ICollection) || i == typeof(System.Collections.IList) ||
            (i.IsGenericType && new[] { typeof(ICollection<>), typeof(IList<>), typeof(ISet<>), typeof(IDictionary<,>) }.Contains(i.GetGenericTypeDefinition()));

        [Fact]
        public void DB_TheKeptRoute_GivesNoWayBackToTheWalkersList_NotEvenThroughICollectionSyncRoot()
        {
            // Round 21 adjudication (Codex's blocker): on .NET 10, ReadOnlyCollection<T>'s non-generic ICollection.SyncRoot hands back
            // the wrapped List<T>, so a caller could clear an order an open encounter has frozen. The attempt, then the pin.
            var (walker, enc, _) = Demo(resumeRoute: false);
            enc.Issue(Destination, MoveMode.TurnBased);
            var open = enc.Open;
            Assert.NotNull(open);
            var view = walker.OrderPath;
            var route = view.ToArray();
            _output.WriteLine($"OrderPath is a {view.GetType().Name}; interfaces: {string.Join(", ", view.GetType().GetInterfaces().Select(i => i.Name))}");
            if (view is System.Collections.ICollection collection && collection.SyncRoot is List<WalkCell> backing)
                backing.Clear(); // what an outside caller could do through the SyncRoot path
            Assert.Equal(route, walker.OrderPath.ToArray());
            Assert.True(walker.HasOrder && open.Resume.Matches(walker), "the order frozen by the open encounter was changed from outside the walker");
            var writable = view.GetType().GetInterfaces().Where(IsCollectionInterface).Select(i => i.Name).ToList();
            Assert.True(writable.Count == 0, "OrderPath's view implements " + string.Join(", ", writable) +
                ": a caller can change the kept route through it, or reach a list that can. Hand out count, index and enumeration only.");
        }

        [Fact]
        public void DB_AnEncountersFrozenRoute_CannotBeChangedFromOutsideEither()
        {
            // Round 21 adjudication (Gemini's note, the same class of gap): EncounterResume.OrderPath, the open request's frozen copy of
            // the route, was a WalkCell[], so a cast changed the record the return is checked against.
            var (walker, enc, _) = Demo(resumeRoute: false);
            enc.Issue(Destination, MoveMode.TurnBased);
            var resume = enc.Open.Resume;
            var frozen = resume.OrderPath.ToArray();
            var view = resume.OrderPath;
            _output.WriteLine($"EncounterResume.OrderPath is a {view.GetType().Name}");
            if (view is WalkCell[] array && array.Length > 0) array[0] = Start; // a cast back to the array
            if (view is System.Collections.ICollection collection && collection.SyncRoot is WalkCell[] root && root.Length > 0) root[0] = Start;
            Assert.Equal(frozen, resume.OrderPath.ToArray());
            Assert.True(resume.Matches(walker), "the open request's frozen route was changed from outside");
            var writable = view.GetType().GetInterfaces().Where(IsCollectionInterface).Select(i => i.Name).ToList();
            Assert.True(writable.Count == 0, "EncounterResume.OrderPath implements " + string.Join(", ", writable) + ": a caller can change the frozen route");
        }

        /// The walker's public methods that can change its state, by signature. Each must refuse Held while an encounter is open, and
        /// BrickRound19Tests.CallEveryMutator calls each once.
        internal static readonly string[] WalkerMutatorSignatures =
        {
            "WalkLink TryStep(WalkCell)",
            "WalkPlan TryMove(WalkCell)",
            "WalkRefusal EndTurn()",
            "WalkRefusal EndTurn(Int32)",
            "OrderStep Issue(WalkCell)",
            "OrderStep ContinueOrder()",
            "OrderStep AdvanceTurn(Int32)",
            "OrderStep WalkOn(Int32)",
            "OrderStep ResumeOrder()",
            "Boolean CancelOrder()",
        };

        /// The walker's public methods that only read it (no state change; they never ask the step gate).
        internal static readonly string[] WalkerQuerySignatures = { "WalkLink Preview(WalkCell)", "WalkPlan Plan(WalkCell)" };

        internal static string TypeName(Type t)
        {
            if (t.IsByRef) return TypeName(t.GetElementType()) + "&";
            if (!t.IsGenericType) return t.Name;
            string name = t.Name.Substring(0, t.Name.IndexOf('`'));
            return name + "<" + string.Join(", ", t.GetGenericArguments().Select(TypeName)) + ">";
        }

        /// "ReturnType Name<TypeParameters>(ParameterType, ...)": what a caller binds to. Round 21 adjudication (Codex): the generic
        /// arity is part of it, so a new Issue<T>(WalkCell) cannot share Issue(WalkCell)'s string.
        internal static string Signature(MethodInfo m) =>
            $"{TypeName(m.ReturnType)} {m.Name}" +
            (m.IsGenericMethodDefinition ? "<" + string.Join(", ", m.GetGenericArguments().Select(a => a.Name)) + ">" : "") +
            $"({string.Join(", ", m.GetParameters().Select(p => TypeName(p.ParameterType) + (p.IsOut ? " out" : "")))})";

        /// Round 21 adjudication (Codex, Gemini): each call BrickRound19Tests.CallEveryMutator makes, by its label, and the pinned
        /// signature it exercises. The held table must exercise every pinned mutator exactly once: a repeated call or a missing one
        /// fails, not only a wrong number of calls.
        private static readonly Dictionary<string, string> HeldTableCalls = new Dictionary<string, string>
        {
            ["TryStep"] = "WalkLink TryStep(WalkCell)",
            ["TryMove"] = "WalkPlan TryMove(WalkCell)",
            ["EndTurn()"] = "WalkRefusal EndTurn()",
            ["EndTurn(int)"] = "WalkRefusal EndTurn(Int32)",
            ["Issue"] = "OrderStep Issue(WalkCell)",
            ["ContinueOrder"] = "OrderStep ContinueOrder()",
            ["AdvanceTurn"] = "OrderStep AdvanceTurn(Int32)",
            ["WalkOn"] = "OrderStep WalkOn(Int32)",
            ["ResumeOrder"] = "OrderStep ResumeOrder()",
            ["CancelOrder"] = "Boolean CancelOrder()",
        };

        internal static List<string> PublicMethodSignatures(Type type) =>
            type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName).Select(Signature).OrderBy(s => s, StringComparer.Ordinal).ToList();

        [Fact]
        public void DB_TheWalkersPublicSurface_IsPinnedBySignature_AndTheHeldTableCallsEveryMutator()
        {
            var actual = PublicMethodSignatures(typeof(BrickWalker));
            _output.WriteLine("BrickWalker public methods: " + string.Join("; ", actual));
            var shared = actual.GroupBy(s => s).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.True(shared.Count == 0, "two public BrickWalker methods have the same signature string: " + string.Join("; ", shared) +
                ". Make Signature tell them apart before trusting the pin.");
            var unknown = actual.Except(WalkerMutatorSignatures).Except(WalkerQuerySignatures).ToList();
            Assert.True(unknown.Count == 0,
                "BrickWalker has public method(s) the D7 pin does not know: " + string.Join("; ", unknown) + ". If one can change the walker's " +
                "state: make it refuse with WalkRefusalCode.Held while IsHeld (as Issue does), call it in BrickRound19Tests.CallEveryMutator, " +
                "add its signature to WalkerMutatorSignatures, and give it a director commit or a reason in BrickRound21Tests.WalkerMutatorRoute. " +
                "If it only reads state: add it to WalkerQuerySignatures.");
            var gone = WalkerMutatorSignatures.Concat(WalkerQuerySignatures).Except(actual).ToList();
            Assert.True(gone.Count == 0,
                "the D7 pin names method(s) BrickWalker no longer has, or whose signature changed: " + string.Join("; ", gone) + ". Update the " +
                "pin, CallEveryMutator and WalkerMutatorRoute to the new signature; a mutator must still refuse Held while an encounter is open.");

            // The held table calls every pinned mutator exactly once, and each is refused Held.
            var walker = new BrickWalker(NewWorld(), Start);
            var enc = new BrickEncounters(walker, BrickSliceActors.UnitId, BrickSliceActors.Actors(resumeRoute: false), new UnavailableEncounterPort());
            enc.Issue(Destination, MoveMode.TurnBased);
            var calls = BrickRound19Tests.CallEveryMutator(walker, SecondContact, Destination);
            var exercised = calls.Select(c => HeldTableCalls.TryGetValue(c.Key, out var signature) ? signature : "unlabelled call '" + c.Key + "'")
                .OrderBy(s => s, StringComparer.Ordinal).ToList();
            var pinned = WalkerMutatorSignatures.OrderBy(s => s, StringComparer.Ordinal).ToList();
            Assert.True(exercised.SequenceEqual(pinned),
                "CallEveryMutator must exercise each pinned mutator exactly once. It exercises: " + string.Join("; ", exercised) +
                ". Pinned: " + string.Join("; ", pinned) + ". Give a new mutator its call there and its label in HeldTableCalls.");
            foreach (var call in calls)
                Assert.True(call.Value != null && call.Value.Code == WalkRefusalCode.Held, $"{call.Key} while an encounter is open: {call.Value}");

            // The only public setter is the step gate's (guarded while it holds the walker); no public field.
            var setters = typeof(BrickWalker).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod != null && p.SetMethod.IsPublic).Select(p => $"{TypeName(p.PropertyType)} {p.Name} {{ set; }}").ToArray();
            Assert.Equal(new[] { "IWalkStepGate StepGate { set; }" }, setters);
            Assert.Empty(typeof(BrickWalker).GetFields(BindingFlags.Public | BindingFlags.Instance));
        }

        // ------------------------------------------------------------------ D-C: the director's surface, its held rows, and the mapping

        /// The director's commits, by signature, each with one call: the held rows below are generated from this list.
        private static readonly (string signature, Func<BrickEncounters, WalkRefusal> call)[] DirectorCommits =
        {
            ("OrderStep Issue(WalkCell, MoveMode)", e => e.Issue(Destination, MoveMode.TurnBased).Refusal),
            ("OrderStep WalkOn(Int32, MoveMode)", e => e.WalkOn(0, MoveMode.Live).Refusal),
            ("OrderStep AdvanceTurn(Int32, MoveMode)", e => e.AdvanceTurn(0, MoveMode.TurnBased).Refusal),
            ("OrderStep ResumeOrder(MoveMode)", e => e.ResumeOrder(MoveMode.TurnBased).Refusal),
            ("Boolean CancelOrder()", e => e.CancelOrder() ? null : e.LastCommandRefusal),
        };

        /// The director's other public methods: the results that close an encounter, the walker's step gate, and the queries.
        private static readonly string[] DirectorOthers =
        {
            "EncounterApplyStatus Apply(EncounterResult, MoveMode)",
            "EncounterApplyStatus Withdraw(MoveMode)",
            "Boolean StopsAfterStepOnto(WalkCell)",
            "Boolean IsArmed(ActorId)",
            "Int32 TimesMet(ActorId)",
            "MapActor ActorById(ActorId)",
        };

        private const string NoDirectorCommit = "none: ";

        /// Every walker mutator: the director commit that wraps it with the slice on, or why the slice never calls it. Round 20's gap was
        /// a walker mutator (ResumeOrder) with no director commit; a new mutator must now say which.
        private static readonly Dictionary<string, string> WalkerMutatorRoute = new Dictionary<string, string>
        {
            ["OrderStep Issue(WalkCell)"] = "OrderStep Issue(WalkCell, MoveMode)",
            ["OrderStep WalkOn(Int32)"] = "OrderStep WalkOn(Int32, MoveMode)",
            ["OrderStep AdvanceTurn(Int32)"] = "OrderStep AdvanceTurn(Int32, MoveMode)",
            ["OrderStep ResumeOrder()"] = "OrderStep ResumeOrder(MoveMode)",
            ["Boolean CancelOrder()"] = "Boolean CancelOrder()",
            ["OrderStep ContinueOrder()"] = NoDirectorCommit + "the walk inside Issue, AdvanceTurn, WalkOn and ResumeOrder; the demo never calls it alone",
            ["WalkLink TryStep(WalkCell)"] = NoDirectorCommit + "a single free step (rounds 8-13); the demo's moves are orders",
            ["WalkPlan TryMove(WalkCell)"] = NoDirectorCommit + "a whole move inside one turn (round 14's free move); the demo's moves are orders",
            ["WalkRefusal EndTurn()"] = NoDirectorCommit + "a new turn without walking the order; the demo's end of turn is AdvanceTurn",
            ["WalkRefusal EndTurn(Int32)"] = NoDirectorCommit + "a new turn without walking the order; the demo's end of turn is AdvanceTurn",
        };

        [Fact]
        public void DC_TheDirectorsPublicSurface_IsPinnedBySignature_AndEveryCommitIsHeldWhileAnEncounterIsOpen()
        {
            var actual = PublicMethodSignatures(typeof(BrickEncounters));
            _output.WriteLine("BrickEncounters public methods: " + string.Join("; ", actual));
            var known = DirectorCommits.Select(c => c.signature).Concat(DirectorOthers).ToList();
            var unknown = actual.Except(known).ToList();
            Assert.True(unknown.Count == 0,
                "BrickEncounters has public method(s) the pin does not know: " + string.Join("; ", unknown) + ". A new commit (anything that " +
                "moves the unit, its turn or its order) must start with the Paused guard (return Held(...)) and get a row in DirectorCommits; " +
                "anything else goes in DirectorOthers.");
            var gone = known.Except(actual).ToList();
            Assert.True(gone.Count == 0, "the pin names director method(s) that are gone or whose signature changed: " + string.Join("; ", gone));

            // One generated row per commit, each on a fresh slice with an encounter open: refused Held, counted, recorded, nothing changed.
            foreach (var (signature, call) in DirectorCommits)
            {
                var (walker, enc, port) = Demo(resumeRoute: false);
                enc.Issue(Destination, MoveMode.TurnBased);
                var open = enc.Open;
                Assert.NotNull(open);
                int held = enc.CommandsHeld, asked = enc.StepsChecked, raised = enc.RequestsRaised, offered = port.Received.Count;
                var refusal = call(enc);
                _output.WriteLine($"director {signature} while {open.RequestId} is open: {(refusal != null ? refusal.ToString() : "ACCEPTED")}");
                Assert.True(refusal != null && refusal.Code == WalkRefusalCode.Held, $"director {signature} while an encounter is open: {refusal}");
                Assert.Equal(BrickEncounters.PausedNote, refusal.Reason);
                Assert.Same(refusal, enc.LastCommandRefusal);
                Assert.Equal(held + 1, enc.CommandsHeld);
                Assert.True(open.Resume.Matches(walker), $"director {signature} changed the frozen walker");
                Assert.Equal((asked, raised, offered), (enc.StepsChecked, enc.RequestsRaised, port.Received.Count));
                Assert.Same(open, enc.Open);
            }
        }

        [Fact]
        public void DC_EveryWalkerMutator_HasADirectorCommit_OrAReasonTheSliceNeverCallsIt()
        {
            var unmapped = WalkerMutatorSignatures.Where(s => !WalkerMutatorRoute.ContainsKey(s)).ToList();
            Assert.True(unmapped.Count == 0,
                "walker mutator(s) with no route through the director: " + string.Join("; ", unmapped) + ". With the encounter slice on, the " +
                "demo's commands go through BrickEncounters (a direct walker call cannot raise a contact it stops at: round 20's gap). Add a " +
                "director commit for it and map it here, or map it to \"" + NoDirectorCommit + "<why the slice never calls it>\".");
            Assert.Empty(WalkerMutatorRoute.Keys.Except(WalkerMutatorSignatures));
            var commits = new HashSet<string>(DirectorCommits.Select(c => c.signature));
            foreach (var pair in WalkerMutatorRoute)
            {
                _output.WriteLine($"{pair.Key} -> {pair.Value}");
                if (!pair.Value.StartsWith(NoDirectorCommit, StringComparison.Ordinal))
                    Assert.True(commits.Contains(pair.Value), $"{pair.Key} maps to {pair.Value}, which is not a director commit");
            }
        }
    }
}
