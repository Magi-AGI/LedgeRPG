using System;
using System.Collections.Generic;
using System.Linq;

namespace Magi.LedgeRPG
{
    // Round 18 (owner: "a character that can move around the map, can encounter other characters on the map, and these
    // encounters can trigger the ledge card game"): the first encounter slice, the RPG side only. Pure C# (no UnityEngine), so
    // LedgeRPG.BrickChunks.Tests runs it with the Editor closed.
    //
    // The lane boundary this follows (a behavioural convention between the RPG, card-game and board-game lanes, not a shared
    // signature): the RPG owns the map, the actors on it, what starts an encounter and what happens when control comes back; the
    // card game owns resolving the encounter. So this file raises ONE request per contact, holds the map while it is open,
    // applies ONE result per request and hands the map back as it was. It resolves nothing: no card rules, no win and no loss.
    // The one outcome the RPG owns is a withdrawal (the unit backs off; nothing is won or lost).
    //
    // No card game can be called from this project yet (UnavailableEncounterPort says what is missing), so an open encounter
    // shows that boundary and waits for the player to withdraw.

    /// An actor's identity on the map: a stable, non-empty string, compared ordinally.
    public readonly struct ActorId : IEquatable<ActorId>
    {
        public ActorId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("an actor id must not be empty", nameof(value));
            Value = value;
        }

        public string Value { get; }
        /// default(ActorId): no actor.
        public bool IsNone => Value == null;
        public bool Equals(ActorId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is ActorId o && Equals(o);
        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value ?? "(no actor)";
        public static bool operator ==(ActorId a, ActorId b) => a.Equals(b);
        public static bool operator !=(ActorId a, ActorId b) => !a.Equals(b);
    }

    /// Someone standing on the map besides the unit: an id, a name for the HUD and the cell it stands on. It does not move in
    /// this slice, and it does not block its cell (no collision rule yet).
    public sealed class MapActor
    {
        public MapActor(ActorId id, string name, WalkCell cell)
        {
            if (id.IsNone) throw new ArgumentException("an actor needs an id", nameof(id));
            Id = id;
            Name = string.IsNullOrWhiteSpace(name) ? id.Value : name;
            Cell = cell;
        }

        public ActorId Id { get; }
        public string Name { get; }
        public WalkCell Cell { get; }
        public override string ToString() => $"{Name} ({Id}) on {Cell}";
    }

    /// When the unit meets an actor: a step the unit has committed (walked and paid) ends on the actor's cell or one walkable step
    /// from it (a Walk link from the unit's cell to the actor's). Only committed steps are asked: a preview, a hover, a zoom or a
    /// frame in which nothing walks never is.
    public static class EncounterRule
    {
        public const string Text = "contact: a step the unit commits ends on the actor's cell or one walkable step from it";

        public static bool InContact(IWalkWorld world, WalkCell unit, WalkCell actor) =>
            unit == actor || world.Classify(unit, actor).IsWalk;
    }

    /// What an encounter froze and hands back: where the unit stood, the movement left in its turn, the turn and its tier, the
    /// rest of its committed route, and the movement mode at that moment. A request's Resume carries the mode the encounter was
    /// ENTERED in; the return (BrickEncounters.LastReturn) carries the mode ACTIVE when it closed (the player may switch while held).
    public sealed class EncounterResume
    {
        public EncounterResume(WalkCell position, int remainingTenths, int turn, int turnTier, int turnAllowanceTenths,
                               IReadOnlyList<WalkCell> orderPath, MoveMode mode)
        {
            Position = position;
            RemainingTenths = remainingTenths;
            Turn = turn;
            TurnTier = turnTier;
            TurnAllowanceTenths = turnAllowanceTenths;
            OrderPath = new ReadOnlyCells((orderPath ?? Array.Empty<WalkCell>()).ToArray()); // round 21 adjudication: not castable back
            Mode = mode;
        }

        public WalkCell Position { get; }
        public int RemainingTenths { get; }
        public int Turn { get; }
        public int TurnTier { get; }
        public int TurnAllowanceTenths { get; }
        public IReadOnlyList<WalkCell> OrderPath { get; }
        public MoveMode Mode { get; }

