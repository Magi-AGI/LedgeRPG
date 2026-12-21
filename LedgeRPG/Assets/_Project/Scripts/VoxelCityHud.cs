using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// LANE 3 (narrow 4X loop), the FIRST-CITY slice: the playable city test on the cube planet. FOR A PLAYTEST, NOT CANON.
    ///
    /// OFF BY DEFAULT. It installs itself only when the launch names a placeholder scaling (VoxelLoopPanel.FlagArg RULE, the lane's
    /// registered switch) on the scaled cube planet (VoxelPlanetDemo.FlagArg with VoxelPlanetDemo.ScaledArg). Every other launch:
    /// nothing here exists.
    ///
    /// What it does, all of it from outside the demo (VoxelPlanetDemo.cs is not edited):
    ///   - one VoxelLoop that starts with ONE settler, carried by the demo's one unit, which a click on the ground already moves (the
    ///     unit is the selected one: there is no other);
    ///   - sets the view once, at the start, to VoxelCityPanel.TestCameraLevel (a zoom like the wheel's: VoxelPlanetDemo.SetZoom);
    ///   - a compact End Turn button, bottom right (the demo's own EndTurn - the same call Enter makes - closed in live mode, where
    ///     turns end by themselves); Enter still works;
    ///   - a bottom bar: the unit, what a city would gather where it stands and under the pointer, and the contextual Found City button
    ///     (greyed, with the reason, when it cannot be used);
    ///   - a city panel above it: per city its size, its gain this turn and its stock, and its two choices, Grow and Settler;
    ///   - labels over the unit and each city.
    /// It learns that a turn ended by watching the unit's own turn count once a frame (at most one turn ends a frame) and tells the
    /// loop the tier that turn began at; the unit's clock is checked against it every turn (VoxelCityPanel.ClockLine).
    /// Its controls take the pointer: it adds itself to VoxelPlanetDemo.PointerOverControls, so a click on them orders nothing.
    /// Simplification, stated: a settler a city makes joins the one unit wherever it stands (a second unit on the map needs the demo).
    [DefaultExecutionOrder(200)]
    public sealed class VoxelCityHud : MonoBehaviour
    {
        // ---- layout, canvas units (pixels at the canvas's scale 1), measured from the bottom right corner
        public const float Margin = 8f, Gap = 6f, Pad = 8f;
        public const float EndTurnWidth = 150f, EndTurnHeight = 48f;
        public const float BarWidth = 560f, FoundWidth = 112f, FoundHeight = 32f;
        public const float RowButtonWidth = 92f, RowButtonHeight = 24f;
        public const int MaxCityRows = 6;
        /// Above the Wheel overlay's button row, when the overlay is in the launch (its button and continent strip are 30 px tall).
        public const float OverOverlay = 30f + Gap, OverOverlayPanel = 30f + Gap + WheelSurfaceOverlay.PanelHeight + Gap;

        static readonly Color Back = BrickChunkBootstrap.HudPanelColor;
        static readonly Color OpenColor = new Color(0.04f, 0.46f, 0.52f, 0.95f), ClosedColor = new Color(0.28f, 0.28f, 0.30f, 0.85f);
        static readonly Color EndTurnColor = new Color(0.10f, 0.42f, 0.16f, 0.95f);
        static readonly Color OpenText = Color.white, ClosedText = new Color(0.72f, 0.72f, 0.72f, 1f);

        public static VoxelCityHud Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, VoxelLoopPanel.FlagArg) < 0) return; // every other launch: nothing happens
            if (!VoxelLoopPanel.Asked(args, out string scaling, out LoopYieldRule rule, out string why)) { Debug.LogWarning("[CityHud] " + why); return; }
            if (Array.IndexOf(args, VoxelPlanetDemo.FlagArg) < 0 || Array.IndexOf(args, VoxelPlanetDemo.ScaledArg) < 0)
            {
                Debug.Log("[CityHud] the city test needs the scaled cube planet (" + VoxelPlanetDemo.FlagArg + " " + VoxelPlanetDemo.ScaledArg + "): not installed");
                return;
            }
            var go = new GameObject(nameof(VoxelCityHud));
            DontDestroyOnLoad(go);
            var hud = go.AddComponent<VoxelCityHud>();
            hud.Scaling = scaling;
            hud._rule = rule;
        }

        // ---- what the self-test and a reader can see
        public VoxelLoop Loop { get; private set; }
        public CityYieldSource Source { get; private set; }
        public string Scaling { get; private set; }
        public bool Ready { get; private set; }
        public Canvas HudCanvas => _canvas;
        public long UnitSecondsAtStart { get; private set; }
        public int TurnsHeard { get; private set; }
        public int TurnsMissed { get; private set; }
        public int ClockMismatches { get; private set; }
        public int EndTurnClicks { get; private set; }
        public int EndTurnRefused { get; private set; }
        public int FoundClicks { get; private set; }
        public int GrowClicks { get; private set; }
        public int SettlerClicks { get; private set; }
        public int ClosedClicks { get; private set; }
        public string LastNote { get; private set; } = "";
        public string LastAction { get; private set; } = "";
        public LoopOutcome HereCheck { get; private set; }
        public CityYield HereYield { get; private set; }
        public VoxelCellId? PointerCell { get; private set; }
        public LoopOutcome PointerCheck { get; private set; }
        public CityYield PointerYield { get; private set; }
        public bool EndTurnOpen { get; private set; }
        public bool FoundOpen { get; private set; }
        public string FoundWhy { get; private set; } = "";
        public string BarText => _barText != null ? _barText.text : "";
        public string InfoText => _infoText != null ? _infoText.text : "";
        public string EndTurnText => _endTurn.Label != null ? _endTurn.Label.text + " | " + _endTurnNote.text : "";
        public string UnitLabelText => _unitLabel != null ? _unitLabel.text : "";
        public int Rebuilds { get; private set; }

        private LoopYieldRule _rule;
        private VoxelPlanetDemo _demo;
        private WheelSurfaceOverlay _overlay;
        private int _overlaySearch;
        private Canvas _canvas;
        private Font _font;
        private int _seenTurn, _seenTier, _turnFrame = -1;
        private long _seenClock;
        private readonly List<long> _before = new List<long>(), _added = new List<long>();
        private Func<Vector2, bool> _mine, _previousPointer;

        // ---- the controls
        private sealed class Control
        {
            public RectTransform Rect; public Image Image; public Text Label;
            public float Right, Bottom, Width, Height; public bool Open, Shown;
        }
        private sealed class Row { public Text Text; public Control Grow, Settler; public string GrowWhy = "", SettlerWhy = ""; }
        private Control _endTurn, _found, _bar, _panel;
        private Text _endTurnNote, _barText, _infoText, _unitLabel;
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<Text> _cityLabels = new List<Text>();
        private long _stamp = long.MinValue;
        private VoxelCellId? _hereFor;
        private int _checkStamp = -1, _pointerStamp = -1;

        private void OnDestroy()
        {
            if (_mine != null && VoxelPlanetDemo.PointerOverControls == _mine) VoxelPlanetDemo.PointerOverControls = _previousPointer;
            if (Current == this) Current = null;
        }

        private void LateUpdate()
        {
            if (!Ready) { TryStart(); return; }
            Chain();
            FindOverlay();
            WatchTurns();                 // a turn the demo ended this frame (Enter, or live mode) is heard before any click
            HandleClick();
            WatchTurns();                 // and one this HUD's End Turn just ended
            RefreshChecks();
            long stamp = Stamp();
            if (stamp != _stamp) { _stamp = stamp; Rebuild(); }
            PlaceLabels();
        }

        // ------------------------------------------------------------------ start

        private void TryStart()
        {
            if (_demo == null) _demo = FindAnyObjectByType<VoxelPlanetDemo>();
            if (_demo == null || !_demo.Ready || _demo.Planet == null || _demo.Walker == null) return;
            Loop = new VoxelLoop(_demo.Planet, _rule, 1);
            Source = CityYields.TerrainRing(CityYields.TerrainLevel);
            var w = _demo.Walker;
            _seenTurn = w.Turn; _seenTier = w.TurnTier; _seenClock = w.SimulatedSeconds;
            UnitSecondsAtStart = w.SimulatedSeconds;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Build();
            Current = this;
            Ready = true;
            _demo.SetZoom(VoxelCityPanel.TestCameraLevel); // the test's scale, once; the wheel works as ever afterwards
            LastAction = "The view is set to camera level " + VoxelCityPanel.TestCameraLevel + " for the city test. The settler starts selected.";
            Debug.Log("[CityHud] started: scaling " + Scaling + ", one settler on " + w.Position + ", turn " + w.Turn + " tier " + w.TurnTier +
                      "; gathering from " + VoxelCityPanel.HexWidth(CityYields.TerrainLevel) + " hexes; view set to camera level " + VoxelCityPanel.TestCameraLevel);
            Chain();
        }

        /// The demo asks this before it picks or orders: a pointer over this HUD's panels and buttons is the HUD's. Kept in the chain
        /// even when another control (the Wheel overlay) sets the hook after this HUD started.
        private void Chain()
        {
            if (_mine == null) _mine = PointerOnThisOrBefore;
            var current = VoxelPlanetDemo.PointerOverControls;
            if (current == _mine) return;
            _previousPointer = current;
            VoxelPlanetDemo.PointerOverControls = _mine;
        }

        private bool PointerOnThisOrBefore(Vector2 screen) => PointerOnControls(screen) || (_previousPointer != null && _previousPointer(screen));

        public bool PointerOnControls(Vector2 screen)
        {
            if (!Ready || _canvas == null || !_canvas.enabled) return false;
            if (ScreenRect(_endTurn).Contains(screen) || ScreenRect(_bar).Contains(screen)) return true;
            return _panel.Shown && ScreenRect(_panel).Contains(screen);
        }

        private void FindOverlay()
        {
            if (_overlay != null || _overlaySearch++ % 60 != 0) return;
            _overlay = FindAnyObjectByType<WheelSurfaceOverlay>();
        }

        // ------------------------------------------------------------------ turns

        private void WatchTurns()
        {
            var w = _demo.Walker;
            if (w.Turn == _seenTurn) { _seenTier = w.TurnTier; return; }
            if (w.Turn != _seenTurn + 1)
            {
                TurnsMissed += w.Turn - _seenTurn - 1;
                Debug.LogWarning($"[CityHud] turns {_seenTurn} to {w.Turn - 1} ended unheard (more than one in a frame): the cities did not gather for them");
            }
            else
            {
                int ended = _seenTurn, tier = _seenTier;
                long seconds = w.SimulatedSeconds - _seenClock;
                if (seconds != VoxelLedger.TurnSeconds(tier))
                {
                    ClockMismatches++;
                    Debug.LogWarning($"[CityHud] turn {ended}: the unit's clock added {seconds} s, a tier-{tier} turn is {VoxelLedger.TurnSeconds(tier)} s");
                }
                _before.Clear();
                for (int i = 0; i < Loop.Sites.Count; i++) _before.Add(Loop.Sites[i].Stock);
                Loop.AdvanceTurn(tier);
                _added.Clear();
                for (int i = 0; i < Loop.Sites.Count; i++) _added.Add(Loop.Sites[i].Stock - _before[i]);
                TurnsHeard++;
                LastNote = VoxelCityPanel.TurnNote(ended, tier, Loop.Sites, _added);
                Debug.Log("[CityHud] " + LastNote + " | " + Loop.StateKey());
            }
            _seenTurn = w.Turn; _seenTier = w.TurnTier; _seenClock = w.SimulatedSeconds;
            _turnFrame = Time.frameCount;
        }

        // ------------------------------------------------------------------ clicks

        private void HandleClick()
        {
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame || _canvas == null || !_canvas.enabled) return;
            Vector2 p = mouse.position.ReadValue();
            if (ScreenRect(_endTurn).Contains(p)) { ClickEndTurn(); return; }
            if (ScreenRect(_found).Contains(p)) { ClickFound(); return; }
            for (int i = 0; i < _rows.Count && i < Loop.Sites.Count; i++)
            {
                var row = _rows[i];
                if (!row.Grow.Shown) continue;
                if (ScreenRect(row.Grow).Contains(p)) { ClickCity(i, grow: true); return; }
                if (ScreenRect(row.Settler).Contains(p)) { ClickCity(i, grow: false); return; }
            }
        }

        private void ClickEndTurn()
        {
            string refusal = EndTurnRefusal();
            if (refusal != null) { EndTurnRefused++; ClosedClicks++; LastAction = "End Turn: " + refusal; return; }
            EndTurnClicks++;
            int before = _demo.Walker.Turn;
            _demo.EndTurn(false);                               // exactly what Enter does
            if (_demo.Walker.Turn == before) { EndTurnRefused++; LastAction = "End Turn refused: " + _demo.LastMessage; }
            else LastAction = "";
        }

        /// Why End Turn cannot be used now, or null. The demo refuses the first two itself; live mode ends its own turns, and a turn
        /// already ended this frame keeps the demo's one-a-frame rule.
        public string EndTurnRefusal()
        {
            if (_demo.Settling) return "the view is still settling";
            if (!_demo.OrdersAllowed) return "zoom in to camera level " + _demo.OrderCap + " or closer to end a turn";
            if (_demo.Mode == MoveMode.Live) return "live mode ends turns by itself (L: turn-based)";
            if (_turnFrame == Time.frameCount) return "a turn just ended";
            return null;
        }

        private void ClickFound()
        {
            FoundClicks++;
            if (!FoundOpen) { ClosedClicks++; LastAction = "Found City: " + FoundWhy; return; }
            var outcome = Loop.FoundCity(_demo.Walker.Position, Source, out LoopSite city);
            LastAction = outcome.Ok ? outcome.Note : "Found City refused: " + outcome.Note;
            Debug.Log("[CityHud] Found City on " + _demo.Walker.Position + ": " + outcome + " | " + Loop.StateKey());
            _checkStamp = -1; _pointerStamp = -1;
        }

        private void ClickCity(int i, bool grow)
        {
            var city = Loop.Sites[i];
            var row = _rows[i];
            if (grow) GrowClicks++; else SettlerClicks++;
            bool open = grow ? row.Grow.Open : row.Settler.Open;
            if (!open) { ClosedClicks++; LastAction = "City " + city.CityNumber + " " + (grow ? "Grow: " + row.GrowWhy : "Settler: " + row.SettlerWhy); return; }
            var outcome = grow ? Loop.Invest(city) : Loop.MakeSettler(city);
            LastAction = "City " + city.CityNumber + ": " + (outcome.Ok ? (grow ? "grew to size " + city.InvestLevel + " for " + outcome.Amount : "made a settler for " + outcome.Amount + "; it joins the unit")
                                                                       : "refused, " + outcome.Note);
            Debug.Log("[CityHud] City " + city.CityNumber + " " + (grow ? "Grow" : "Settler") + ": " + outcome + " | " + Loop.StateKey());
            _checkStamp = -1; _pointerStamp = -1;
        }

        // ------------------------------------------------------------------ the checks behind the previews (the loop's own CityCheck)

        private void RefreshChecks()
        {
            int stamp = Loop.Settlers * 1000003 + Loop.Sites.Count;
            var at = _demo.Walker.Position;
            if (_hereFor != at || stamp != _checkStamp)
            {
                HereCheck = Loop.CityCheck(at, Source, out var y);
                HereYield = y;
                _hereFor = at; _checkStamp = stamp;
            }
            var pc = _demo.HoverTarget ?? _demo.HoverHex;
            if (pc != PointerCell || stamp != _pointerStamp)
            {
                PointerCell = pc; _pointerStamp = stamp;
                if (pc.HasValue) { PointerCheck = Loop.CityCheck(pc.Value, Source, out var py); PointerYield = py; }
                else { PointerCheck = default; PointerYield = null; }
            }
            FoundOpen = false;
            VoxelCityPanel.FoundButton(HereCheck, _demo.Animating, out bool open, out string why);
            FoundOpen = open; FoundWhy = why;
            EndTurnOpen = EndTurnRefusal() == null;
        }

        // ------------------------------------------------------------------ words and layout, rebuilt only when what they show changed

        private long Stamp()
        {
            var w = _demo.Walker;
            unchecked
            {
                long h = 17;
                void Mix(long v) { h = h * 1000003 + v; }
                Mix(w.Turn); Mix(w.TurnTier); Mix(_demo.ZoomLevel); Mix(_demo.Settling ? 1 : 0); Mix(_demo.Animating ? 1 : 0); Mix((int)_demo.Mode);
                Mix(_demo.OrdersAllowed ? 1 : 0); Mix(EndTurnOpen ? 1 : 0); Mix(FoundOpen ? 1 : 0); Mix(Loop.Settlers); Mix(Loop.Sites.Count);
                Mix(Loop.Turn); Mix(w.Position.GetHashCode()); Mix(PointerCell.HasValue ? PointerCell.Value.GetHashCode() : 0);
                Mix(LastNote.GetHashCode()); Mix(LastAction.GetHashCode()); Mix(w.SimulatedSeconds);
                Mix(_overlay != null ? (_overlay.On ? 2 : 1) : 0); Mix(_canvas.pixelRect.width.GetHashCode()); Mix(_canvas.pixelRect.height.GetHashCode());
                for (int i = 0; i < Loop.Sites.Count; i++)
                {
                    var s = Loop.Sites[i];
                    Mix(s.Stock); Mix(s.InvestLevel); Mix(s.LastActionTurn); Mix((int)s.LastAction);
                }
                return h;
            }
        }

        private void Rebuild()
        {
            Rebuilds++;
            var w = _demo.Walker;
            float baseY = Margin + (_overlay == null ? 0f : _overlay.On ? OverOverlayPanel : OverOverlay);
            float right = Margin + EndTurnWidth + Margin;

            // End Turn, bottom right
            string refusal = EndTurnRefusal();
            _endTurn.Open = refusal == null;
            _endTurnNote.text = VoxelCityPanel.EndTurnNote(VoxelLedger.TierAt(Math.Min(_demo.ZoomLevel, _demo.OrderCap)), refusal);
            Place(_endTurn, Margin, baseY, EndTurnWidth, EndTurnHeight);
            Paint(_endTurn, _endTurn.Open ? EndTurnColor : ClosedColor);

            // the bottom bar: the unit, the two previews, Found City
            long hereThisTurn = HereYield != null && HereYield.Ok ? Loop.Gathers(HereYield.PerTurn, 1, w.TurnTier) : 0;
            long ptrThisTurn = PointerYield != null && PointerYield.Ok ? Loop.Gathers(PointerYield.PerTurn, 1, w.TurnTier) : 0;
            string bar = VoxelCityPanel.UnitLine(Loop, _demo.Animating) + "\n" +
                         VoxelCityPanel.Preview("Here", HereCheck, HereYield, hereThisTurn) + "\n" +
                         (PointerCell.HasValue ? VoxelCityPanel.Preview("Pointer", PointerCheck, PointerYield, ptrThisTurn) : "Pointer: point at the ground to see what a city there would gather");
            if (!FoundOpen) bar += "\nFound City: " + FoundWhy;
            _barText.text = bar;
            float textWidth = BarWidth - FoundWidth - 3 * Pad;
            float barHeight = Mathf.Max(FoundHeight + 2 * Pad, Measure(_barText, textWidth) + 2 * Pad);
            Place(_bar, right, baseY, BarWidth, barHeight);
            PlaceText(_barText, right + FoundWidth + 2 * Pad, baseY + Pad, textWidth, barHeight - 2 * Pad);
            _found.Open = FoundOpen;
            Place(_found, right + Pad, baseY + (barHeight - FoundHeight) * 0.5f, FoundWidth, FoundHeight);
            Paint(_found, _found.Open ? OpenColor : ClosedColor);

            // the city panel: rows (City 1 on top), and the header and the turn's news above them
            float y = baseY + barHeight + Gap + Pad;
            int shown = Math.Min(Loop.Sites.Count, MaxCityRows);
            while (_rows.Count < shown) _rows.Add(MakeRow());
            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                var row = _rows[i];
                bool on = i < shown;
                row.Text.gameObject.SetActive(on);
                row.Grow.Shown = row.Settler.Shown = on;
                row.Grow.Rect.gameObject.SetActive(on); row.Settler.Rect.gameObject.SetActive(on);
                if (!on) continue;
                var city = Loop.Sites[i];
                VoxelCityPanel.CityButtons(Loop, city, out string gl, out bool go, out string gw, out string sl, out bool so, out string sw);
                row.Grow.Label.text = gl; row.Grow.Open = go; row.GrowWhy = gw;
                row.Settler.Label.text = sl; row.Settler.Open = so; row.SettlerWhy = sw;
                row.Text.text = VoxelCityPanel.CityLine(Loop, city, w.TurnTier) + (go || so ? "" : "\n   " + (gw == sw ? gw : "Grow: " + gw + "; Settler: " + sw));
                float rowText = BarWidth - 2 * RowButtonWidth - 4 * Pad;
                float h = Mathf.Max(RowButtonHeight + 4f, Measure(row.Text, rowText) + 4f);
                PlaceText(row.Text, right + 2 * RowButtonWidth + 3 * Pad, y, rowText, h);
                Place(row.Settler, right + Pad, y + (h - RowButtonHeight) * 0.5f, RowButtonWidth, RowButtonHeight);
                Place(row.Grow, right + RowButtonWidth + 2 * Pad, y + (h - RowButtonHeight) * 0.5f, RowButtonWidth, RowButtonHeight);
                Paint(row.Grow, go ? OpenColor : ClosedColor);
                Paint(row.Settler, so ? OpenColor : ClosedColor);
                y += h + 2f;
            }
            string info = VoxelCityPanel.Header(Scaling) + "\n" +
                          VoxelCityPanel.ScaleLine(_demo.ZoomLevel, CityYields.TerrainLevel, w.Turn, w.TurnTier) + "\n" +
                          (Loop.Sites.Count == 0 ? "No city yet: move the settler to land and press Found City." : "Cities " + Loop.Sites.Count + (Loop.Sites.Count > shown ? " (the first " + shown + " listed)" : "") + ":");
            if (LastNote.Length > 0) info = LastNote + "\n" + info;
            if (LastAction.Length > 0) info = LastAction + "\n" + info;
            string clocks = VoxelCityPanel.ClockLine(w.SimulatedSeconds, Loop.AccruedSeconds, UnitSecondsAtStart);
            if (clocks.Length > 0) info = clocks + "\n" + info;
            _infoText.text = info;
            float infoHeight = Measure(_infoText, BarWidth - 2 * Pad);
            PlaceText(_infoText, right + Pad, y + 2f, BarWidth - 2 * Pad, infoHeight);
            float top = y + 2f + infoHeight + Pad;
            Place(_panel, right, baseY + barHeight + Gap, BarWidth, top - (baseY + barHeight + Gap));
            _panel.Shown = true;

            // labels over the unit and the cities (their positions follow the camera every frame)
            _unitLabel.text = Loop.Settlers > 0 ? (Loop.Settlers > 1 ? "Settlers x" + Loop.Settlers : "Settler") + " (selected)" : "Unit (selected)";
            while (_cityLabels.Count < Loop.Sites.Count) _cityLabels.Add(MakeLabel("City label", new Color(1f, 0.86f, 0.35f)));
            for (int i = 0; i < Loop.Sites.Count; i++)
            {
                var c = Loop.Sites[i];
                _cityLabels[i].text = "City " + c.CityNumber + " \u00b7 size " + c.InvestLevel + " \u00b7 +" + VoxelCityPanel.N(Loop.Gathers(c.YieldPerTurn, c.InvestLevel, w.TurnTier));
            }
        }

        private void PlaceLabels()
        {
            var cam = _demo.ViewCamera;
            if (cam == null) return;
            float sf = _canvas.scaleFactor > 0 ? _canvas.scaleFactor : 1f;
            Put(_unitLabel, cam, _demo.ToUnity(_demo.UnitPoint), sf, 22f);
            for (int i = 0; i < _cityLabels.Count; i++)
            {
                if (i >= Loop.Sites.Count) { _cityLabels[i].gameObject.SetActive(false); continue; }
                VoxelPlanet.FloorPoint(Loop.Sites[i].NamedCell, out double x, out double y, out double z);
                Put(_cityLabels[i], cam, _demo.ToUnity(new OVec(x, y, z)), sf, 4f);
            }
        }

        private void Put(Text label, Camera cam, Vector3 world, float sf, float lift)
        {
            var s = cam.WorldToScreenPoint(world);
            var pr = cam.pixelRect;
            bool on = s.z > 0 && pr.Contains(new Vector2(s.x, s.y));
            if (label.gameObject.activeSelf != on) label.gameObject.SetActive(on);
            if (!on) return;
            ((RectTransform)label.transform).anchoredPosition = new Vector2((s.x - pr.xMin) / sf, (s.y - pr.yMin) / sf + lift);
        }

        // ------------------------------------------------------------------ the screen rectangles the clicks and the demo's hook test

        /// A control's rectangle in screen pixels: the canvas's own pixel rectangle (the screen, or the camera's when a camera draws the
        /// canvas) and its scale, from its bottom right corner (the Wheel overlay's rule).
        private Rect ScreenRect(Control c)
        {
            if (c == null || !c.Shown) return Rect.zero;
            var pr = _canvas != null ? _canvas.pixelRect : new Rect(0, 0, Screen.width, Screen.height);
            float sf = _canvas != null ? _canvas.scaleFactor : 1f;
            return new Rect(pr.xMax - (c.Right + c.Width) * sf, pr.yMin + c.Bottom * sf, c.Width * sf, c.Height * sf);
        }

        public Rect EndTurnScreenRect => ScreenRect(_endTurn);
        public Rect FoundScreenRect => ScreenRect(_found);
        public Rect BarScreenRect => ScreenRect(_bar);
        public Rect PanelScreenRect => ScreenRect(_panel);
        public Rect GrowScreenRect(int i) => i < _rows.Count ? ScreenRect(_rows[i].Grow) : Rect.zero;
        public Rect SettlerScreenRect(int i) => i < _rows.Count ? ScreenRect(_rows[i].Settler) : Rect.zero;
        public bool GrowOpen(int i) => i < _rows.Count && _rows[i].Grow.Shown && _rows[i].Grow.Open;
        public bool SettlerOpen(int i) => i < _rows.Count && _rows[i].Settler.Shown && _rows[i].Settler.Open;
        public string CityRowText(int i) => i < _rows.Count && _rows[i].Text.gameObject.activeSelf ? _rows[i].Text.text : "";
        public string CityLabelText(int i) => i < _cityLabels.Count ? _cityLabels[i].text : "";
        public bool CityLabelOnScreen(int i) => i < _cityLabels.Count && _cityLabels[i].gameObject.activeSelf;

        // ------------------------------------------------------------------ building (the demo's style: translucent boxes, white text)

        private void Build()
        {
            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 6; // above the demo's canvas (0) and the Wheel overlay's (5)
            gameObject.AddComponent<CanvasScaler>();
            _panel = MakeBox("City panel", Back);
            _bar = MakeBox("Unit bar", Back);
            _barText = MakeText("Unit bar text", 13, TextAnchor.UpperLeft, Color.white);
            _infoText = MakeText("City panel text", 13, TextAnchor.LowerLeft, Color.white);
            _found = MakeButton("Found City button", VoxelCityPanel.FoundLabel, 15);
            _endTurn = MakeButton("End Turn button", VoxelCityPanel.EndTurnLabel, 18);
            _endTurn.Label.alignment = TextAnchor.UpperCenter;
            var lr = (RectTransform)_endTurn.Label.transform;
            lr.offsetMin = new Vector2(4f, 4f); lr.offsetMax = new Vector2(-4f, -5f);
            _endTurnNote = MakeText("End Turn note", 11, TextAnchor.LowerCenter, new Color(0.92f, 0.96f, 0.92f));
            _endTurnNote.transform.SetParent(_endTurn.Rect, false);
            var nr = (RectTransform)_endTurnNote.transform;
            nr.anchorMin = Vector2.zero; nr.anchorMax = Vector2.one; nr.pivot = new Vector2(0.5f, 0.5f);
            nr.offsetMin = new Vector2(3f, 4f); nr.offsetMax = new Vector2(-3f, -4f);
            _unitLabel = MakeLabel("Unit label", Color.white);
            _bar.Shown = _found.Shown = _endTurn.Shown = true;
        }

        private Row MakeRow() => new Row
        {
            Text = MakeText("City row", 13, TextAnchor.MiddleLeft, Color.white),
            Grow = MakeButton("Grow button", "Grow", 13),
            Settler = MakeButton("Settler button", "Settler", 13),
        };

        private Control MakeBox(string name, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0f);
            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return new Control { Rect = rt, Image = image };
        }

        private Control MakeButton(string name, string label, int size)
        {
            var c = MakeBox(name, OpenColor);
            var t = MakeText(name + " label", size, TextAnchor.MiddleCenter, OpenText);
            t.transform.SetParent(c.Rect, false);
            var tr = (RectTransform)t.transform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one; tr.pivot = new Vector2(0.5f, 0.5f);
            tr.offsetMin = new Vector2(2f, 1f); tr.offsetMax = new Vector2(-2f, -1f);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.text = label;
            c.Label = t;
            return c;
        }

        private Text MakeText(string name, int size, TextAnchor anchor, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0f);
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.fontSize = size;
            t.color = color;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(1, -1);
            return t;
        }

        private Text MakeLabel(string name, Color color)
        {
            var t = MakeText(name, 14, TextAnchor.LowerCenter, color);
            var rt = (RectTransform)t.transform;
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(260f, 22f);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            var outline = t.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.9f);
            outline.effectDistance = new Vector2(1, -1);
            t.gameObject.SetActive(false);
            return t;
        }

        private static void Place(Control c, float right, float bottom, float width, float height)
        {
            c.Right = right; c.Bottom = bottom; c.Width = width; c.Height = height;
            c.Rect.anchoredPosition = new Vector2(-right, bottom);
            c.Rect.sizeDelta = new Vector2(width, height);
        }

        private static void PlaceText(Text t, float right, float bottom, float width, float height)
        {
            var rt = (RectTransform)t.transform;
            rt.anchoredPosition = new Vector2(-right, bottom);
            rt.sizeDelta = new Vector2(width, height);
        }

        /// The text's height when wrapped at `width`: its box gets the width first (a Text wraps at its own box's width).
        private static float Measure(Text t, float width)
        {
            var rt = (RectTransform)t.transform;
            rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);
            return t.preferredHeight;
        }

        private static void Paint(Control c, Color color)
        {
            c.Image.color = color;
            if (c.Label != null) c.Label.color = c.Open ? OpenText : ClosedText;
        }
    }
}
