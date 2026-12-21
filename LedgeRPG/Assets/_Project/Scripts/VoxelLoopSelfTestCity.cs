using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magi.LedgeRPG
{
    /// LANE 3, the FIRST-CITY slice: the self-test's city mode (see VoxelLoopSelfTest). It plays the smallest path a player would:
    /// the settler starts selected on the open sea at the pole, Found City greyed; End Turn (the HUD's button); point at the nearest
    /// land (the bar previews what a city there gathers), click it (the demo's own order); walk there; Found City; end turns while
    /// the city gathers; Grow once (and see a second action that turn refused); end turns until a settler is affordable and make one;
    /// see Found City refused beside City 1 (too close); point at, walk to and found a second city; one more turn, both gather.
    /// Every input is a queued event of the virtual mouse: a HUD button is clicked where it is drawn, the ground where the target is.
    /// The camera is pointed at each target (VoxelPlanetDemo.SetFocus, as a pan would) before it is aimed at.
    public sealed partial class VoxelLoopSelfTest
    {
        [Serializable] public class CityTurn
        {
            public int turn, tier;
            public long seconds;
            public string stocksBefore, added, expected;
            public bool ok;
        }
        [Serializable] public class CityGame
        {
            public string scaling, target1, hex1, target2, hex2, barAtStart, barAtEnd, infoAtEnd, stateKeyAtEnd;
            public long yield1Preview, yield1, yield2Preview, yield2;
            public int stepsApart, minSpacing;
            public List<CityTurn> turns = new List<CityTurn>();
            public List<string> actions = new List<string>();
        }
        /// One saved frame: what it shows, and the HUD's words at the time.
        [Serializable] public class Frame
        {
            public string name, file, note, barText, infoText, endTurnText;
        }

        private VoxelCityHud _city;
        private CityGame _game;
        private bool _aimed;
        private Vector2 _aimPoint;
        private readonly List<string> _turnProblems = new List<string>();
        private Camera _cam;
        private RenderTexture _target;
        private Texture2D _full;
        private string _captureDir;

        /// Where to try the pointer round a target's projected floor centre: rings 5 px apart out to AimReach, about 5 px between
        /// points on a ring, each ring starting straight up the screen (a taller hex in front hides the lower part of the target's top).
        public const float AimReach = 90f;
        private static readonly Vector2[] AimOffsets = MakeAimOffsets();
        private static Vector2[] MakeAimOffsets()
        {
            var list = new List<Vector2> { Vector2.zero };
            for (float r = 5f; r <= AimReach; r += 5f)
            {
                int n = Mathf.Max(8, Mathf.RoundToInt(2f * Mathf.PI * r / 5f));
                for (int i = 0; i < n; i++)
                {
                    float a = Mathf.PI * 0.5f + 2f * Mathf.PI * i / n;
                    list.Add(new Vector2(Mathf.Round(r * Mathf.Cos(a)), Mathf.Round(r * Mathf.Sin(a))));
                }
            }
            return list.Distinct().ToArray();
        }

        private IEnumerator CityRun()
        {
            var w = _demo.Walker;
            int L = CityYields.TerrainLevel;
            float until = Time.realtimeSinceStartup + 30f;
            while ((VoxelCityHud.Current == null || !VoxelCityHud.Current.Ready) && Time.realtimeSinceStartup < until) yield return null;
            _city = VoxelCityHud.Current;
            bool installed = _city != null && _city.Ready;
            _game = new CityGame { scaling = installed ? _city.Scaling : "none" };
            _report.city = _game;
            Add("C1 the city HUD installed itself from the launch's switch, with one settler and no city",
                installed && _city.Loop.Settlers == 1 && _city.Loop.Sites.Count == 0,
                installed ? $"scaling {_city.Scaling}; settlers {_city.Loop.Settlers}; sites {_city.Loop.Sites.Count}; unit on {w.Position}, turn {w.Turn}" : "no ready VoxelCityHud after 30 s");
            if (!installed) yield break;
            int firstTurn = w.Turn, firstOrders = w.OrdersIssued;
            _game.minSpacing = _city.Loop.MinCitySpacing;
            SetUpFrames();

            yield return Settle();
            Add("C2 the view went by itself to the test's camera level, where the hexes drawn are the ones cities gather from",
                _demo.ZoomLevel == VoxelCityPanel.TestCameraLevel && _demo.DrawnLevel == L && !_demo.Settling,
                $"camera level {_demo.ZoomLevel} (wanted {VoxelCityPanel.TestCameraLevel}); drawn level {_demo.DrawnLevel} (cities gather from {L}); settling {_demo.Settling}");

            yield return Frames(3);
            _game.barAtStart = _city.BarText;
            Add("C3 at the start the settler is selected and Found City is greyed, with the reason: the start is open sea",
                !_city.FoundOpen && _city.FoundWhy.Contains("water") && _city.BarText.StartsWith("SETTLER") && _city.UnitLabelText.StartsWith("Settler"),
                $"Found City open {_city.FoundOpen}, why [{_city.FoundWhy}]; bar [{FirstLine(_city.BarText)}]; unit label [{_city.UnitLabelText}]");
            yield return Capture("city-1-start", "the start: the settler selected on the open sea, Found City greyed with its reason, End Turn bottom right");

            int orders0 = w.OrdersIssued, turn0 = w.Turn;
            yield return ClickAt(_city.FoundScreenRect.center, "the greyed Found City");
            Add("C4 a click on the greyed Found City founds nothing, orders nothing, ends no turn, and says why",
                _city.Loop.Sites.Count == 0 && w.OrdersIssued == orders0 && w.Turn == turn0 && _city.LastAction.StartsWith("Found City: ") && _city.ClosedClicks == 1,
                $"sites {_city.Loop.Sites.Count}; orders {orders0} -> {w.OrdersIssued}; turn {turn0} -> {w.Turn}; message [{_city.LastAction}]; closed clicks {_city.ClosedClicks}");

            yield return EndTurnByButton("C5 End Turn (the button, bottom right) ended exactly one turn on the demo's path and ordered nothing; the next turn is the test scale's tier",
                VoxelLedger.TierAt(VoxelCityPanel.TestCameraLevel));

            // ---- the first landfall
            var land = FindLandfall();
            if (!land.HasValue) { Add("C6 there is land a city may stand on within 4,000 km of the start", false, "none found"); yield break; }
            var expected1 = _city.Source(_demo.Planet, land.Value);
            _game.target1 = land.Value.ToString(); _game.hex1 = expected1.Hex.ToString();
            yield return PointAt(land.Value);
            _game.yield1Preview = _city.PointerYield != null ? _city.PointerYield.PerTurn : -1;
            Add("C6 pointing at the nearest land, the bar previews what a city there would gather (the loop's own check, the HUD's source)",
                _aimed && _city.PointerYield != null && _city.PointerYield.Ok && _city.PointerYield.PerTurn == expected1.PerTurn && _city.PointerYield.Hex == expected1.Hex &&
                _city.BarText.Contains("Pointer (" + expected1.Here),
                $"aimed {_aimed} at ({_aimPoint.x:0}, {_aimPoint.y:0}); target {land.Value} on {expected1.Hex} ({expected1.Here}, {expected1.PerTurn} a turn: {expected1.Breakdown()}); " +
                $"pointer preview {(_city.PointerYield != null ? _city.PointerYield.Hex + " " + _city.PointerYield.PerTurn : "none")}; bar line [{Line(_city.BarText, 2)}]");
            yield return Capture("city-2-preview", "pointing at the nearest land: the bar's Pointer line previews what a city there would gather");
            if (!_aimed) yield break; // no point on the screen picks the target: nothing is clicked
            int orders1 = w.OrdersIssued;
            yield return ClickGround(_aimPoint);
            Add("C7 a click on the ground there gave the unit its order (the demo's own click, not the HUD's)", w.OrdersIssued == orders1 + 1,
                $"orders {orders1} -> {w.OrdersIssued}; the demo says: {_demo.LastMessage}");
            yield return Arrive(4);
            Add("C8 the unit arrived on the landfall's hex", !w.HasOrder && CityHex.Of(w.Position, L) == expected1.Hex,
                $"unit on {w.Position} ({CityHex.Of(w.Position, L)}), order left: {w.HasOrder}");

            yield return Frames(3);
            long here1 = _city.HereYield != null ? _city.HereYield.PerTurn : -1;
            Add("C9 standing there, Found City is open and the bar's Here preview equals what the pointer showed",
                _city.FoundOpen && here1 == expected1.PerTurn && _city.HereYield.Hex == expected1.Hex,
                $"Found City open {_city.FoundOpen} [{_city.FoundWhy}]; here {here1} on {(_city.HereYield != null ? _city.HereYield.Hex.ToString() : "none")}; bar [{Line(_city.BarText, 1)}]");
            var at1 = w.Position; int orders2 = w.OrdersIssued, turn2 = w.Turn;
            yield return ClickAt(_city.FoundScreenRect.center, "Found City (City 1)");
            var c1 = _city.Loop.Sites.Count > 0 ? _city.Loop.Sites[0] : null;
            _game.yield1 = c1 != null ? c1.YieldPerTurn : -1;
            Add("C10 Found City founded City 1 where the unit stands, gathering what the preview said, and spent the settler; the unit did not move",
                c1 != null && c1.IsCity && c1.CityNumber == 1 && c1.YieldPerTurn == expected1.PerTurn && c1.Yield.Hex == expected1.Hex && c1.NamedCell == at1 &&
                _city.Loop.Settlers == 0 && w.Position == at1 && w.OrdersIssued == orders2 && w.Turn == turn2,
                $"{(c1 != null ? c1.ToString() : "no city")}; settlers {_city.Loop.Settlers}; unit {at1} -> {w.Position}; orders {orders2} -> {w.OrdersIssued}; message [{_city.LastAction}]");
            if (c1 == null) yield break;
            yield return Frames(3);
            Add("C11 City 1 has its label on the map and its row, with Grow and Settler greyed (no stock yet)",
                _city.CityLabelOnScreen(0) && _city.CityLabelText(0).StartsWith("City 1") && _city.CityRowText(0).StartsWith("City 1") && !_city.GrowOpen(0) && !_city.SettlerOpen(0),
                $"label [{_city.CityLabelText(0)}] on screen {_city.CityLabelOnScreen(0)}; row [{_city.CityRowText(0).Replace('\n', '|')}]");
            Add("C12 with the settler spent, Found City is greyed: no settler", !_city.FoundOpen && _city.FoundWhy.StartsWith("no settler"), $"why [{_city.FoundWhy}]");
            yield return Capture("city-3-founded", "City 1 founded: its label on the map, its row with Grow and Settler, the turn's news above");

            // ---- turns: Grow once, the second action that turn refused, then a settler as soon as it is affordable
            bool grew = false, settler = false;
            for (int t = 0; t < 12 && !settler; t++)
            {
                yield return EndTurnByButton(null);
                yield return Frames(3);
                if (!grew && _city.GrowOpen(0))
                {
                    long before = c1.Stock, cost = _city.Loop.InvestCost(c1.InvestLevel); int size = c1.InvestLevel;
                    yield return ClickAt(_city.GrowScreenRect(0).center, "City 1 Grow");
                    grew = c1.InvestLevel == size + 1 && c1.Stock == before - cost;
                    Add("C13 Grow (City 1's button) raised its size by one, for its cost", grew, $"size {size} -> {c1.InvestLevel}; stock {before} -> {c1.Stock} (cost {cost}); message [{_city.LastAction}]");
                    yield return Frames(3);
                    long b2 = c1.Stock; int s2 = _city.Loop.Settlers;
                    yield return ClickAt(_city.SettlerScreenRect(0).center, "City 1 Settler, the same turn");
                    Add("C14 Settler in the same turn as Grow is refused (one action a turn), and the HUD says so",
                        c1.Stock == b2 && _city.Loop.Settlers == s2 && _city.LastAction.Contains("one action a turn"),
                        $"stock {b2} -> {c1.Stock}; settlers {s2} -> {_city.Loop.Settlers}; message [{_city.LastAction}]");
                    continue;
                }
                if (grew && _city.SettlerOpen(0))
                {
                    long before = c1.Stock; int s0 = _city.Loop.Settlers;
                    yield return ClickAt(_city.SettlerScreenRect(0).center, "City 1 Settler");
                    settler = _city.Loop.Settlers == s0 + 1 && c1.Stock == before - _city.Loop.SettlerCost;
                    _game.actions.Add($"settler at loop turn {_city.Loop.Turn}: stock {before} -> {c1.Stock}");
                }
            }
            yield return Frames(3);
            Add("C15 City 1 made a settler for its cost once it had the stock, and the settler joined the unit",
                settler && _city.Loop.Settlers == 1 && c1.SettlerCount == 1 && _city.UnitLabelText.StartsWith("Settler"),
                $"settlers {_city.Loop.Settlers}; made by City 1 {c1.SettlerCount}; stock {c1.Stock}; unit label [{_city.UnitLabelText}]; message [{_city.LastAction}]");
            Add("C16 with the new settler beside City 1, Found City is greyed: too close", !_city.FoundOpen && _city.FoundWhy.StartsWith("too close to City 1"),
                $"why [{_city.FoundWhy}]");
            yield return Capture("city-4-settler", "City 1 made a settler: it joins the unit; Found City greyed here (too close to City 1)");
            if (!settler) yield break;

            // ---- the second city
            var second = FindSecondSite(c1.Yield.Hex);
            if (!second.HasValue) { Add("C17 there is a second site 3 to 6 hexes from City 1", false, "none found"); yield break; }
            var expected2 = _city.Source(_demo.Planet, second.Value);
            _game.target2 = second.Value.ToString(); _game.hex2 = expected2.Hex.ToString();
            _game.stepsApart = expected2.Hex.StepsTo(c1.Yield.Hex);
            yield return PointAt(second.Value);
            _game.yield2Preview = _city.PointerYield != null ? _city.PointerYield.PerTurn : -1;
            int orders3 = w.OrdersIssued;
            bool previewed2 = _aimed && _city.PointerYield != null && _city.PointerYield.Ok && _city.PointerYield.PerTurn == expected2.PerTurn && _city.PointerCheck.Ok;
            if (!_aimed)
            {
                Add("C17 the second site: previewed under the pointer, ordered by a ground click, reached, and Found City open there", false,
                    $"no point within {AimReach:0} px of {second.Value}'s place on the screen picks its hex {expected2.Hex}: nothing clicked");
                yield break;
            }
            yield return ClickGround(_aimPoint);
            yield return Arrive(4);
            yield return Frames(3);
            Add("C17 the second site: previewed under the pointer, ordered by a ground click, reached, and Found City open there",
                previewed2 && w.OrdersIssued == orders3 + 1 && !w.HasOrder && CityHex.Of(w.Position, L) == expected2.Hex && _city.FoundOpen,
                $"target {second.Value} on {expected2.Hex} ({expected2.Here}, {expected2.PerTurn} a turn: {expected2.Breakdown()}), {_game.stepsApart} hexes from City 1; aimed {_aimed}; " +
                $"pointer {(_city.PointerYield != null ? _city.PointerYield.PerTurn.ToString() : "none")}; orders {orders3} -> {w.OrdersIssued}; unit on {CityHex.Of(w.Position, L)}; Found City open {_city.FoundOpen} [{_city.FoundWhy}]");
            yield return ClickAt(_city.FoundScreenRect.center, "Found City (City 2)");
            var c2 = _city.Loop.Sites.Count > 1 ? _city.Loop.Sites[1] : null;
            _game.yield2 = c2 != null ? c2.YieldPerTurn : -1;
            Add("C18 City 2 founded at least the spacing from City 1, gathering what its preview said; the settler spent",
                c2 != null && c2.CityNumber == 2 && c2.YieldPerTurn == expected2.PerTurn && c2.Yield.Hex.StepsTo(c1.Yield.Hex) >= _city.Loop.MinCitySpacing && _city.Loop.Settlers == 0,
                $"{(c2 != null ? c2.ToString() : "no second city")}; {_game.stepsApart} hexes apart (at least {_city.Loop.MinCitySpacing}); settlers {_city.Loop.Settlers}; message [{_city.LastAction}]");
            yield return EndTurnByButton(null);
            yield return Frames(4);
            yield return Capture("city-5-two-cities", "two cities, both gathering; their labels on the map");

            // ---- the whole run
            var last = _game.turns.Count > 0 ? _game.turns[_game.turns.Count - 1] : null;
            Add("C19 every turn the cities heard added exactly the scaling's amount times each city's yield and size",
                _turnProblems.Count == 0 && _game.turns.Count >= 4 && last != null && last.added.Split(',').Length == 2,
                _turnProblems.Count == 0 ? $"{_game.turns.Count} turns ended by the button; the last added [{last?.added}] to the two cities" : string.Join("; ", _turnProblems));
            int heard = w.Turn - firstTurn;
            Add("C20 the HUD heard every turn the unit ended, once each, and the cities' clock is the unit's",
                _city.TurnsHeard == heard && _city.TurnsMissed == 0 && _city.ClockMismatches == 0 && _city.Loop.TurnsAdvanced == heard &&
                _city.Loop.AccruedSeconds == w.SimulatedSeconds - _city.UnitSecondsAtStart,
                $"unit turns {firstTurn} -> {w.Turn} ({heard} ended); heard {_city.TurnsHeard}, missed {_city.TurnsMissed}, clock mismatches {_city.ClockMismatches}; " +
                $"cities' clock {_city.Loop.AccruedSeconds} s, the unit's {w.SimulatedSeconds - _city.UnitSecondsAtStart} s");
            Add("C21 the HUD's buttons ordered nothing: the unit's only orders were the two ground clicks, and every End Turn click ended a turn",
                w.OrdersIssued - firstOrders == 2 && _city.EndTurnRefused == 0 && _city.EndTurnClicks == heard,
                $"orders {firstOrders} -> {w.OrdersIssued}; End Turn clicks {_city.EndTurnClicks}, refused {_city.EndTurnRefused}; Found {_city.FoundClicks}, Grow {_city.GrowClicks}, Settler {_city.SettlerClicks}, closed {_city.ClosedClicks}");
            _game.barAtEnd = _city.BarText; _game.infoAtEnd = _city.InfoText; _game.stateKeyAtEnd = _city.Loop.StateKey();
            if (_target != null)
                Add("C22 five frames of the city test were saved", _report.frames.Count == 5 && _report.frames.All(f => !string.IsNullOrEmpty(f.file) && File.Exists(f.file)),
                    string.Join("; ", _report.frames.Select(f => f.name + (string.IsNullOrEmpty(f.file) ? " (no file)" : ""))));
        }

        // ------------------------------------------------------------------ the moves

        /// The HUD's End Turn, clicked where it is drawn. Records what the turn added to each city against the rule's own amount.
        private IEnumerator EndTurnByButton(string check, int expectTier = -1)
        {
            var w = _demo.Walker;
            yield return Settle();
            int turn = w.Turn, tier = w.TurnTier, orders = w.OrdersIssued, clicks = _city.EndTurnClicks;
            long clock = w.SimulatedSeconds;
            var sites = _city.Loop.Sites.ToList();
            var before = sites.Select(s => s.Stock).ToArray();
            var expect = sites.Select(s => _city.Loop.Gathers(s.YieldPerTurn, s.InvestLevel, tier)).ToArray();
            bool open = _city.EndTurnOpen;
            yield return ClickAt(_city.EndTurnScreenRect.center, "End Turn");
            float until = Time.realtimeSinceStartup + TurnWaitSeconds;
            while (w.Turn == turn && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(2);
            var added = sites.Select((s, i) => s.Stock - before[i]).ToArray();
            bool ok = open && w.Turn == turn + 1 && w.OrdersIssued == orders && _city.EndTurnClicks == clicks + 1 &&
                      w.SimulatedSeconds - clock == VoxelLedger.TurnSeconds(tier) && added.SequenceEqual(expect) && (expectTier < 0 || w.TurnTier == expectTier);
            var row = new CityTurn
            {
                turn = turn, tier = tier, seconds = w.SimulatedSeconds - clock, ok = ok,
                stocksBefore = string.Join(",", before), added = string.Join(",", added), expected = string.Join(",", expect),
            };
            _game.turns.Add(row);
            string detail = $"turn {turn} (tier {tier}) -> {w.Turn} (tier {w.TurnTier}); open {open}; clock +{row.seconds} s; orders {orders} -> {w.OrdersIssued}; " +
                            $"added [{row.added}], expected [{row.expected}]; the demo says: {_demo.LastMessage}";
            StepLog("End Turn: " + detail);
            if (check != null) Add(check, ok, detail);
            else if (!ok) _turnProblems.Add(detail);
            yield return Settle(); // an order walks on: its picture plays
        }

        private IEnumerator Arrive(int maxTurns)
        {
            var w = _demo.Walker;
            yield return Settle();
            for (int i = 0; i < maxTurns && w.HasOrder; i++) yield return EndTurnByButton(null);
            yield return Settle();
        }

        /// Points the camera at the cell (as a pan would), then the virtual mouse at the cell's place on the screen, nudging it round
        /// that point until the demo's own pick lands in the cell's hex. _aimed and _aimPoint say how it went.
        private IEnumerator PointAt(VoxelCellId cell)
        {
            _aimed = false;
            var want = CityHex.Of(cell, CityYields.TerrainLevel);
            VoxelPlanet.FloorPoint(cell, out double x, out double y, out double z);
            var world = new OVec(x, y, z);
            _demo.SetFocus(world);
            yield return Settle();
            var cam = _demo.ViewCamera;
            var s = cam.WorldToScreenPoint(_demo.ToUnity(world));
            var centre = new Vector2(s.x, s.y);
            int tries = 0;
            for (int i = 0; i < AimOffsets.Length && !_aimed; i++)
            {
                var at = centre + AimOffsets[i];
                if (s.z <= 0 || !cam.pixelRect.Contains(at) || _city.PointerOnControls(at)) continue;
                tries++;
                QueuePointer(at, false);
                yield return Frames(2);
                var hover = _demo.HoverTarget;
                if (hover.HasValue && CityHex.Of(hover.Value, CityYields.TerrainLevel) == want)
                {
                    yield return Frames(3); // the pointer rests there: the demo plans the route its preview shows
                    hover = _demo.HoverTarget;
                    if (hover.HasValue && CityHex.Of(hover.Value, CityYields.TerrainLevel) == want) { _aimed = true; _aimPoint = at; }
                }
            }
            StepLog($"aimed at {cell} ({want}) after {tries} tries: {(_aimed ? $"at ({_aimPoint.x:0}, {_aimPoint.y:0}), {(_aimPoint - centre).magnitude:0} px from its projected floor centre" : $"NOT FOUND within {AimReach:0} px of ({centre.x:0}, {centre.y:0}), z {s.z:0}")}; hover {_demo.HoverTarget}");
            yield return Frames(3);
        }

        private IEnumerator ClickGround(Vector2 at)
        {
            QueuePointer(at, true); yield return Frames(1);
            QueuePointer(at, false); yield return Frames(3);
            StepLog($"ground click at ({at.x:0}, {at.y:0}): {_demo.LastMessage}");
        }

        private IEnumerator ClickAt(Vector2 at, string what)
        {
            QueuePointer(at, false); yield return Frames(2);
            QueuePointer(at, true); yield return Frames(1);
            QueuePointer(at, false); yield return Frames(3);
            StepLog($"clicked {what} at ({at.x:0}, {at.y:0}): {(_city.LastAction.Length > 0 ? _city.LastAction : "(no message)")}");
            _game.actions.Add(what + ": " + _city.LastAction);
        }

        // ------------------------------------------------------------------ the targets: real hexes, chosen by the HUD's own source

        /// The nearest hex (of the source's level) to the unit (its centre's distance from the unit's own floor point; ties by column,
        /// then row), within 4,000 km, whose own ground is land and on which the HUD's source lets a city stand. Its cell is the level's
        /// hex there, as a pointer at that zoom picks it. The .NET tests choose with the same rule (VoxelCitySliceTests.Landfall).
        private VoxelCellId? FindLandfall()
        {
            var p = _demo.Planet; int L = CityYields.TerrainLevel; double s = VoxelPlanet.CubeEdge(L);
            var home = CityHex.Of(_demo.Walker.Position, L);
            VoxelPlanet.FloorPoint(_demo.Walker.Position, out double hx, out double _, out double hz); // from the unit itself, not its hex's centre
            int n = (int)Math.Ceiling(4000e3 / (2 * s)) + 2;
            var found = new List<(double d, CityHex h)>();
            for (int dc = -n; dc <= n; dc++)
                for (int dr = -n; dr <= n; dr++)
                {
                    var h = new CityHex(L, home.Column + dc, home.Row + dr);
                    h.Centre(out double x, out double z);
                    double d = Math.Sqrt((x - hx) * (x - hx) + (z - hz) * (z - hz));
                    if (d <= 4000e3 && !CityYields.Water(CityYields.BiomeOf(p, h, true))) found.Add((d, h));
                }
            foreach (var f in found.OrderBy(f => f.d).ThenBy(f => f.h.Column).ThenBy(f => f.h.Row))
            {
                var cell = CellOf(f.h);
                if (cell.HasValue && _city.Source(p, cell.Value).Ok) return cell;
            }
            return null;
        }

        /// The best hex 3 to 6 steps from City 1 a city may stand on (the loop's own check, with the settler in hand): the most it
        /// would gather, then the fewest steps, then the grid order.
        private VoxelCellId? FindSecondSite(CityHex first)
        {
            var p = _demo.Planet; int L = CityYields.TerrainLevel;
            var best = new List<(long y, int steps, CityHex h, VoxelCellId cell)>();
            for (int dc = -8; dc <= 8; dc++)
                for (int dr = -8; dr <= 8; dr++)
                {
                    var h = new CityHex(L, first.Column + dc, first.Row + dr);
                    int steps = h.StepsTo(first);
                    if (steps < 3 || steps > 6 || CityYields.Water(CityYields.BiomeOf(p, h, true))) continue;
                    var cell = CellOf(h);
                    if (!cell.HasValue) continue;
                    var check = _city.Loop.CityCheck(cell.Value, _city.Source, out var y);
                    if (check.Ok && y != null && y.Hex == h) best.Add((y.PerTurn, steps, h, cell.Value));
                }
            if (best.Count == 0) return null;
            return best.OrderByDescending(b => b.y).ThenBy(b => b.steps).ThenBy(b => b.h.Column).ThenBy(b => b.h.Row).First().cell;
        }

        private VoxelCellId? CellOf(CityHex h)
        {
            var p = _demo.Planet;
            double s = VoxelPlanet.CubeEdge(h.Level);
            h.Centre(out double x, out double z);
            double ground = p.GroundOver(h.Level, x, z);
            if (double.IsNaN(ground)) return null;
            var cell = p.NearestCellAt(h.Level, x, ground, z, 4 * s);
            return cell.HasValue && CityHex.Of(cell.Value, h.Level) == h ? cell : null;
        }

        // ------------------------------------------------------------------ frames (offscreen, only with a graphics device and a report path)

        private void SetUpFrames()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || string.IsNullOrEmpty(_outPath))
            {
                StepLog("no frames: " + (string.IsNullOrEmpty(_outPath) ? "no report path" : "no graphics device"));
                return;
            }
            string full = Path.GetFullPath(_outPath);
            _captureDir = Path.Combine(Path.GetDirectoryName(full), Path.GetFileNameWithoutExtension(full) + "-captures");
            _cam = _demo.ViewCamera;
            _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            _target.Create();
            _cam.targetTexture = _target;
            _full = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            // an overlay canvas never reaches an offscreen frame: both canvases are drawn by the camera (their planes kept in Update)
            foreach (var c in new[] { _demo.HudCanvas, _city.HudCanvas })
                if (c != null) { c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = _cam; c.planeDistance = 1f; }
            StepLog($"frames: {Width} x {Height} offscreen, into {_captureDir}");
        }

        private IEnumerator Capture(string name, string note)
        {
            var f = new Frame { name = name, note = note, barText = _city.BarText, infoText = _city.InfoText, endTurnText = _city.EndTurnText };
            _report.frames.Add(f);
            if (_target == null) yield break;
            yield return null;
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            Directory.CreateDirectory(_captureDir);
            f.file = Path.Combine(_captureDir, name + ".png");
            File.WriteAllBytes(f.file, _full.EncodeToPNG());
            StepLog("frame " + name + " saved");
        }

        /// The canvases a frame draws sit in front of the camera, at a distance the float scene can hold (VoxelCameraSelfTest's rule); the
        /// city HUD's just in front of the demo's, so it is drawn over it where they meet.
        private void KeepCanvasesInFront()
        {
            if (_demo == null || !_demo.Ready || _cam == null) return;
            var eye = _demo.CameraWorld;
            _demo.Planet.LocalUp(eye.X, eye.Y, eye.Z, out double _, out double _, out double _, out double height);
            double ground = Math.Max(eye.Length - _demo.Planet.BoundingRadius, height);
            float plane = (float)Math.Max(1.0, Math.Min(_cam.transform.position.magnitude * 1e-3, 0.25 * ground));
            if (_demo.HudCanvas != null && _demo.HudCanvas.renderMode == RenderMode.ScreenSpaceCamera) _demo.HudCanvas.planeDistance = plane;
            if (_city != null && _city.HudCanvas != null && _city.HudCanvas.renderMode == RenderMode.ScreenSpaceCamera) _city.HudCanvas.planeDistance = plane * 0.99f;
        }

        private static string FirstLine(string text) => Line(text, 0);
        private static string Line(string text, int i)
        {
            var lines = (text ?? "").Split('\n');
            return i < lines.Length ? lines[i] : "";
        }
    }
}