        public static EncounterResume Of(BrickWalker walker, MoveMode mode) =>
            new EncounterResume(walker.Position, walker.RemainingTenths, walker.Turn, walker.TurnTier, walker.TurnAllowanceTenths,
                                walker.OrderPath, mode);

        /// Whether the walker stands exactly as this says (position, movement left, turn, tier, allowance, the route left).
        public bool Matches(BrickWalker walker) =>
            walker.Position == Position && walker.RemainingTenths == RemainingTenths && walker.Turn == Turn &&
            walker.TurnTier == TurnTier && walker.TurnAllowanceTenths == TurnAllowanceTenths && walker.OrderPath.SequenceEqual(OrderPath);

        /// The same map state (position, movement left, turn, tier, allowance, the route left), whatever the mode.
        public bool SameStateAs(EncounterResume other) =>
            other != null && other.Position == Position && other.RemainingTenths == RemainingTenths && other.Turn == Turn &&
            other.TurnTier == TurnTier && other.TurnAllowanceTenths == TurnAllowanceTenths && other.OrderPath.SequenceEqual(OrderPath);

        /// The same map state and the same mode.
        public bool SameAs(EncounterResume other) => SameStateAs(other) && other.Mode == Mode;

        public static string ModeName(MoveMode mode) => mode == MoveMode.Live ? "live" : "turn-based";

        public override string ToString() =>
            $"on {Position}, {BrickTerrainCosts.Format(RemainingTenths)} left in turn {Turn} (tier {TurnTier}), " +
            (OrderPath.Count >= 2 ? $"order to {OrderPath[OrderPath.Count - 1]} ({OrderPath.Count - 1} steps left)" : "no order") +
            $", {ModeName(Mode)}";
    }

    /// One encounter, raised once when the unit meets an actor: its id (deterministic: the session's count, never a clock or a
    /// random number), who started it and who was met, where both stood, the turn and mode, and what to hand back.
    /// Round 19 (recorded, NOT built): the owner wants each encounter to start at its own scale (the current one or finer, by
    /// encounter type or scale) and the card game to lay its cards on these very map hexes, with their terrain and floor. This
    /// request carries no scale and no footprint yet: see docs/track-b-encounter-placement-requirement.md.
    public sealed class EncounterRequest
    {
        public EncounterRequest(int sequence, ActorId initiator, ActorId target, WalkCell initiatorCell, WalkCell targetCell, int turn,
                                MoveMode mode, EncounterResume resume)
        {
            if (sequence < 1) throw new ArgumentOutOfRangeException(nameof(sequence));
            if (initiator.IsNone || target.IsNone) throw new ArgumentException("an encounter needs two actors");
            if (initiator == target) throw new ArgumentException("an actor cannot meet itself");
            Sequence = sequence;
            RequestId = IdFor(sequence);
            Initiator = initiator;
            Target = target;
            Participants = new[] { initiator, target };
            InitiatorCell = initiatorCell;
            TargetCell = targetCell;
            Turn = turn;
            Mode = mode;
            Resume = resume ?? throw new ArgumentNullException(nameof(resume));
        }

        public static string IdFor(int sequence) => $"rpg-encounter-{sequence:D4}";

        public string RequestId { get; }
        public int Sequence { get; }
        public ActorId Initiator { get; }
        public ActorId Target { get; }
        public IReadOnlyList<ActorId> Participants { get; }
        public WalkCell InitiatorCell { get; }
        public WalkCell TargetCell { get; }
        public int Turn { get; }
        public MoveMode Mode { get; }
        public EncounterResume Resume { get; }

        public override string ToString() => $"{RequestId}: {Initiator} on {InitiatorCell} met {Target} on {TargetCell}, turn {Turn}";
    }

    public enum EncounterResultKind
    {
        /// The RPG's own outcome: the unit backed off. Nothing is won or lost.
        Withdrawn,
        /// Resolved by the encounter's resolver (the card game, through a port); its outcome is the resolver's, carried as given.
        Resolved,
    }

