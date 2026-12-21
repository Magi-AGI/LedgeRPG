using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// LANE 3: the scale bars. A bottom-left panel with three indicator bars - VISUAL, GAME and TIME - and their buttons (VoxelScales.cs has
    /// the rules and the owner's words). PROVISIONAL, for a playtest; not canon.
    ///
    /// OFF BY DEFAULT. It installs itself only when the launch has --lane3-scales on the scaled cube planet (VoxelPlanetDemo.FlagArg with
    /// VoxelPlanetDemo.ScaledArg). Every other launch: nothing here exists, and the demo's one hook (TravelTimeFollowsView) keeps its
    /// default.
    ///
    /// With it on:
    ///   - the unit travels by distance (VoxelWalker.UseTravelSeconds, as --lane3-travel does): every turn lasts the TIME scale's seconds at
    ///     1 m/s, and a turn can end partway along a hex. The turn IN PROGRESS follows TIME too, both ways (VoxelWalker.RetimeTurnInProgress:
    ///     never shorter than what the unit has walked in it), so the movement a turn allows is always the TIME shown, not the one the turn
    ///     began with (the owner, 2026-12-20). While TIME is locked, the length is the view's (6 x 10^n s, as the ledger has it), so a
    ///     fresh start's turns are as long as before;
    ///   - GAME is a power of ten, shown and set here only: nothing in the game reads it yet, and it never touches the hexes;
    ///   - a walk's picture plays at its own turn's pace (VoxelPace.MetresPerWallSecondOfTurn, approved 2026-12-20): a full turn in
    ///     about TurnPlaySeconds whatever its length or the zoom; a picture already playing keeps the pace it started with;
    ///   - VISUAL: the wheel, as ever, and the only thing that sets the hexes (drawn and ordered); its - and + zoom one camera level in
    ///     and out (VoxelPlanetDemo.SetZoom, as the city HUD uses). Its bar is a tape that moves a quarter level a wheel detent, so the
    ///     approach to the next camera level, and the way back, show before the level switches.
    /// The panel takes the pointer: it adds itself to VoxelPlanetDemo.PointerOverControls, so a click, a right-click or a hover on it is
    /// never the map's. It reads and applies in Update at execution order 50, before the demo's (100): a click here changes the scales
    /// before the demo's frame reads them. It applies again in LateUpdate, after a wheel detent the demo took this frame.
    [DefaultExecutionOrder(50)]
    public sealed class VoxelScaleBar : MonoBehaviour
    {
        public const string FlagArg = "--lane3-scales";
        private const string LogPrefix = "[ScaleBar] ";

        // ---- layout, canvas units (pixels at the canvas's scale 1), from the panel's top left
        public const float ColumnWidth = 240f, ColumnGap = 8f, Pad = 10f, PanelHeight = 158f, Margin = 8f, Gap = 6f;
        public const float PanelWidth = Pad * 2 + ColumnWidth * 3 + ColumnGap * 2;
        public const float LockWidth = 118f, RowHeight = 22f, StepWidth = 26f, StepHeight = 20f;

        static readonly Color Back = new Color(0f, 0f, 0f, 0.62f);
        static readonly Color LockedColor = new Color(0.04f, 0.42f, 0.48f, 0.98f), UnlockedColor = new Color(0.86f, 0.55f, 0.10f, 0.98f);
        static readonly Color SourceTag = new Color(0.30f, 0.30f, 0.34f, 0.95f), StepColor = new Color(0.22f, 0.24f, 0.28f, 0.98f);
        static readonly Color Track = new Color(0.16f, 0.16f, 0.18f, 1f), Tick = new Color(1f, 1f, 1f, 0.95f);
        static readonly Color[] Fill = { new Color(0.40f, 0.68f, 1f, 1f), new Color(0.38f, 0.86f, 0.46f, 1f), new Color(1f, 0.70f, 0.30f, 1f) };
        static readonly Color NotchColor = new Color(0f, 0f, 0f, 0.55f), TapeTick = new Color(1f, 1f, 1f, 0.55f), TapeLit = new Color(1f, 0.92f, 0.30f, 1f);
        static readonly Color SwitchMark = new Color(1f, 0.55f, 0.15f, 1f), Needle = new Color(0.40f, 0.85f, 1f, 1f), Glide = new Color(1f, 1f, 1f, 0.9f);
        const int TapeTicks = 7;

        public static VoxelScaleBar Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return; // every other launch: nothing happens
            if (Array.IndexOf(args, VoxelPlanetDemo.FlagArg) < 0 || Array.IndexOf(args, VoxelPlanetDemo.ScaledArg) < 0)
            {
                Debug.Log(LogPrefix + "the scale bars need the scaled cube planet (" + VoxelPlanetDemo.FlagArg + " " + VoxelPlanetDemo.ScaledArg + "): not installed");
                return;
            }
            var go = new GameObject(nameof(VoxelScaleBar));
            DontDestroyOnLoad(go);
            var bar = go.AddComponent<VoxelScaleBar>();
            bar._launchSeconds = Array.IndexOf(args, VoxelTravelSwitch.FlagArg) >= 0 ? VoxelTravelSwitch.Asked(args, out _) : 0;
        }

        // ---- what the self-test and a reader can see
        public VoxelScales Scales { get; private set; }
        public bool Ready { get; private set; }
        public Canvas PanelCanvas => _canvas;
        public RectTransform PanelRect => _panel;
        public int Clicks { get; private set; }
        public string LastChange { get; private set; } = "";
        /// Left presses this panel saw (on it or not), and why the last one it saw was not a button's (empty: it was).
        public int PressesSeen { get; private set; }
        public string LastMiss { get; private set; } = "";
        public string Shown => _column == null ? "" : string.Join(" | ", Array.ConvertAll(_column, c => c.Title.text + ": " + c.Lock.Label.text + " / " + c.Value.text + " / " + c.Source.text + " / " + c.Note.text));

        // ---- VISUAL's tape as last drawn (the self-test reads these): the wheel position at its needle, the lit level, the two switch
        //      marks, and every tick on it as "level@position" (0 the left edge, 1 the right)
        public double TapeWheel { get; private set; }
        public double TapeGlide { get; private set; }
        public int TapeLevel { get; private set; }
        public double TapeSwitchUp { get; private set; }
        public double TapeSwitchDown { get; private set; }
        public string TapeTicksShown { get; private set; } = "";
        public int Refreshes { get; private set; }

        /// The buttons by name: "visual-", "visual+", "game-lock", "game-", "game+", "time-lock", "time-", "time+".
        public IEnumerable<string> ButtonNames { get { foreach (var b in _buttons) yield return b.Name; } }
        /// A button's centre on the screen (what the self-test clicks).
        public Vector2 ButtonCentre(string name)
        {
            foreach (var b in _buttons) if (b.Name == name) return ButtonScreenRect(b).center;
            throw new ArgumentException("no button " + name);
        }

        /// The panel on the screen, in pixels from the bottom left: the canvas's own pixel rect and scale and this panel's layout (the city
        /// HUD's way), so the pointer test needs no camera or world transform and holds whatever the canvas's mode.
        public Rect PanelScreenRect
        {
            get
            {
                var pr = _canvas != null ? _canvas.pixelRect : new Rect(0, 0, Screen.width, Screen.height);
                float sf = _canvas != null && _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
                float bottom = _panel.anchoredPosition.y - PanelHeight; // the panel is pinned by its top left, that far above the bottom
                return new Rect(pr.xMin + _panel.anchoredPosition.x * sf, pr.yMin + bottom * sf, PanelWidth * sf, PanelHeight * sf);
            }
        }

        private Rect ButtonScreenRect(Button b)
        {
            var panel = PanelScreenRect;
            float sf = _canvas != null && _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
            return new Rect(panel.xMin + b.X * sf, panel.yMax - (b.Top + b.H) * sf, b.W * sf, b.H * sf);
        }

        private long _launchSeconds;
        private VoxelPlanetDemo _demo;
        private Canvas _canvas;
        private RectTransform _panel;
        private Font _font;
        private Func<Vector2, bool> _mine, _previousPointer;
        private long _stamp = long.MinValue;

        private sealed class Button { public string Name; public RectTransform Rect; public Image Image; public Text Label; public Image[] Icon; public float X, Top, W, H; }
        private sealed class Column { public Text Title, Value, Source, Note; public Button Lock, Minus, Plus; public RectTransform FillBar, ViewTick; }
        // VISUAL's tape: its ticks and their labels (a pool, placed each refresh), the switch marks, the needle and the camera's glide dot
        private readonly List<RectTransform> _tapeTicks = new List<RectTransform>();
        private readonly List<Text> _tapeLabels = new List<Text>();
        private RectTransform _tape, _switchUp, _switchDown, _needle, _glide;
        private Column[] _column;
        private readonly List<Button> _buttons = new List<Button>();

        private void OnDestroy()
        {
            if (_mine != null && VoxelPlanetDemo.PointerOverControls == _mine) VoxelPlanetDemo.PointerOverControls = _previousPointer;
            if (_demo != null) { _demo.TravelTimeFollowsView = false; _demo.PlaybackFromTurnLength = false; }
            if (Current == this) Current = null;
        }

        private void Update()
        {
            if (!Ready) { TryStart(); if (!Ready) return; }
            Chain();
            HandleClick();
            Apply();
        }

        private void LateUpdate()
        {
            if (!Ready) return;
            Apply();
            Refresh();
        }

        // ------------------------------------------------------------------ start

        private void TryStart()
        {
            if (_demo == null) _demo = FindAnyObjectByType<VoxelPlanetDemo>();
            if (_demo == null || !_demo.Ready || _demo.Planet == null || _demo.Walker == null) return;
            if (_launchSeconds > 0 && !(VoxelTravelSwitch.Current != null && VoxelTravelSwitch.Current.Applied)) return; // the launch's length first
            Scales = new VoxelScales(_demo.Planet, _demo.OrderCap, _launchSeconds);
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Build();
            Current = this;
            Ready = true;
            Apply();
            Refresh();
            var w = _demo.Walker;
            Debug.Log(LogPrefix + "started: " + (_launchSeconds > 0 ? "launch override, TIME unlocked at " + _launchSeconds.ToString(CultureInfo.InvariantCulture) + " s (--lane3-travel)" : "fresh start, GAME and TIME follow the view") +
                      "; the unit on " + w.Position + ", turn " + w.Turn + " of " + w.CurrentTurnSeconds + " s, next turns " + w.TravelTurnSeconds + " s; camera level " + _demo.ZoomLevel + " | " + StateLine());
            Chain();
        }

        /// The demo asks this before it picks or orders: a pointer over this panel is the panel's. Kept in the chain even when another
        /// control (the Wheel overlay, the city HUD) sets the hook after this panel started.
        private void Chain()
        {
            if (_mine == null) _mine = PointerOnThisOrBefore;
            var current = VoxelPlanetDemo.PointerOverControls;
            if (current == _mine) return;
            _previousPointer = current;
            VoxelPlanetDemo.PointerOverControls = _mine;
        }

        private bool PointerOnThisOrBefore(Vector2 screen) => PointerOnControls(screen) || (_previousPointer != null && _previousPointer(screen));

        public bool PointerOnControls(Vector2 screen) => Ready && _canvas != null && _canvas.enabled && PanelScreenRect.Contains(screen);

        // ------------------------------------------------------------------ the rules applied to the unit and the demo

        private void Apply()
        {
            var w = _demo.Walker;
            int k = _demo.ZoomLevel;
            if (!w.TravelMode) w.UseTravelSeconds(VoxelLedger.TurnSeconds(w.TurnTier)); // travel by distance; the turn in progress keeps its budget
            long want = Scales.TurnSeconds(k);
            if (w.TravelTurnSeconds != want) w.UseTravelSeconds(want); // the turns that begin from now on
            w.RetimeTurnInProgress(want);                               // and the one in progress (never under what it walked)
            _demo.TravelTimeFollowsView = Scales.Time.Locked;          // GAME is applied to nothing: no rule reads it yet
            _demo.PlaybackFromTurnLength = true;                        // a walk is shown at its turn's own pace (display only)
        }

        public string StateLine()
        {
            int k = _demo.ZoomLevel;
            var c = CultureInfo.InvariantCulture;
            return $"visual k {k} wheel {_demo.ZoomTarget.ToString("0.00", c)} drawn L{_demo.DrawnLevel} orders L{_demo.RouteLevelNow}; " +
                   $"game {(Scales.Game.Locked ? "locked" : "UNLOCKED")} n {Scales.GameScale(k).ToString(c)} (view's {Scales.ViewGameScale(k).ToString(c)}); " +
                   $"time {(Scales.Time.Locked ? "locked" : "UNLOCKED")} {Scales.TurnSeconds(k).ToString(c)} s (view's {Scales.ViewTurnSeconds(k).ToString(c)} s), source {Scales.Time.Source}; " +
                   $"unit: {_demo.Walker.StateKey()}";
        }

        // ------------------------------------------------------------------ clicks

        private void HandleClick()
        {
            var mouse = Mouse.current;
            if (mouse == null || _canvas == null || !_canvas.enabled || !mouse.leftButton.wasPressedThisFrame) return;
            PressesSeen++;
            Vector2 p = mouse.position.ReadValue();
            LastMiss = "";
            if (!PointerOnControls(p)) { LastMiss = $"a press at ({p.x:0}, {p.y:0}), off the panel ({Show(PanelScreenRect)})"; return; }
            foreach (var b in _buttons)
                if (ButtonScreenRect(b).Contains(p)) { Press(b.Name); return; }
            LastMiss = $"a press at ({p.x:0}, {p.y:0}) on the panel ({Show(PanelScreenRect)}) but on no button: " +
                       string.Join("; ", _buttons.ConvertAll(b => b.Name + " " + Show(ButtonScreenRect(b))));
            Debug.Log(LogPrefix + LastMiss);
        }

        private static string Show(Rect r) => $"{r.xMin:0},{r.yMin:0} to {r.xMax:0},{r.yMax:0}";

        /// What a button does (the self-test may call it too, but it clicks through the mouse).
        public void Press(string name)
        {
            int k = _demo.ZoomLevel;
            string before = StateLine();
            switch (name)
            {
                case "visual-": _demo.SetZoom(k - 1); break;
                case "visual+": _demo.SetZoom(k + 1); break;
                case "game-lock": Scales.ToggleGame(k); break;
                case "game-": Scales.StepGame(k, -1); break;
                case "game+": Scales.StepGame(k, +1); break;
                case "time-lock": Scales.ToggleTime(k); break;
                case "time-": Scales.StepTime(k, -1); break;
                case "time+": Scales.StepTime(k, +1); break;
                default: throw new ArgumentException("no button " + name);
            }
            Clicks++;
            Apply();
            LastChange = name;
            Debug.Log(LogPrefix + "pressed " + name + " | before: " + before + " | after: " + StateLine());
            _stamp = long.MinValue;
        }

        // ------------------------------------------------------------------ the panel

        private void Build()
        {
            var go = new GameObject("ScaleBarCanvas");
            go.transform.SetParent(transform, false);
            _canvas = go.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 6; // over the demo's canvas and the Wheel overlay's (5)
            go.AddComponent<CanvasScaler>();
            _panel = Box(go.transform, "ScalePanel", new Vector2(Margin, 0f), new Vector2(PanelWidth, PanelHeight), Back, anchorBottomLeft: true);
            var title = MakeText(_panel, "Title", Pad, 6f, PanelWidth - 2 * Pad, 16f, 12, FontStyle.Normal, new Color(0.85f, 0.85f, 0.85f, 1f), TextAnchor.MiddleLeft);
            title.text = "SCALES     the wheel sets VISUAL; a LOCKED scale follows it     -  smaller   +  larger";
            string[] names = { "VISUAL", "GAME", "TIME" }, keys = { "visual", "game", "time" };
            _column = new Column[3];
            for (int i = 0; i < 3; i++)
            {
                float x = Pad + i * (ColumnWidth + ColumnGap);
                var col = new Column();
                if (i == 0)
                {
                    var tag = Box(_panel, "SourceTag", new Vector2(x, -26f), new Vector2(LockWidth + 30f, RowHeight), SourceTag);
                    var tt = MakeText(tag, "Text", 0f, 0f, LockWidth + 30f, RowHeight, 12, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
                    tt.text = "SOURCE: the scroll wheel";
                    col.Lock = new Button { Name = "", Rect = tag, Image = tag.GetComponent<Image>(), Label = tt };
                }
                else col.Lock = MakeLock(keys[i] + "-lock", x, -26f);
                col.Title = MakeText(_panel, names[i], x, 52f, 90f, 18f, 15, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
                col.Title.text = names[i];
                col.Minus = MakeStep(keys[i] + "-", "-", x + ColumnWidth - 2 * StepWidth - 6f, -51f);
                col.Plus = MakeStep(keys[i] + "+", "+", x + ColumnWidth - StepWidth, -51f);
                var track = Box(_panel, "Track", new Vector2(x, -76f), new Vector2(ColumnWidth, 12f), Track);
                if (i == 0) BuildTape(track, x);
                else
                {
                    col.FillBar = Box(track, "Fill", Vector2.zero, Vector2.zero, Fill[i]);
                    col.FillBar.anchorMin = Vector2.zero; col.FillBar.anchorMax = new Vector2(0.5f, 1f); col.FillBar.pivot = new Vector2(0f, 0.5f);
                    col.FillBar.offsetMin = col.FillBar.offsetMax = Vector2.zero;
                    // notches: GAME at every power of ten n = 0..9; TIME at every 6 x 10^n s it can follow (n = 0..7)
                    if (i == 1) for (int n = VoxelScales.MinGameScale; n <= VoxelScales.MaxGameScale; n++) Notch(track, VoxelScales.GameAt(n));
                    else for (int n = 0; n <= 7; n++) Notch(track, VoxelScales.TimeAt(VoxelLedger.TurnSeconds(n)));
                    col.ViewTick = Box(track, "ViewTick", Vector2.zero, Vector2.zero, Tick);
                    col.ViewTick.anchorMin = new Vector2(0.5f, -0.4f); col.ViewTick.anchorMax = new Vector2(0.5f, 1.4f);
                    col.ViewTick.offsetMin = new Vector2(-1f, 0f); col.ViewTick.offsetMax = new Vector2(1f, 0f);
                }
                col.Value = MakeText(_panel, "Value", x, 104f, ColumnWidth, 16f, 12, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
                col.Source = MakeText(_panel, "Source", x, 121f, ColumnWidth, 15f, 11, FontStyle.Normal, new Color(0.85f, 0.85f, 0.85f, 1f), TextAnchor.MiddleLeft);
                col.Note = MakeText(_panel, "Note", x, 137f, ColumnWidth, 15f, 11, FontStyle.Italic, new Color(0.75f, 0.80f, 0.86f, 1f), TextAnchor.MiddleLeft);
                _column[i] = col;
            }
        }

        private static void Notch(RectTransform track, float at)
        {
            var n = Box(track, "Notch", Vector2.zero, Vector2.zero, NotchColor);
            n.anchorMin = new Vector2(at, 0f); n.anchorMax = new Vector2(at, 1f);
            n.offsetMin = new Vector2(-0.5f, 0f); n.offsetMax = new Vector2(0.5f, 0f);
        }

        /// VISUAL's tape: a pool of ticks (and their level numbers under the track), the two switch marks, the fixed needle at the centre
        /// (where the wheel is) and the camera's glide dot.
        private void BuildTape(RectTransform track, float columnX)
        {
            _tape = track;
            for (int i = 0; i < TapeTicks; i++)
            {
                var t = Box(track, "TapeTick", Vector2.zero, Vector2.zero, TapeTick);
                t.anchorMin = new Vector2(0f, 0f); t.anchorMax = new Vector2(0f, 1f);
                _tapeTicks.Add(t);
                var label = MakeText(_panel, "TapeLabel", columnX, 89f, 24f, 12f, 10, FontStyle.Bold, new Color(0.85f, 0.85f, 0.85f, 1f), TextAnchor.MiddleCenter);
                _tapeLabels.Add(label);
            }
            _switchUp = Box(track, "SwitchUp", Vector2.zero, Vector2.zero, SwitchMark);
            _switchDown = Box(track, "SwitchDown", Vector2.zero, Vector2.zero, SwitchMark);
            foreach (var m in new[] { _switchUp, _switchDown }) { m.anchorMin = new Vector2(0f, 0.45f); m.anchorMax = new Vector2(0f, 1f); }
            _glide = Box(track, "Glide", Vector2.zero, Vector2.zero, Glide);
            _glide.anchorMin = new Vector2(0f, 0f); _glide.anchorMax = new Vector2(0f, 0.3f);
            _needle = Box(track, "Needle", Vector2.zero, Vector2.zero, Needle);
            _needle.anchorMin = new Vector2(0.5f, -0.45f); _needle.anchorMax = new Vector2(0.5f, 1.45f);
            _needle.offsetMin = new Vector2(-1f, 0f); _needle.offsetMax = new Vector2(1f, 0f);
        }

        /// Places VISUAL's tape for the wheel's position: every whole level within two of it ticked (the current camera level lit), the
        /// two switch marks, the glide dot. The needle stays at the centre.
        private void PlaceTape(int k, double wheel, double glide, int top)
        {
            var c = CultureInfo.InvariantCulture;
            var shown = new List<string>();
            int first = (int)Math.Floor(wheel - VoxelScales.TapeLevels / 2) - 1, used = 0;
            for (int L = first; L <= first + TapeTicks + 1 && used < TapeTicks; L++)
            {
                if (L < 0 || L > top) continue;
                double a = VoxelScales.TapeAt(L, wheel);
                if (a < 0.0 || a > 1.0) continue;
                bool lit = L == k;
                var t = _tapeTicks[used];
                t.gameObject.SetActive(true);
                t.anchorMin = new Vector2((float)a, 0f); t.anchorMax = new Vector2((float)a, 1f);
                float half = lit ? 1.5f : 0.75f;
                t.offsetMin = new Vector2(-half, 0f); t.offsetMax = new Vector2(half, 0f);
                t.GetComponent<Image>().color = lit ? TapeLit : TapeTick;
                var label = _tapeLabels[used];
                label.gameObject.SetActive(true);
                label.text = L.ToString(c);
                label.color = lit ? TapeLit : new Color(0.85f, 0.85f, 0.85f, 1f);
                var lr = label.rectTransform;
                lr.anchoredPosition = new Vector2(_tape.anchoredPosition.x + (float)a * ColumnWidth - 12f, lr.anchoredPosition.y);
                shown.Add(L.ToString(c) + (lit ? "*" : "") + "@" + a.ToString("0.000", c));
                used++;
            }
            for (int i = used; i < TapeTicks; i++) { _tapeTicks[i].gameObject.SetActive(false); _tapeLabels[i].gameObject.SetActive(false); }
            Mark(_switchUp, k < top ? VoxelScales.TapeAt(VoxelScales.SwitchUp(k), wheel) : -1.0);
            Mark(_switchDown, k > 0 ? VoxelScales.TapeAt(VoxelScales.SwitchDown(k), wheel) : -1.0);
            double g = VoxelScales.TapeAt(glide, wheel);
            _glide.gameObject.SetActive(g >= 0.0 && g <= 1.0);
            _glide.anchorMin = new Vector2((float)g, 0f); _glide.anchorMax = new Vector2((float)g, 0.3f);
            _glide.offsetMin = new Vector2(-2f, 0f); _glide.offsetMax = new Vector2(2f, 0f);
            TapeWheel = wheel; TapeGlide = glide; TapeLevel = k;
            TapeSwitchUp = k < top ? VoxelScales.SwitchUp(k) : double.NaN;
            TapeSwitchDown = k > 0 ? VoxelScales.SwitchDown(k) : double.NaN;
            TapeTicksShown = string.Join(" ", shown);
        }

        private static void Mark(RectTransform m, double a)
        {
            bool on = a >= 0.0 && a <= 1.0;
            m.gameObject.SetActive(on);
            if (!on) return;
            m.anchorMin = new Vector2((float)a, 0.45f); m.anchorMax = new Vector2((float)a, 1f);
            m.offsetMin = new Vector2(-1.5f, 0f); m.offsetMax = new Vector2(1.5f, 4f);
        }

        /// The panel's words, bars and locks, rebuilt only when what they show changed.
        private void Refresh()
        {
            var w = _demo.Walker;
            int k = _demo.ZoomLevel;
            long stamp;
            unchecked
            {
                long h = 17;
                void Mix(long v) { h = h * 1000003 + v; }
                Mix(k); Mix(Scales.Changes); Mix(Scales.Game.Locked ? 1 : 0); Mix(Scales.Time.Locked ? 1 : 0); Mix(Scales.Game.Held); Mix(Scales.Time.Held);
                Mix(w.CurrentTurnSeconds); Mix(w.TravelTurnSeconds); Mix(w.Turn); Mix(_demo.Planet.Top); Mix(_demo.HintPanelTopPx.GetHashCode());
                Mix(BitConverter.DoubleToInt64Bits(_demo.ZoomTarget)); Mix(BitConverter.DoubleToInt64Bits(_demo.ZoomExp));
                Mix(_demo.DrawnLevel); Mix(_demo.RouteLevelNow); Mix(_demo.OutlinedHexes);
                stamp = h;
            }
            if (stamp == _stamp) return;
            _stamp = stamp;
            _panel.anchoredPosition = new Vector2(Margin, _demo.HintPanelTopPx + Gap + PanelHeight);

            Refreshes++;
            int top = _demo.Planet.Top;
            double wheel = _demo.ZoomTarget;
            var v = _column[0];
            v.Value.text = VoxelScales.VisualText(k, wheel);
            v.Source.text = VoxelScales.NextText(k, wheel, top, _demo.DetentsPerLevel);
            v.Note.text = VoxelScales.HexesText(_demo.DrawnLevel, _demo.OutlinedHexes, _demo.RouteLevelNow);
            PlaceTape(k, wheel, _demo.ZoomExp, top);

            var g = _column[1];
            int n = Scales.GameScale(k), viewN = Scales.ViewGameScale(k);
            g.Value.text = VoxelScales.GameText(n);
            g.Source.text = VoxelScales.SourceText(Scales.Game) + (Scales.Game.Locked ? "  ·  in step with TIME's 10^n" : "");
            g.Note.text = VoxelScales.GameGoverns;
            SetLock(g.Lock, Scales.Game.Locked);
            Bar(g, VoxelScales.GameAt(n), Scales.Game.Locked ? -1f : VoxelScales.GameAt(viewN));

            var t = _column[2];
            long seconds = Scales.TurnSeconds(k), viewSeconds = Scales.ViewTurnSeconds(k);
            t.Value.text = VoxelScales.TimeText(seconds);
            t.Source.text = VoxelScales.SourceText(Scales.Time) + (w.CurrentTurnSeconds > seconds ? "  ·  this turn " + VoxelScales.Duration(w.CurrentTurnSeconds) + " (walked)" : "");
            t.Note.text = VoxelScales.TimeGoverns;
            SetLock(t.Lock, Scales.Time.Locked);
            Bar(t, VoxelScales.TimeAt(seconds), Scales.Time.Locked ? -1f : VoxelScales.TimeAt(viewSeconds));
        }

        private static void Bar(Column c, float at, float viewAt)
        {
            c.FillBar.anchorMax = new Vector2(Mathf.Max(0.02f, at), 1f);
            c.FillBar.offsetMax = Vector2.zero;
            bool tick = viewAt >= 0f;
            c.ViewTick.gameObject.SetActive(tick);
            if (tick) { c.ViewTick.anchorMin = new Vector2(viewAt, -0.4f); c.ViewTick.anchorMax = new Vector2(viewAt, 1.4f); }
        }

        private static void SetLock(Button b, bool locked)
        {
            b.Image.color = locked ? LockedColor : UnlockedColor;
            b.Label.text = locked ? "LOCKED" : "UNLOCKED";
            b.Label.color = locked ? Color.white : Color.black;
            // the padlock: closed, its shackle down into the body; open, the shackle lifted with its left leg out of the body
            var ink = locked ? Color.white : Color.black;
            foreach (var part in b.Icon) part.color = ink;
            // in the button (22 px tall), from its top left: the body x 6-18, y 11-20; the shackle's bar 8 px wide over legs at x 8 and 14
            float topY = locked ? -3f : 0f;
            var top = b.Icon[1].rectTransform; var left = b.Icon[2].rectTransform; var right = b.Icon[3].rectTransform;
            top.anchoredPosition = new Vector2(8f, topY); top.sizeDelta = new Vector2(8f, 2f);
            right.anchoredPosition = new Vector2(14f, topY - 2f); right.sizeDelta = new Vector2(2f, locked ? 6f : 9f);
            left.anchoredPosition = new Vector2(8f, topY - 2f); left.sizeDelta = new Vector2(2f, locked ? 6f : 4f);
        }

        private Button MakeLock(string name, float x, float y)
        {
            var rt = Box(_panel, name, new Vector2(x, y), new Vector2(LockWidth, RowHeight), LockedColor);
            var icon = new Image[4];
            icon[0] = Box(rt, "LockBody", new Vector2(6f, -11f), new Vector2(12f, 9f), Color.white).GetComponent<Image>();
            icon[1] = Box(rt, "LockTop", Vector2.zero, Vector2.zero, Color.white).GetComponent<Image>();
            icon[2] = Box(rt, "LockLeft", Vector2.zero, Vector2.zero, Color.white).GetComponent<Image>();
            icon[3] = Box(rt, "LockRight", Vector2.zero, Vector2.zero, Color.white).GetComponent<Image>();
            var label = MakeText(rt, "Text", 26f, 0f, LockWidth - 30f, RowHeight, 12, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
            var b = new Button { Name = name, Rect = rt, Image = rt.GetComponent<Image>(), Label = label, Icon = icon, X = x, Top = -y, W = LockWidth, H = RowHeight };
            _buttons.Add(b);
            SetLock(b, true);
            return b;
        }

        private Button MakeStep(string name, string glyph, float x, float y)
        {
            var rt = Box(_panel, name, new Vector2(x, y), new Vector2(StepWidth, StepHeight), StepColor);
            var label = MakeText(rt, "Text", 0f, 0f, StepWidth, StepHeight, 16, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            label.text = glyph;
            var b = new Button { Name = name, Rect = rt, Image = rt.GetComponent<Image>(), Label = label, X = x, Top = -y, W = StepWidth, H = StepHeight };
            _buttons.Add(b);
            return b;
        }

        /// A filled box, pinned by its top left at (x, y) of its parent's top left (or, for the panel, by its top left above the bottom).
        private static RectTransform Box(Transform parent, string name, Vector2 at, Vector2 size, Color color, bool anchorBottomLeft = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchorBottomLeft ? Vector2.zero : new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = at;
            rt.sizeDelta = size;
            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rt;
        }

        private Text MakeText(Transform parent, string name, float x, float yDown, float width, float height, int size, FontStyle style, Color color, TextAnchor anchor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -yDown);
            rt.sizeDelta = new Vector2(width, height);
            var text = go.AddComponent<Text>();
            text.font = _font;
            text.fontSize = size;
            text.fontStyle = style;
            text.color = color;
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }
    }
}
