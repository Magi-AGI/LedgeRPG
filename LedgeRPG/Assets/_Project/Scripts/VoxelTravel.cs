using System;
using System.Collections.Generic;
using System.Globalization;

namespace Magi.LedgeRPG
{
    // =====================================================================================================================
    // LANE 3: DISTANCE-INVARIANT TRAVEL, slice 1. OPT-IN AND PURE: nothing in the game calls this yet, and no existing rule changes.
    //
    // The owner (2026-12-18): "if they have to walk 10 kilometers to their destination, then they have to walk 10 kilometers in-game.
    // But then the technical distance for the Unity objects is separate from that." This file is that rule, on its own:
    //   DISTANCE  a route is measured once, when the order is given, in world decimetres: the planner's own step costs, which are the
    //             real metres between the walk cells a step joins (VoxelRoute.FindCoarse). Nothing afterwards is an input here - not
    //             the camera level, the drawn level, the render scale or the playback rate - so none of them can change a route's
    //             length or a unit's progress along it.
    //   TIME      a turn is a number of simulated seconds the caller hands in: an explicit setting, or, unchanged, the ledger's
    //             6 x 10^n s for a tier (VoxelLedger.TurnSeconds). A unit moving at `speed` covers speed x seconds of its route.
    //   PARTIAL   a turn ends wherever its time runs out, in the middle of a step if need be; the next turn carries on from exactly
    //             there. Nothing is rounded to a step or a hex, and no part of a turn's movement is lost while the route goes on.
    //   ARRIVAL   the unit stops exactly at the route's end. The rest of that turn is reported as unused: not spent, not carried.
    // So the simulated time a route takes is its length / speed whatever the turn length, and the number of turns it takes is
    // ceil(length / (speed x turn seconds)). Everything a view shows (Unity units, the floating origin, hexes, playback time) is
    // derived FROM these numbers, one way (TravelView), and never fed back.
    //
    // CURRENT behaviour, for contrast (VoxelWalker, untouched by this file): a turn's movement is 6 x 10^n m for the tier of the camera
    // level the turn was ended at; a step that does not fit what is left of it waits for the next turn, and the rest is lost.
    // =====================================================================================================================

    /// A route, fixed when the order is given: its points (world metres) and the length of each step between them (world decimetres).
    /// Immutable: a view cannot reach it.
    public sealed class TravelRoute
    {
        private readonly OVec[] _points;
        private readonly long[] _stepDm;
        private readonly long[] _startDm; // the distance along the route at the start of each step

        /// The route's length, in world decimetres. Measured once, here.
        public long LengthDm { get; }
        public int Steps => _stepDm.Length;
        public IReadOnlyList<OVec> Points => _points;
        public long StepDm(int i) => _stepDm[i];
        public long StartDm(int i) => _startDm[i];

        /// `points`: one more than the steps. `stepDm`: each step's length, at least 1 dm (as the planner's are). The two are kept as
        /// given: the length is the distance rule's, the points are where the steps begin and end.
        public TravelRoute(IReadOnlyList<OVec> points, IReadOnlyList<long> stepDm)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (stepDm == null) throw new ArgumentNullException(nameof(stepDm));
            if (points.Count != stepDm.Count + 1) throw new ArgumentException("a route has one more point than steps");
            _points = new OVec[points.Count];
            for (int i = 0; i < points.Count; i++) _points[i] = points[i];
            _stepDm = new long[stepDm.Count];
            _startDm = new long[stepDm.Count];
            long total = 0;
            for (int i = 0; i < stepDm.Count; i++)
            {
                if (stepDm[i] < 1) throw new ArgumentException("step " + i.ToString(CultureInfo.InvariantCulture) + " is shorter than 1 dm");
                _stepDm[i] = stepDm[i];
                _startDm[i] = total;
                total = checked(total + stepDm[i]);
            }
            LengthDm = total;
        }

        /// The route of a plan from the planner, as the demo commits it (preview = commit): the floor points of its cells, and its own
        /// step costs in decimetres.
        public static TravelRoute FromPlan(VoxelPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (!plan.Ok) throw new ArgumentException("the plan was refused: " + plan.Refusal);
            if (plan.Path.Count == 0) throw new ArgumentException("the plan has no cells");
            var points = new OVec[plan.Path.Count];
            for (int i = 0; i < points.Length; i++)
            {
                VoxelPlanet.FloorPoint(plan.Path[i], out double x, out double y, out double z);
                points[i] = new OVec(x, y, z);
            }
            var steps = new long[plan.StepCosts.Count];
            for (int i = 0; i < steps.Length; i++) steps[i] = plan.StepCosts[i];
            return new TravelRoute(points, steps);
        }