    /// What comes back for one request. The outcome is opaque to the RPG in this slice: applying a result closes the encounter
    /// and records it; no outcome changes the map yet (what a resolved outcome does on the RPG side is a later design decision).
    public sealed class EncounterResult
    {
        public const string WithdrawSource = "rpg: the unit withdrew";

        public EncounterResult(string requestId, EncounterResultKind kind, string outcome, string source)
        {
            if (string.IsNullOrWhiteSpace(requestId)) throw new ArgumentException("a result names its request", nameof(requestId));
            RequestId = requestId;
            Kind = kind;
            Outcome = outcome ?? "";
            Source = source ?? "";
        }

        public string RequestId { get; }
        public EncounterResultKind Kind { get; }
        public string Outcome { get; }
        public string Source { get; }

        public static EncounterResult Withdraw(EncounterRequest request) =>
            new EncounterResult(request.RequestId, EncounterResultKind.Withdrawn, "withdrawn", WithdrawSource);

        public override string ToString() => $"{RequestId}: {Kind} ({Outcome}; {Source})";
    }

    public enum EncounterHandoffStatus { Accepted, Unavailable }

    /// What a port said when a request was offered to it.
    public sealed class EncounterHandoff
    {
        public EncounterHandoff(EncounterHandoffStatus status, string port, string detail)
        {
            Status = status;
            Port = port ?? "";
            Detail = detail ?? "";
        }

        public EncounterHandoffStatus Status { get; }
        public string Port { get; }
        public string Detail { get; }
        public bool IsAccepted => Status == EncounterHandoffStatus.Accepted;
        public override string ToString() => $"{Port}: {Status}{(Detail.Length > 0 ? " - " + Detail : "")}";
    }

    /// Where an encounter goes to be resolved. Offered each request once, when it is raised; it must not change the map. A result
    /// comes back later through BrickEncounters.Apply, naming the request.
    public interface IEncounterPort
    {
        string Name { get; }
        EncounterHandoff Submit(EncounterRequest request);
    }

    /// The port this build ships: there is no card-game encounter entry this project can call, and it says so.
    public sealed class UnavailableEncounterPort : IEncounterPort
    {
        public const string PortName = "card encounter";
        public const string MissingCapability =
            "no card-game encounter entry is callable from this project: it needs the card game's encounter resolution published " +
            "as a package this project depends on (added through depfile.yaml), and this build has none";

        public string Name => PortName;
        /// Requests offered (each is refused as unavailable; none is resolved here).
        public int Offered { get; private set; }

        public EncounterHandoff Submit(EncounterRequest request)
        {
            Offered++;
            return new EncounterHandoff(EncounterHandoffStatus.Unavailable, PortName, MissingCapability);
        }
    }

    public enum EncounterPhase { Roaming, Pending }

    public enum EncounterApplyStatus
    {
        Applied,
        /// No encounter is open.
        NothingOpen,
        /// An encounter is open, but the result names another request.
        WrongRequest,
        /// This request's result was applied already: a duplicate changes nothing.
        AlreadyApplied,
    }

