using System;
using System.Globalization;

namespace Magi.LedgeRPG
{
    /// LANE 3: the three scales, kept apart and set by the player. The owner (2026-12-19): "an indicator bar or set of indicator bars in
    /// the UI along with separate buttons that can control the three different scales ... the scrollwheel changes the visual scale, which by
    /// default sets the game scale and time scale on set intervals. But if I press any buttons to move those other scales independently of
    /// the visual scale, then they are no longer 'locked' to the visual scale and can change independently ... a little lock icon above each
    /// to indicate that locked status and allow us to manually unlock or lock the scale". PROVISIONAL, for a playtest; not canon.
    ///
    /// The pure rules (no UnityEngine): VoxelScaleBar.cs draws them and applies them; LedgeRPG.Lane4x.Tests checks them.
    ///   VISUAL - the camera level k. The scroll wheel sets it, and it is the SOURCE the other two follow while they are locked. It alone
    ///            drives the hexes: the drawn ones (VoxelZoom.DrawnLevel) and the ones orders step between (VoxelRoute.RouteLevel).
    ///   GAME   - a decimal magnitude, the power of ten n (x 10^n). The owner (2026-12-19): "The game scale refers to specific powers of
    ///            10 ... exactly aligned with the time scaling ... Each power of 10, we want to increment the game scale just as we're
    ///            incrementing the time scale ... things like how powerful units are or the value of energy at different levels ...
    ///            completely independent of the hexes". Locked: the view's tier, VoxelLedger.TierAt(k), the same n TIME's 6 x 10^n s
    ///            comes from, so the two step together at every power of ten. NO RULE READS IT YET: no unit power or energy exists.
    ///   TIME   - the simulated seconds one turn lasts (not how fast a walk is shown). Locked: the view's tier, as today (6 x 10^TierAt(k) s).
    /// The rules:
    ///   - a follower's - or + unlocks that follower only, and steps it from the value it showed;
    ///   - unlocking holds the value it showed;
    ///   - locking follows the view again at once.
    /// A launch override (--lane3-travel SECONDS) starts TIME unlocked at SECONDS, marked as the launch's. A fresh start has both locked.
    /// A change of TIME reaches the turn in progress too (its movement follows TIME both ways, never under what the unit has walked in it:
    /// VoxelWalker.RetimeTurnInProgress; corrected 2026-12-20 after the owner found a turn begun zoomed out kept its long movement after
    /// zooming back in) and every turn after it; an order already given keeps its route.
    public enum ScaleSource { View, Player, Launch }

    /// One follower: locked to the view, or holding its own value.
    public sealed class ScaleFollower
    {
        public bool Locked { get; private set; } = true;
        public long Held { get; private set; }
        public ScaleSource Source { get; private set; } = ScaleSource.View;
        public long Value(long viewValue) => Locked ? viewValue : Held;
        internal void Hold(long value, ScaleSource source) { Locked = false; Held = value; Source = source; }
        internal void Follow() { Locked = true; Held = 0; Source = ScaleSource.View; }
    }

    public sealed class VoxelScales
    {
        /// GAME's range: the owner's ten game scales, 10^0 to 10^9.
        public const int MinGameScale = 0, MaxGameScale = 9;

        /// The turn lengths - and + step through, in seconds: 6 s to 2 years, in round numbers. The view's own lengths (6 x 10^n s) are not
        /// all on it: a value off the ladder steps to the nearest one in the direction pressed.
        public static readonly long[] TimeSteps =
        {
            6, 30, 60, 300, 600, 1800, 3600, 7200, 21600, 43200, 86400, 172800, 604800, 1209600, 2592000, 7776000, 31536000, 63072000,
        };

        public readonly ScaleFollower Game = new ScaleFollower();
        public readonly ScaleFollower Time = new ScaleFollower();
        /// The seconds the launch set (--lane3-travel), 0 for a fresh start.
        public long LaunchSeconds { get; }
        /// Every - and + press and every lock click, in order (the self-test and the log read it).
        public int Changes { get; private set; }

        private readonly VoxelPlanet _p;
        private readonly int _cap;

        public VoxelScales(VoxelPlanet planet, int orderCap, long launchSeconds)
        {
            _p = planet ?? throw new ArgumentNullException(nameof(planet));
            if (orderCap < 0) throw new ArgumentOutOfRangeException(nameof(orderCap));
            if (launchSeconds < 0) throw new ArgumentOutOfRangeException(nameof(launchSeconds));
            _cap = orderCap;
            LaunchSeconds = launchSeconds;
            if (launchSeconds > 0) Time.Hold(launchSeconds, ScaleSource.Launch);
        }