        /// Which step a distance along the route falls in, and how far into it. At the route's end: the last step, at its full length.
        public void Locate(long doneDm, out int step, out long intoDm)
        {
            if (doneDm < 0 || doneDm > LengthDm) throw new ArgumentOutOfRangeException(nameof(doneDm));
            if (Steps == 0) { step = 0; intoDm = 0; return; }
            if (doneDm == LengthDm) { step = Steps - 1; intoDm = _stepDm[step]; return; }
            int lo = 0, hi = Steps - 1; // the last step whose start is at or before doneDm
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (_startDm[mid] <= doneDm) lo = mid; else hi = mid - 1;
            }
            step = lo;
            intoDm = doneDm - _startDm[lo];
        }

        /// The world point a distance along the route reaches: on the step it falls in, at that fraction of the step's length. The
        /// route's end is its last point exactly.
        public OVec PointAt(long doneDm)
        {
            if (doneDm < 0 || doneDm > LengthDm) throw new ArgumentOutOfRangeException(nameof(doneDm));
            if (doneDm == LengthDm) return _points[_points.Length - 1]; // the end, exactly (a route of no steps too)
            Locate(doneDm, out int step, out long intoDm);
            return intoDm == 0 ? _points[step] : OVec.Lerp(_points[step], _points[step + 1], intoDm / (double)_stepDm[step]);
        }
    }

    /// One turn of travel: what its time allowed, what was moved, where it stopped.
    public readonly struct TravelTurn
    {
        public readonly int Turn;              // 1 for the first turn of the order
        public readonly long TurnSeconds;      // the simulated seconds the turn lasted, as handed in
        public readonly long SpeedDmPerSecond;
        public readonly long BudgetDm;         // speed x TurnSeconds
        public readonly long MovedDm;          // the budget, or what was left of the route if that was less
        public readonly long DoneDm;           // along the route, after the turn
        public readonly int Step;              // the step the turn ended in
        public readonly long IntoStepDm;       // and how far into it
        public readonly bool Arrived;

        public TravelTurn(int turn, long turnSeconds, long speed, long budgetDm, long movedDm, long doneDm, int step, long intoStepDm, bool arrived)
        {
            Turn = turn; TurnSeconds = turnSeconds; SpeedDmPerSecond = speed; BudgetDm = budgetDm; MovedDm = movedDm; DoneDm = doneDm;
            Step = step; IntoStepDm = intoStepDm; Arrived = arrived;
        }

        /// Ended inside a step, not at either of its ends.
        public bool MidStep(TravelRoute route) => !Arrived && IntoStepDm > 0 && IntoStepDm < route.StepDm(Step);
        /// Simulated seconds of the turn spent moving, and left unused (only an arrival turn leaves any).
        public double SecondsMoving => MovedDm / (double)SpeedDmPerSecond;
        public double SecondsUnused => TurnSeconds - SecondsMoving;

        public override string ToString() =>
            "turn " + Turn.ToString(CultureInfo.InvariantCulture) + ": " + TurnSeconds.ToString(CultureInfo.InvariantCulture) + " s, moved " +
            MovedDm.ToString(CultureInfo.InvariantCulture) + " dm of " + BudgetDm.ToString(CultureInfo.InvariantCulture) + ", done " +
            DoneDm.ToString(CultureInfo.InvariantCulture) + " dm, step " + Step.ToString(CultureInfo.InvariantCulture) + " +" +
            IntoStepDm.ToString(CultureInfo.InvariantCulture) + " dm" + (Arrived ? ", ARRIVED" : "") + "; moving " +
            SecondsMoving.ToString("0.###", CultureInfo.InvariantCulture) + " s, unused " + SecondsUnused.ToString("0.###", CultureInfo.InvariantCulture) + " s";
    }

    /// A unit's progress along one route. Changed only by AdvanceTurn, which takes no view input.
    public sealed class TravelOrder
    {
        /// The walker's own speed: 1 m/s, 10 dm a second (the ledger's turn of 6 x 10^n s moves 6 x 10^n m).
        public const long WalkDmPerSecond = 10;

        public TravelRoute Route { get; }
        public long SpeedDmPerSecond { get; }
        public long DoneDm { get; private set; }
        /// Turns this order has been advanced through while it still had route left.
        public int Turns { get; private set; }
        public long LeftDm => Route.LengthDm - DoneDm;
        public bool Arrived => DoneDm == Route.LengthDm;
        /// Simulated seconds spent moving so far: the distance done / the speed, whatever the turns were.
        public double SecondsTravelled => DoneDm / (double)SpeedDmPerSecond;
        /// Where the unit is, in world metres (the route's point at DoneDm).
        public OVec Point => Route.PointAt(DoneDm);

        public TravelOrder(TravelRoute route, long speedDmPerSecond = WalkDmPerSecond)
        {
            Route = route ?? throw new ArgumentNullException(nameof(route));
            if (speedDmPerSecond < 1) throw new ArgumentOutOfRangeException(nameof(speedDmPerSecond), "a unit moves at least 1 dm a second");
            SpeedDmPerSecond = speedDmPerSecond;
        }

        /// One turn of `turnSeconds` simulated seconds: the unit moves speed x turnSeconds along the route, or what is left of it, and
        /// stops there - mid-step if that is where the time runs out, exactly at the end if it arrives.
        public TravelTurn AdvanceTurn(long turnSeconds)
        {
            if (turnSeconds < 0) throw new ArgumentOutOfRangeException(nameof(turnSeconds));
            long budget = checked(SpeedDmPerSecond * turnSeconds);
            long moved = 0;
            if (!Arrived)
            {
                Turns++;
                moved = Math.Min(budget, LeftDm);
                DoneDm += moved;
            }
            Route.Locate(DoneDm, out int step, out long into);
            return new TravelTurn(Turns, turnSeconds, SpeedDmPerSecond, budget, moved, DoneDm, step, into, Arrived);
        }

        /// How many more turns of `turnSeconds` the rest of the route takes: ceil(left / (speed x turnSeconds)).
        public long TurnsToArrive(long turnSeconds)
        {
            if (Arrived) return 0;
            if (turnSeconds < 1) throw new ArgumentOutOfRangeException(nameof(turnSeconds));
            long budget = checked(SpeedDmPerSecond * turnSeconds);
            return (LeftDm + budget - 1) / budget;
        }

        /// Everything the order owns, in one line: what no view may change.
        public string StateKey()
        {
            Route.Locate(DoneDm, out int step, out long into);
            return "done " + DoneDm.ToString(CultureInfo.InvariantCulture) + " of " + Route.LengthDm.ToString(CultureInfo.InvariantCulture) + " dm, turns " +
                   Turns.ToString(CultureInfo.InvariantCulture) + ", step " + step.ToString(CultureInfo.InvariantCulture) + " +" + into.ToString(CultureInfo.InvariantCulture) +
                   " dm, point " + Point.X.ToString("R", CultureInfo.InvariantCulture) + " " + Point.Y.ToString("R", CultureInfo.InvariantCulture) + " " +
                   Point.Z.ToString("R", CultureInfo.InvariantCulture);
        }
    }

    /// What a VIEW makes of travel - never an input to the rules above. Here so the tests can change the view between turns and show the
    /// rules do not move.
    public static class TravelView
    {
        /// How many hexes of a drawn level a distance spans (a hex is 2 cubes of that level across): the same 10 km is 2,500 hexes of
        /// 4 m at level 1, or about 2.4 hexes of 4.1 km at level 11.
        public static double HexesSpanned(long distanceDm, int drawnLevel) => distanceDm / 10.0 / (2.0 * VoxelPlanet.CubeEdge(drawnLevel));

        /// The wall-clock seconds a playback shows `simulatedSeconds` of walking in, at `simulatedSecondsPerWallSecond`.
        public static double WallSeconds(double simulatedSeconds, double simulatedSecondsPerWallSecond)
        {
            if (simulatedSecondsPerWallSecond <= 0) throw new ArgumentOutOfRangeException(nameof(simulatedSecondsPerWallSecond));
            return simulatedSeconds / simulatedSecondsPerWallSecond;
        }

        /// Unity units for a world point, the way the cube planet's demo draws (VoxelPlanetDemo.V): metres from its floating origin, in
        /// single precision. A rendering conversion only.
        public static void ToUnits(OVec world, OVec origin, out float x, out float y, out float z)
        {
            x = (float)(world.X - origin.X); y = (float)(world.Y - origin.Y); z = (float)(world.Z - origin.Z);
        }

        public static OVec FromUnits(float x, float y, float z, OVec origin) => new OVec(origin.X + x, origin.Y + y, origin.Z + z);
    }
}