    /// The encounter slice's state machine, wrapped round the unit's walker. In the slice it is the unit's only way to commit a move
    /// (Issue, WalkOn, AdvanceTurn, ResumeOrder) and its walker's step gate:
    ///  - ROAMING: orders walk as before. After each step an order commits, an actor in contact (EncounterRule) that is ARMED ends the
    ///    walk there (the step is walked and paid, the rest of the route kept) and the director raises one request for it, hands it
    ///    to the port, and is PENDING.
    ///  - PENDING: the map holds. A new order, an end of turn and live mode's own end of turn are refused and change nothing (the
    ///    walker is not called); views, hovers and the mode switch still work. Round 19 (D7): the hold is also the walker's own
    ///    rule (IWalkStepGate.HoldsWalker): ANY mutating walker call made while an encounter is open, by any caller, is refused
    ///    with WalkRefusalCode.Held before it touches anything, so the walker stays exactly as its request froze it. It ends only when a result for the open request is
    ///    applied (Apply; Withdraw is the RPG's own), exactly once: a duplicate, a late result or one for another request is refused
    ///    and changes nothing. Then the map is handed back exactly as it was frozen (EncounterResume) and the director is ROAMING.
    ///  - RETURN (round 18 review; round 19): the hand-back includes the movement left in the turn, never reset. Live mode's own
    ///    move-on (WalkOn) spends it first, walking the kept route on in the SAME turn; a new turn starts only when the next step
    ///    does not fit. The player's end-of-turn key (Enter, round 19) is AdvanceTurn: it always ends the turn, never spends the
    ///    movement left; in turn-based mode the player resumes with that movement by clicking the destination again (a new
    ///    order, through this director's Issue), or, by API, this director's ResumeOrder (round 20). The return records the mode
    ///    active when the encounter closed; the request keeps the mode it was entered in.
    ///  - EVERY COMMIT THROUGH THIS DIRECTOR (round 19 review gap, closed in round 20 by ResumeOrder(MoveMode)): the director's
    ///    commits (Issue, WalkOn, AdvanceTurn, ResumeOrder) raise the contact a walk stops at. A direct walker call (e.g.
    ///    BrickWalker.ResumeOrder) still asks this gate about each step but bypasses the raise, so the met actor would wait in
    ///    _met: in the slice, call the director, never the walker's commits. No demo path calls the walker directly.
    ///  - RE-ARMING: an actor that has been met is disarmed until a committed step ends out of its contact, so standing still,
    ///    walking on beside it or turning back next to it never raises it twice; walking away and coming back does. An actor in
    ///    contact with the unit's start is disarmed too (an encounter needs an approach).
    public sealed class BrickEncounters : IWalkStepGate
    {
        public const string PausedNote = "the map is held while an encounter is open: withdraw (Esc or a right-click) first";

        /// Round 19 (D1): why the director refused the last command, typed (null after an accepted one).
        public WalkRefusal LastCommandRefusal { get; private set; }

        private readonly BrickWalker _walker;
        private readonly IWalkWorld _world;
        private readonly List<MapActor> _actors;
        private readonly HashSet<ActorId> _armed = new HashSet<ActorId>();
        private readonly HashSet<string> _appliedIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<EncounterRequest> _requests = new List<EncounterRequest>();
        private readonly List<EncounterResult> _applied = new List<EncounterResult>();
        private readonly Dictionary<ActorId, int> _metCount = new Dictionary<ActorId, int>();
        private MapActor _met;      // met by the walk being committed, not raised yet
        private string _stopNote = "";

        public BrickEncounters(BrickWalker walker, ActorId unit, IEnumerable<MapActor> actors, IEncounterPort port)
        {
            _walker = walker ?? throw new ArgumentNullException(nameof(walker));
            if (unit.IsNone) throw new ArgumentException("the unit needs an id", nameof(unit));
            Port = port ?? throw new ArgumentNullException(nameof(port));
            _world = walker.World;
            Unit = unit;
            _actors = (actors ?? throw new ArgumentNullException(nameof(actors))).OrderBy(a => a.Id.Value, StringComparer.Ordinal).ToList();
            var ids = new HashSet<ActorId> { unit };
            foreach (var actor in _actors)
            {
                if (!ids.Add(actor.Id)) throw new ArgumentException($"actor ids must be distinct: {actor.Id} is used twice");
                if (!_world.IsCell(actor.Cell)) throw new ArgumentException($"{actor} does not stand on a walkable cell");
                if (!EncounterRule.InContact(_world, walker.Position, actor.Cell)) _armed.Add(actor.Id);
                _metCount[actor.Id] = 0;
            }
            if (_walker.StepGate != null) throw new InvalidOperationException("the walker already has a step gate");
            _walker.StepGate = this;
        }

        public ActorId Unit { get; }
        public IReadOnlyList<MapActor> Actors => _actors;
        public IEncounterPort Port { get; }
        public BrickWalker Walker => _walker;

