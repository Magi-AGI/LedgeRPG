using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Magi.LedgeRPG
{
    /// LANE 3 (narrow 4X loop), the FIRST-CITY slice: the WORDS of the city HUD - every line, button label and greyed-out reason a
    /// player reads - made here in pure C# so the .NET tests assert them with the Editor closed. VoxelCityHud draws what this hands it
    /// and decides nothing a word here does not say.
    ///
    /// FOR A PLAYTEST, NOT CANON: "settler", "city", "stock", "Grow" are the plain names from the owner's own description of the loop,
    /// kept until the 4X entities are named (Q-3 b); the header says so in every state. Nothing here reads a key: the HUD's controls are
    /// clicked, and Enter (the demo's own key) still ends a turn.
    public static class VoxelCityPanel
    {
        public const string Title = "CITY TEST (prototype)";
        public const string Provisional = "PROVISIONAL \u2014 not canon; gathering from terrain for now";
        public const string FoundLabel = "Found City", EndTurnLabel = "End Turn";

        /// PROVISIONAL: the camera level the HUD sets the view to at the start - where the hexes drawn are CityYields.TerrainLevel's and
        /// a turn is tier 6 (6,000 km at 1 m/s: the first land, about 2,300 km out, is one turn away).
        public const int TestCameraLevel = 20;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string N(long v) => v.ToString("#,0", Inv);

        /// A simulated duration in a few characters: "6 s", "10 min", "1.7 h", "6.9 days", "69 days", "1.9 years" (365.2425 days).
        public static string Duration(long seconds)
        {
            if (seconds < 60) return N(seconds) + " s";
            if (seconds < 3600) return (seconds / 60.0).ToString("0.#", Inv) + " min";
            if (seconds < 86400) return (seconds / 3600.0).ToString("0.#", Inv) + " h";
            double d = seconds / 86400.0;
            if (d < 365.2425) return d.ToString(d < 10 ? "0.#" : "#,0", Inv) + " days";
            double y = d / 365.2425;
            return y.ToString(y < 10 ? "0.#" : "#,0", Inv) + " years";
        }

        public static string Header(string scaling) =>
            Title + " \u00b7 " + Provisional + " \u00b7 scaling " + (string.IsNullOrEmpty(scaling) ? "NOT NAMED" : scaling) + " (a placeholder)";

        /// The view and the turn: whether the camera is at the test's scale, and the turn in progress.
        public static string ScaleLine(int cameraLevel, int hexLevel, int turn, int turnTier) =>
            "Turn " + N(turn) + " (tier " + N(turnTier) + ", " + Duration(VoxelLedger.TurnSeconds(turnTier)) + ") \u00b7 " +
            (cameraLevel == TestCameraLevel
                ? "camera level " + N(cameraLevel) + ": the test's scale, " + HexWidth(hexLevel) + " hexes"
                : "camera level " + N(cameraLevel) + " (the test plays at " + N(TestCameraLevel) + "; cities gather from " + HexWidth(hexLevel) + " hexes at any zoom)");

        public static string HexWidth(int level) => VoxelLedger.Metres((long)(2 * VoxelPlanet.CubeEdge(level) * 10));

        /// The unit: a settler while it carries one (it starts with one, and selected: a click on the ground moves it).
        public static string UnitLine(VoxelLoop loop, bool walking)
        {
            int n = loop != null ? loop.Settlers : 0;
            string what = n > 0 ? "SETTLER" + (n > 1 ? "S x" + N(n) : "") : "UNIT (no settler: a city makes one)";
            return what + " \u2014 selected: click the ground to move it" + (walking ? " (walking)" : "");
        }

        /// One preview line for a spot (where = "Here" for the unit's own cell, "Pointer" for the hex under the pointer): what a city
        /// there would gather and from what, or why not. Uses the loop's own CityCheck outcome and yield, so it can never disagree with
        /// what Found City does on the same cell.
        public static string Preview(string where, LoopOutcome check, CityYield y, long thisTurn)
        {
            if (y == null) return where + ": " + check.Note;
            string place = where + " (" + y.Here + ", " + y.Hex + ")";
            if (!y.Ok) return place + ": no city \u2014 " + y.Refusal;
            string worth = "+" + N(y.PerTurn) + " a turn" + (thisTurn != y.PerTurn ? " (+" + N(thisTurn) + " this turn's end, by the scaling)" : "") + ": " + y.Breakdown();
            return check.Ok ? place + ": a city gathers " + worth : place + ": " + worth + " \u2014 but " + check.Note;
        }

        /// Found City's state: open only when the loop's check passes and the unit is standing still.
        public static void FoundButton(LoopOutcome check, bool walking, out bool open, out string why)
        {
            if (walking) { open = false; why = "the unit is walking: wait for it to stop"; return; }
            open = check.Ok;
            why = check.Ok ? "" : check.Note;
        }

        /// "City 1 (grass) \u00b7 size 2 \u00b7 +30 a turn \u00b7 stock 14".
        public static string CityLine(VoxelLoop loop, LoopSite city, int turnTier)
        {
            var sb = new StringBuilder(80);
            sb.Append("City ").Append(N(city.CityNumber));
            if (city.IsCity) sb.Append(" (").Append(city.Yield.Here).Append(')');
            sb.Append(" \u00b7 size ").Append(N(city.InvestLevel))
              .Append(" \u00b7 +").Append(N(loop.Gathers(city.YieldPerTurn, city.InvestLevel, turnTier))).Append(" this turn")
              .Append(" \u00b7 stock ").Append(N(city.Stock));
            if (city.LastActionTurn == loop.Turn) sb.Append(" \u00b7 done this turn (").Append(ActionName(city.LastAction)).Append(')');
            return sb.ToString();
        }

        public static string ActionName(LoopAction a) => a == LoopAction.Invest ? "Grow" : a == LoopAction.Settler ? "Settler" : a.ToString();

        /// The city's two choices for its turn. Each is open exactly when the loop would take it (the tests hold the two together).
        public static void CityButtons(VoxelLoop loop, LoopSite city,
                                       out string growLabel, out bool growOpen, out string growWhy,
                                       out string settlerLabel, out bool settlerOpen, out string settlerWhy)
        {
            long growCost = loop.InvestCost(city.InvestLevel);
            growLabel = "Grow (" + N(growCost) + ")";
            settlerLabel = "Settler (" + N(loop.SettlerCost) + ")";
            if (city.LastActionTurn == loop.Turn)
            {
                growOpen = settlerOpen = false;
                growWhy = settlerWhy = "one action a turn: " + ActionName(city.LastAction) + " already";
                return;
            }
            if (city.InvestLevel >= loop.MaxInvestLevel) { growOpen = false; growWhy = "at the size cap"; }
            else if (city.Stock < growCost) { growOpen = false; growWhy = "needs " + N(growCost) + ", has " + N(city.Stock); }
            else { growOpen = true; growWhy = ""; }
            if (city.Stock < loop.SettlerCost) { settlerOpen = false; settlerWhy = "needs " + N(loop.SettlerCost) + ", has " + N(city.Stock); }
            else { settlerOpen = true; settlerWhy = ""; }
        }

        /// The End Turn button's second line: how long the next turn is, or why the turn cannot end now.
        public static string EndTurnNote(int nextTier, string refusal) =>
            refusal != null ? refusal : "Enter \u00b7 next turn " + Duration(VoxelLedger.TurnSeconds(nextTier));

        /// After a turn ends: what every city added, in city order. Empty before the first city.
        public static string TurnNote(int endedTurn, int endedTier, IReadOnlyList<LoopSite> sites, IReadOnlyList<long> added)
        {
            var sb = new StringBuilder(80);
            sb.Append("Turn ").Append(N(endedTurn)).Append(" ended (").Append(Duration(VoxelLedger.TurnSeconds(endedTier))).Append(')');
            bool any = false;
            for (int i = 0; i < sites.Count && i < added.Count; i++)
            {
                if (!sites[i].IsCity) continue;
                sb.Append(any ? ", " : ": ").Append('+').Append(N(added[i])).Append(" at City ").Append(N(sites[i].CityNumber));
                any = true;
            }
            if (!any) sb.Append(": no city yet");
            return sb.ToString();
        }

        /// The unit's clock against the cities': they agree when the HUD heard every turn exactly once.
        public static string ClockLine(long unitSeconds, long loopSeconds, long unitSecondsAtStart)
        {
            long apart = unitSeconds - unitSecondsAtStart - loopSeconds;
            return apart == 0 ? "" : "CLOCKS APART: the unit's " + N(unitSeconds - unitSecondsAtStart) + " s, the cities' " + N(loopSeconds) + " s";
        }
    }
}