        private int Capped(int k) => Math.Max(0, Math.Min(k, _cap));

        /// The view's own values at camera level k. Above the order cap they are the cap's (no turn ends up there). GAME's and TIME's
        /// come from the one tier n, so while both are locked TIME is exactly 6 x 10^GAME s.
        public int ViewGameScale(int k) => VoxelLedger.TierAt(Capped(k));
        public long ViewTurnSeconds(int k) => VoxelLedger.TurnSeconds(VoxelLedger.TierAt(Capped(k)));

        /// The values in force at camera level k.
        public int GameScale(int k) => (int)Game.Value(ViewGameScale(k));
        public long TurnSeconds(int k) => Time.Value(ViewTurnSeconds(k));

        /// What VISUAL drives at camera level k: the level of the hexes drawn and of the hexes orders step between (the planet's own
        /// rules, unchanged; GAME never enters them).
        public int DrawnLevel(int k) => VoxelZoom.DrawnLevel(_p, k);
        public int OrderLevel(int k) => VoxelRoute.RouteLevel(_p, k);

        public void StepGame(int k, int dir)
        {
            Game.Hold(Math.Max(MinGameScale, Math.Min(MaxGameScale, GameScale(k) + Math.Sign(dir))), ScaleSource.Player);
            Changes++;
        }

        public void StepTime(int k, int dir)
        {
            Time.Hold(NextTime(TurnSeconds(k), dir), ScaleSource.Player);
            Changes++;
        }

        public void ToggleGame(int k)
        {
            if (Game.Locked) Game.Hold(ViewGameScale(k), ScaleSource.Player);
            else Game.Follow();
            Changes++;
        }

        public void ToggleTime(int k)
        {
            if (Time.Locked) Time.Hold(ViewTurnSeconds(k), ScaleSource.Player);
            else Time.Follow();
            Changes++;
        }

        /// The next turn length up (dir > 0) or down (dir < 0) the ladder from `from`. At either end of the ladder it stays where it is.
        public static long NextTime(long from, int dir)
        {
            if (dir > 0)
            {
                foreach (long s in TimeSteps) if (s > from) return s;
                return Math.Max(from, TimeSteps[TimeSteps.Length - 1]);
            }
            if (dir < 0)
            {
                for (int i = TimeSteps.Length - 1; i >= 0; i--) if (TimeSteps[i] < from) return TimeSteps[i];
                return Math.Min(from, TimeSteps[0]);
            }
            return from;
        }

        // ------------------------------------------------------------------ the words the panel shows (actual values and units)

        private static readonly CultureInfo C = CultureInfo.InvariantCulture;

        /// A turn length, exact: "6 s", "10 min", "1 h 40 min", "16 h 40 min", "1 d", "6.9 d".
        public static string Duration(long seconds)
        {
            if (seconds < 60) return seconds.ToString(C) + " s";
            if (seconds < 3600)
            {
                long m = seconds / 60, s = seconds % 60;
                return m.ToString(C) + " min" + (s > 0 ? " " + s.ToString(C) + " s" : "");
            }
            if (seconds < 86400)
            {
                long h = seconds / 3600, m = (seconds % 3600) / 60, s = seconds % 60;
                return h.ToString(C) + " h" + (m > 0 ? " " + m.ToString(C) + " min" : "") + (s > 0 ? " " + s.ToString(C) + " s" : "");
            }
            if (seconds % 86400 == 0) return (seconds / 86400).ToString("#,0", C) + " d";
            return (seconds / 86400.0).ToString("#,0.#", C) + " d";
        }

        /// VISUAL: the camera level, its x2^k, and the wheel's own position between levels (a quarter level a detent).
        public static string VisualText(int k, double wheel) =>
            "level " + k.ToString(C) + "  ·  x" + (1L << k).ToString("#,0", C) + "  ·  wheel " + wheel.ToString("0.00", C);