        public EncounterPhase Phase => Open != null ? EncounterPhase.Pending : EncounterPhase.Roaming;
        /// True while an encounter is open: the map is held.
        public bool Paused => Open != null;
        /// The open request (null while roaming).
        public EncounterRequest Open { get; private set; }
        /// What the port said about the open request.
        public EncounterHandoff OpenHandoff { get; private set; }
        public IReadOnlyList<EncounterRequest> Requests => _requests;
        public EncounterRequest LastRequest => _requests.Count > 0 ? _requests[_requests.Count - 1] : null;
        public IReadOnlyList<EncounterResult> Applied => _applied;
        public EncounterResult LastResult => _applied.Count > 0 ? _applied[_applied.Count - 1] : null;
        /// What the last applied result handed back: the walker as it stood when that encounter closed, with the mode ACTIVE then.
        public EncounterResume LastReturn { get; private set; }
        /// The request the last applied result closed (its Resume keeps the mode the encounter was ENTERED in).
        public EncounterRequest LastClosed { get; private set; }
        public int RequestsRaised => _requests.Count;
        public int ResultsApplied => _applied.Count;
        public int ResultsRefused { get; private set; }
        public EncounterApplyStatus? LastRefusal { get; private set; }
        /// Round 19 (D1): the last refused result in words (the code is LastRefusal); empty before any.
        public string LastRefusalReason { get; private set; } = "";
        /// Commands refused because an encounter was open (orders, ends of turn, resumes, cancels).
        public int CommandsHeld { get; private set; }
        /// Steps the walker asked the gate about: committed steps only (a preview never asks).
        public int StepsChecked { get; private set; }

        public bool IsArmed(ActorId id) => _armed.Contains(id);
        /// How many encounters with this actor have closed (one per applied result).
        public int TimesMet(ActorId id) => _metCount.TryGetValue(id, out int n) ? n : 0;
        public MapActor ActorById(ActorId id) => _actors.FirstOrDefault(a => a.Id == id);

        // ------------------------------------------------------------------ the unit's commits

        /// Walker.Issue, unless an encounter is open (then refused: nothing changes, Plan null, Accepted false, Refusal Held).
        public OrderStep Issue(WalkCell destination, MoveMode mode)
        {
            if (Paused) return Held($"order to {destination}");
            var step = _walker.Issue(destination);
            LastCommandRefusal = step.Refusal;
            Raise(mode);
            return step;
        }

        /// Walker.WalkOn (round 18 review): live mode's own end of turn. The movement left this turn pays first, so a route an
        /// encounter stopped mid-turn walks on in the same turn; a new turn starts only when the next step does not fit. Round 19:
        /// no longer the player's end-of-turn key (that is AdvanceTurn). Refused while an encounter is open (no new turn, nothing
        /// walks).
        public OrderStep WalkOn(int nextTier, MoveMode mode)
        {
            if (Paused) return Held("move on");
            var step = _walker.WalkOn(nextTier);
            LastCommandRefusal = null;
            Raise(mode);
            return step;
        }

        /// Walker.AdvanceTurn: a new turn now, whatever movement is left, then the next part of the order, if any. Round 19: the
        /// player's end-of-turn key (Enter, BrickControls.EndTurnKey) in both modes. Refused while an encounter is open (no new
        /// turn, nothing walks).
        public OrderStep AdvanceTurn(int nextTier, MoveMode mode)
        {
            if (Paused) return Held("end of turn");
            var step = _walker.AdvanceTurn(nextTier);
            LastCommandRefusal = null;
            Raise(mode);
            return step;
        }

        /// Walker.ResumeOrder (round 20; round 19 review, Gemini #1): resume, not end the turn. The kept route walks on in THIS
        /// turn with the movement left, and a contact the resumed walk stops at is raised here, exactly once, like any commit
        /// (Raise). Refused, changing nothing, when there is nothing to resume (NoOrder) or the next step needs a new turn
        /// (NeedsNewTurn); refused while an encounter is open (Held: nothing walks, nothing is raised). No key calls it in the demo:
        /// the player resumes with a click (Issue) and live mode with WalkOn.
        public OrderStep ResumeOrder(MoveMode mode)
        {
            if (Paused) return Held("resume");
            var step = _walker.ResumeOrder();
            LastCommandRefusal = step.Refusal;
            Raise(mode);
            return step;
        }

        /// Walker.CancelOrder while roaming; while an encounter is open the order is part of what is handed back, so it stays (the
        /// refusal is LastCommandRefusal, Held).
        public bool CancelOrder()
        {
            if (Paused) { Held("cancel"); return false; }
            bool cancelled = _walker.CancelOrder();
            LastCommandRefusal = cancelled ? null : _walker.LastRefusal;
            return cancelled;
        }

        /// Live mode's own end of turn may run only while roaming.
        public bool AllowsLiveAdvance => !Paused;

        private OrderStep Held(string subject)
        {
            CommandsHeld++;
            LastCommandRefusal = new WalkRefusal(WalkRefusalCode.Held, PausedNote, subject);
            return new OrderStep(null, new[] { _walker.Position }, 0, false, false, PausedNote, LastCommandRefusal);
        }

        private void Raise(MoveMode mode)
        {
            var met = _met;
            _met = null;
            if (met == null) return;
            var request = new EncounterRequest(_requests.Count + 1, Unit, met.Id, _walker.Position, met.Cell, _walker.Turn, mode,
                                               EncounterResume.Of(_walker, mode));
            _requests.Add(request);
            Open = request;
            OpenHandoff = null;
            var handoff = Port.Submit(request);
            // Round 18 review: a port that resolves synchronously may Apply inside Submit; its handoff then belongs to a closed
            // request and is not kept (no stale OpenHandoff while roaming).
            if (Open == request) OpenHandoff = handoff;
        }

        // ------------------------------------------------------------------ the walker's step gate

        /// Asked once per committed step, in order (BrickWalker.ContinueOrder). Re-arms every actor this step ends out of contact
        /// with; stops the walk at the first ARMED actor in contact (in id order), disarming it.
        public bool StopsAfterStepOnto(WalkCell cell)
        {
            StepsChecked++;
            foreach (var actor in _actors)
                if (!_armed.Contains(actor.Id) && !EncounterRule.InContact(_world, cell, actor.Cell)) _armed.Add(actor.Id);
            if (Paused || _met != null) return true; // never walk on past a contact or with an encounter open
            foreach (var actor in _actors)
            {
                if (!_armed.Contains(actor.Id) || !EncounterRule.InContact(_world, cell, actor.Cell)) continue;
                _armed.Remove(actor.Id);
                _met = actor;
                _stopNote = $"met {actor.Name} ({actor.Id}) on {actor.Cell}";
                return true;
            }
            return false;
        }

        public string StopNote => _stopNote;

        /// Round 19 (D7): the walker's own hold: while an encounter is open every mutating walker call is refused, changing nothing.
        public bool HoldsWalker => Paused;
        public string HoldNote => PausedNote;

        // ------------------------------------------------------------------ results

        /// Applies a result to the open encounter, exactly once: it must name the open request, which has had none before. Then the
        /// map is handed back as it was frozen and the director is roaming. Anything else is refused and changes nothing.
        /// activeMode: the movement mode active now (the player may have switched while held); the return records it.
        public EncounterApplyStatus Apply(EncounterResult result, MoveMode activeMode)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            EncounterApplyStatus status;
            if (_appliedIds.Contains(result.RequestId)) status = EncounterApplyStatus.AlreadyApplied;
            else if (Open == null) status = EncounterApplyStatus.NothingOpen;
            else if (!string.Equals(result.RequestId, Open.RequestId, StringComparison.Ordinal)) status = EncounterApplyStatus.WrongRequest;
            else
            {
                _appliedIds.Add(result.RequestId);
                _applied.Add(result);
                _metCount[Open.Target] = TimesMet(Open.Target) + 1;
                LastReturn = EncounterResume.Of(_walker, activeMode);
                LastClosed = Open;
                Open = null;
                OpenHandoff = null;
                return EncounterApplyStatus.Applied;
            }
            ResultsRefused++;
            LastRefusal = status;
            LastRefusalReason = status == EncounterApplyStatus.AlreadyApplied ? $"{result.RequestId} was applied already: a duplicate changes nothing"
                              : status == EncounterApplyStatus.NothingOpen ? $"no encounter is open: {result.RequestId} is late or unknown"
                              : $"the open encounter is {Open.RequestId}, not {result.RequestId}";
            return status;
        }