        /// What VISUAL drives: the hexes it draws (their width, and how many are outlined now) and the cells orders step between.
        public static string HexesText(int drawnLevel, int outlined, int orderLevel) =>
            "hexes " + VoxelLedger.Metres(checked(VoxelLedger.HexWidthM(drawnLevel) * 10)) + " (" + outlined.ToString("#,0", C) + " shown), orders " +
            (orderLevel <= 0 ? "1 m cells" : VoxelLedger.Metres(checked(VoxelLedger.HexWidthM(orderLevel) * 10)));

        /// How many wheel detents from `wheel` the camera level switches, each way (VoxelDollyBand's band: 0.5 + hysteresis either side).
        public static int StepsUp(int k, double wheel, int detents) => (int)Math.Ceiling((SwitchUp(k) - wheel) * detents - 1e-9);
        public static int StepsDown(int k, double wheel, int detents) => (int)Math.Ceiling((wheel - SwitchDown(k)) * detents - 1e-9);

        /// "to 14: 1 wheel step  ·  to 12: 5": the approach to the next camera level either way, as the wheel moves between them.
        public static string NextText(int k, double wheel, int top, int detents)
        {
            string up = k < top ? "to " + (k + 1).ToString(C) + ": " + Steps(StepsUp(k, wheel, detents)) : "";
            string down = k > 0 ? "to " + (k - 1).ToString(C) + ": " + StepsDown(k, wheel, detents).ToString(C) : "";
            return up.Length > 0 && down.Length > 0 ? up + "  ·  " + down : up + down;
        }

        private static string Steps(int n) => n.ToString(C) + (n == 1 ? " wheel step" : " wheel steps");

        /// GAME: the power of ten, with its multiplier: "n 4  ·  x10,000 (10^4)".
        public static string GameText(int n) =>
            "n " + n.ToString(C) + "  ·  x" + VoxelLedger.Pow10(n).ToString("#,0", C) + " (10^" + n.ToString(C) + ")";

        /// What GAME governs, honestly: nothing reads it yet.
        public const string GameGoverns = "for unit power and energy (unused yet)";

        public static string TimeText(long seconds) =>
            Duration(seconds) + " a turn  ·  " + VoxelLedger.Metres(checked(seconds * 10));

        /// What TIME governs, and (since 2026-12-20) the walk's playback it sets: "simulated time; the unit walks 1 m/s; a turn plays in 1 s".
        public static string TimeGoverns => "simulated time; the unit walks 1 m/s; a turn plays in " + VoxelPace.TurnPlaySeconds.ToString("0.#", C) + " s";

        /// Where a follower's value comes from (its lock says LOCKED or UNLOCKED beside it).
        public static string SourceText(ScaleFollower f) =>
            f.Source == ScaleSource.View ? "follows the view" :
            f.Source == ScaleSource.Launch ? "set at launch (--lane3-travel)" :
            "set by you";

        /// Where a value sits along its bar, 0 to 1. GAME: n of 0 to MaxGameScale. TIME: the length on a log scale from the ladder's first
        /// step to its last. (VISUAL is a moving tape: TapeAt.)
        public static float GameAt(int n) => (float)Math.Max(0, Math.Min(1, n / (double)MaxGameScale));
        public static float TimeAt(long seconds)
        {
            double lo = Math.Log(TimeSteps[0]), hi = Math.Log(TimeSteps[TimeSteps.Length - 1]);
            return (float)Math.Max(0, Math.Min(1, (Math.Log(Math.Max(1, seconds)) - lo) / (hi - lo)));
        }

        // ------------------------------------------------------------------ the VISUAL tape: the wheel between levels

        /// VISUAL's bar is a tape centred on the wheel's position: TapeLevels camera levels across it, a tick at every whole level, the
        /// current camera level's tick lit, and the two places the level switches (VoxelDollyBand: 0.5 + its hysteresis either side of
        /// the current level) marked. One wheel detent moves it a quarter level, so its progress toward the next marker is plain, and it
        /// moves the same way across a switch as anywhere else (the tape never re-centres on the level: no jump).
        public const double TapeLevels = 4.0;
        public static double SwitchUp(int k) => k + 0.5 + VoxelDollyBand.Hysteresis;
        public static double SwitchDown(int k) => k - 0.5 - VoxelDollyBand.Hysteresis;

        /// Where a camera-level position z falls across the tape (0 left edge, 1 right edge) when the tape is centred on `wheel`; outside
        /// 0..1 it is off the tape.
        public static double TapeAt(double z, double wheel) => 0.5 + (z - wheel) / TapeLevels;
    }
}