        /// The RPG's own way out of an open encounter: the unit backs off, nothing won or lost. NothingOpen while roaming.
        public EncounterApplyStatus Withdraw(MoveMode activeMode)
        {
            if (Open == null)
            {
                ResultsRefused++;
                LastRefusal = EncounterApplyStatus.NothingOpen;
                LastRefusalReason = "no encounter is open: nothing to withdraw from";
                return EncounterApplyStatus.NothingOpen;
            }
            return Apply(EncounterResult.Withdraw(Open), activeMode);
        }
    }

    /// The words the demo shows for the slice (pure, so the .NET tests pin them).
    public static class BrickEncounterText
    {
        public const string Title = "ENCOUNTER";

        public static string Banner(BrickEncounters e)
        {
            if (e == null) return "";
            var open = e.Open;
            if (open != null)
            {
                var target = e.ActorById(open.Target);
                var handoff = e.OpenHandoff;
                string resolver = handoff == null ? "not offered"
                                : handoff.IsAccepted ? $"handed to {handoff.Port}; waiting for its result"
                                : $"{handoff.Port} UNAVAILABLE: {handoff.Detail}";
                return $"{Title} {open.RequestId}: {open.Initiator} met {(target != null ? target.Name : "?")} ({open.Target}) on {open.TargetCell}.\n" +
                       $"Resolution: {resolver}.\n" +
                       $"The map is held: no new order, no end of turn, live mode waits. Frozen: {open.Resume}.\n" +
                       "Esc or right-click: withdraw (the RPG's own outcome: nothing won or lost; the map comes back as it was).";
            }
            var last = e.LastResult;
            string actors = string.Join("; ", e.Actors.Select(a => $"{a.Name} ({a.Id}) on {a.Cell}{(e.IsArmed(a.Id) ? "" : ", met: walk away to meet again")}"));
            if (last == null) return $"Encounters on: {actors}. Walk next to {(e.Actors.Count == 1 ? "it" : "one")} to meet it.";
            var closed = e.LastClosed;
            string entered = closed != null && e.LastReturn != null && closed.Mode != e.LastReturn.Mode
                ? $" (entered {EncounterResume.ModeName(closed.Mode)})" : "";
            return $"Back on the map after {last.RequestId} ({last.Kind.ToString().ToLowerInvariant()}): {e.LastReturn}{entered}. {actors}.";
        }
    }

    /// Round 21: the encounter slice's actors exactly as the demo places them. BrickChunkBootstrap builds its director from Actors, and
    /// the tests use the same list.
    /// - The default slice (--encounter-slice) is rounds 18-20's, unchanged: the wanderer alone.
    /// - The resume route (ResumeRouteArg, opt-in; it switches the slice on too) adds a second actor that the kept route to [4,4] f3
    ///   meets one step after the wanderer. So after a withdrawal the resume key (BrickControls.ResumeKey) shows the director's
    ///   ResumeOrder walking on in the same turn and raising that second contact, exactly once.
    public static class BrickSliceActors
    {
        public const string ResumeRouteArg = "--encounter-resume";
        public static readonly ActorId UnitId = new ActorId("rpg.unit.1");
        public static readonly ActorId WandererId = new ActorId("rpg.npc.1");
        public const string WandererName = "wanderer";
        /// Open ground just east of the round-8 scene, out of contact with the start; the route east to [4,4] f3 meets it at [2,1].
        public static readonly WalkCell WandererCell = new WalkCell(new BrickChunk(3, 1), 3);
        public static readonly ActorId SecondId = new ActorId("rpg.npc.2");
        public const string SecondName = "second wanderer";
        /// In contact with [3,2] f3 and [3,3] f3 only: not with the start, [2,0], [2,1] or [4,4]. So the first leg of the route is the
        /// default slice's exactly, and the resumed leg meets this actor on its first step, [3,2].
        public static readonly WalkCell SecondCell = new WalkCell(new BrickChunk(4, 2), 3);

        public static MapActor[] Actors(bool resumeRoute) => resumeRoute
            ? new[] { new MapActor(WandererId, WandererName, WandererCell), new MapActor(SecondId, SecondName, SecondCell) }
            : new[] { new MapActor(WandererId, WandererName, WandererCell) };
    }
}
