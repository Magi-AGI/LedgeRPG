using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LedgeRPG.Wheel;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Round 35: the Ledge Wheel feature explorer, a tuning instrument for the owner (launch with FlagArg). A flat map of the
    /// northern face in plan, seen from above the north pole (+x right, +y up), with Ela's wedge where world_ela_deg points
    /// (90 = up, as the card's figure). The maths is the LedgeRPG.Wheel library (the C# port of the reference program); this
    /// component only asks it and draws the answer.
    ///   - Each map pixel is the program asked at the pixel's centre with cell = the pixel's width in metres, so zooming in
    ///     recomputes at the new scale and the smaller wheels come in through the program's own LOD terms (lod_gone, lod_full):
    ///     the detail is computed, never an enlarged picture.
    ///   - Each map is on its own scale: viridis over the view's own range. Beyond the rim is a grey checker (no data); a feature of
    ///     the land (in_sea set) draws its sea pale and leaves it out of the range; the rim is black and the shore dashed white.
    ///   - Every setting of LAYOUT, FEATURES, ELEMENTS, SUNLIGHT and NAMES is a typed field: Enter applies it through
    ///     WheelConfig.TrySet (the program's meaning, validated as a whole; nothing clamped), and the view (feature, zoom, pan) stays.
    ///     -/+ nudge a number by a tenth; Undo steps back; Reset settings restores the program's own; Save/Load keep a JSON file.
    /// Input is the Input System's Mouse.current / Keyboard.current and Keyboard.onTextInput, with its own hit-tests (no
    /// EventSystem), so a self-test drives it with queued device events exactly as a hand does.
    public sealed class WheelExplorer : MonoBehaviour
    {
        public const string FlagArg = "--wheel-explorer";
        /// Optional: a settings file (the JSON Save writes) to start from and to save to.
        public const string ConfigArg = "--wheel-config";
        public const int MaxMapPixels = 1024;
        /// One wheel notch: the view's width divided (in) or multiplied (out) by this.
        public const double NotchFactor = 1.25;
        public const double MinWidthM = 8.0;
        public static readonly string[] Tabs = { "LAYOUT", "FEATURE", "ELEMENTS", "SUNLIGHT", "NAMES" };

        private const float MapX = 10f, MapY = 10f, MapSize = 700f;
        private const float PX = 720f, PW = 550f;
        private const float RowsTop = 372f, RowH = 20f;
        private const int VisibleRows = 13, FeatureSlots = 8;
        private static readonly Color PanelColour = new Color(0.10f, 0.11f, 0.14f, 1f);
        private static readonly Color FieldColour = new Color(0.20f, 0.22f, 0.27f, 1f);
        private static readonly Color FieldActive = new Color(0.20f, 0.36f, 0.62f, 1f);
        private static readonly Color ButtonColour = new Color(0.24f, 0.26f, 0.32f, 1f);
        private static readonly Color ButtonOn = new Color(0.30f, 0.50f, 0.78f, 1f);
        private static readonly Color TextColour = new Color(0.92f, 0.93f, 0.95f, 1f);
        private static readonly Color DimText = new Color(0.70f, 0.73f, 0.78f, 1f);
        private static readonly Color ErrorText = new Color(1f, 0.55f, 0.50f, 1f);
        private static readonly Color GoodText = new Color(0.60f, 0.90f, 0.62f, 1f);

        // ------------------------------------------------------------------ what the self-test reads (nothing here depends on it)

        public bool Ready { get; private set; }
        public WheelConfig Config { get; private set; }
        public string FeatureName { get; private set; }
        public WheelViewRect View => _view;
        /// The last finished render (while a newer one runs, its view can lag the current view).
        public WheelImage Shown { get; private set; }
        /// The settings the shown map was drawn with (the same object as Config once an edit's render has landed).
        public WheelConfig ShownConfig { get; private set; }
        public bool Busy => _task != null || _dirty;
        public int RenderCount { get; private set; }
        public string StatusText => _statusText;
        public bool StatusIsError => _statusError;
        public string EditingPath => _editPath;
        public string EditingText => _editText;
        public string Tab => _tab;
        public int RowScroll => _rowScroll;
        public bool HasPick => _hasPick;
        public double PickX => _pickX;
        public double PickY => _pickY;
        public string ReadoutText => _readout != null ? _readout.text : "";
        public string TitleText => _title != null ? _title.text : "";
        public string LegendText => _legendLo == null ? "" : _legendLo.text + " | " + _legendHi.text + " | " + _seaSwatchText.text + " | " + _legendNote.text;
        public string ViewText => _viewLine != null ? _viewLine.text : "";
        public string SettingsFile => _settingsPath;
        public int UndoDepth => _undo.Count;
        public Camera ViewCamera => _cam;
        public Canvas HudCanvas => _canvas;
        public RectTransform MapRect => _mapRect;

        // ------------------------------------------------------------------ state

        private Camera _cam;
        private Canvas _canvas;
        private RectTransform _canvasRect, _mapRect;
        private RawImage _map;
        private Texture2D _tex, _barTex, _checkerTex;
        private Text _title, _legendLo, _legendHi, _legendNote, _readout, _viewLine, _help, _status;
        private Image _seaSwatch;
        private Text _seaSwatchText;
        private RectTransform _pickH, _pickV;
        private bool _gpu;
        private int _uiLayer;
        private WheelViewRect _view;
        private Task<WheelImage> _task;
        private WheelConfig _taskConfig;
        private bool _dirty;
        private string _statusText = "";
        private bool _statusError;
        private string _tab = "LAYOUT";
        private int _rowScroll;
        private string _editPath, _editText = "";
        private bool _replaceOnType;
        private float _backspaceHeldSince = -1f, _backspaceNextRepeat;
        private bool _dragging, _dragMoved;
        private Vector2 _dragFrom;
        private WheelViewRect _dragView;
        private bool _hasPick;
        private double _pickX, _pickY;
        private string _settingsPath;
        private readonly Stack<WheelConfig> _undo = new Stack<WheelConfig>();
        private readonly HashSet<Keyboard> _hooked = new HashSet<Keyboard>();
        private readonly List<Control> _controls = new List<Control>();
        private readonly List<FeatureSlot> _featureSlots = new List<FeatureSlot>();
        private readonly List<RowSlot> _rows = new List<RowSlot>();
        private readonly Dictionary<string, Image> _tabImages = new Dictionary<string, Image>();
        private readonly Dictionary<string, Text> _tabTexts = new Dictionary<string, Text>();

        /// A clickable thing on the screen; its key can follow what it shows now (a feature button, a row).
        private sealed class Control { public Func<string> KeyFn; public string Key => KeyFn(); public RectTransform Rt; public Func<bool> Live; public Action Click; }
        private sealed class FeatureSlot { public RectTransform Rt; public Image Bg; public Text Text; public string Feature; }
        private sealed class RowSlot
        {
            public RectTransform Root, Field, Minus, Plus;
            public Text Label, FieldText, MinusText, PlusText;
            public Image FieldBg, MinusBg, PlusBg;
            public Row Row;
        }
        /// One editable line: a path WheelConfig.TrySet takes (or ADD / ELEMENTS+, a new feature or element).
        public sealed class Row { public string Label, Path; public bool Numeric, Bool, Nullable; }

        // ------------------------------------------------------------------ start

        private void Start()
        {
            _cam = Camera.main;
            if (_cam == null) { var go = new GameObject("Wheel explorer camera"); _cam = go.AddComponent<Camera>(); }
            _gpu = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            _uiLayer = LayerMask.NameToLayer("UI");
            if (_uiLayer < 0) _uiLayer = 5;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.06f, 0.07f, 0.09f);
            _cam.cullingMask = 1 << _uiLayer;           // nothing of the scene: only this canvas, when a capture renders it through the camera
            _cam.eventMask = 0;

            Config = WheelConfig.Reference();
            FeatureName = Config.Features[0].Key;
            string[] args = Environment.GetCommandLineArgs();
            int ci = Array.IndexOf(args, ConfigArg);
            _settingsPath = ci >= 0 && ci + 1 < args.Length ? args[ci + 1] : Path.Combine(Application.persistentDataPath, "ledge-wheel-settings.json");
            if (ci >= 0 && File.Exists(_settingsPath))
            {
                var loaded = WheelConfig.FromJson(File.ReadAllText(_settingsPath), out string error);
                if (loaded != null) { Config = loaded; FeatureName = Config.Features[0].Key; SetStatus("Started from the settings in " + _settingsPath, false); }
                else SetStatus("Could not read " + _settingsPath + ": " + error + " (started from the program's own settings)", true);
            }
            BuildUi();
            _view = WheelViewRect.FullFace(Config, MapPixels());
            RebuildFeatureButtons();
            RebuildRows();
            _dirty = true;
            Ready = true;
        }

        private void OnDestroy()
        {
            foreach (var k in _hooked) k.onTextInput -= OnText;
            _hooked.Clear();
        }

        // ------------------------------------------------------------------ the frame

        private void Update()
        {
            if (!Ready) return;
            HookKeyboards();
            int px = MapPixels();
            if (px != _view.Pixels) { _view.Pixels = px; _dirty = true; }
            HandleKeyboard();
            HandleMouse();
            PumpRender();
            ShowMap();
            RefreshTexts();
        }

        private int MapPixels()
        {
            float f = _canvas != null && _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
            return Mathf.Clamp(Mathf.RoundToInt(MapSize * f), 64, MaxMapPixels);
        }

        private Camera EventCamera => _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;

        // ------------------------------------------------------------------ rendering (on a worker thread; the settings never change in place)

        private void PumpRender()
        {
            if (_task != null && _task.IsCompleted)
            {
                if (_task.IsFaulted) SetStatus("The map could not be drawn: " + (_task.Exception?.GetBaseException().Message ?? "unknown"), true);
                else
                {
                    Shown = _task.Result;
                    ShownConfig = _taskConfig;
                    RenderCount++;
                    Upload(Shown);
                }
                _task = null;
            }
            if (_dirty && _task == null)
            {
                _dirty = false;
                var config = Config;
                var feature = FeatureName;
                var view = _view;
                _taskConfig = config;
                _task = Task.Run(() => WheelRender.Render(config, feature, view));
            }
        }

        private void Upload(WheelImage img)
        {
            if (!_gpu) return;
            int n = img.View.Pixels;
            if (_tex == null || _tex.width != n)
            {
                if (_tex != null) Destroy(_tex);
                _tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Wheel map" };
            }
            _tex.LoadRawTextureData(img.Rgba);
            _tex.Apply(false);
            _map.texture = _tex;
        }

        /// The shown picture placed under the current view: exact when they match, a stand-in while the next render runs.
        private void ShowMap()
        {
            if (Shown == null) { _map.enabled = false; return; }
            _map.enabled = _gpu;
            var s = Shown.View;
            double w0 = s.WidthM;
            double u = (_view.CentreX - _view.WidthM / 2 - (s.CentreX - w0 / 2)) / w0;
            double v = (_view.CentreY - _view.WidthM / 2 - (s.CentreY - w0 / 2)) / w0;
            double size = _view.WidthM / w0;
            _map.uvRect = new Rect((float)u, (float)v, (float)size, (float)size);
            bool show = _hasPick && Math.Abs(_pickX - _view.CentreX) <= _view.WidthM / 2 && Math.Abs(_pickY - _view.CentreY) <= _view.WidthM / 2;
            _pickH.gameObject.SetActive(show);
            _pickV.gameObject.SetActive(show);
            if (show)
            {
                var local = new Vector2((float)((_pickX - _view.CentreX) / _view.WidthM * MapSize), (float)((_pickY - _view.CentreY) / _view.WidthM * MapSize));
                _pickH.anchoredPosition = local;
                _pickV.anchoredPosition = local;
            }
        }

        // ------------------------------------------------------------------ the plan under the pointer

        /// The plan point (metres) under a screen point, for a view; false off the map.
        public bool PlanAt(Vector2 screen, WheelViewRect view, out double x, out double y)
        {
            x = y = 0;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_mapRect, screen, EventCamera, out var local)) return false;
            var r = _mapRect.rect;
            double u = (local.x - r.xMin) / r.width, v = (local.y - r.yMin) / r.height;
            x = view.CentreX + (u - 0.5) * view.WidthM;
            y = view.CentreY + (v - 0.5) * view.WidthM;
            return u >= 0 && u <= 1 && v >= 0 && v <= 1;
        }

        /// The screen point of a plan point in the current view (for the self-test to aim at the geometry).
        public Vector2 ScreenOf(double x, double y)
        {
            var r = _mapRect.rect;
            var local = new Vector3((float)(r.xMin + ((x - _view.CentreX) / _view.WidthM + 0.5) * r.width), (float)(r.yMin + ((y - _view.CentreY) / _view.WidthM + 0.5) * r.height), 0f);
            return RectTransformUtility.WorldToScreenPoint(EventCamera, _mapRect.TransformPoint(local));
        }

        /// The screen centre of a control by key ("feature:temperature", "action:undo", "tab:LAYOUT", "field:LAYOUT.rim_m",
        /// "minus:<path>", "plus:<path>"); false when it is not on the screen now (a row scrolled away, another tab).
        public bool TryControl(string key, out Vector2 screen)
        {
            foreach (var c in _controls)
                if (c.Key == key && c.Live())
                {
                    screen = RectTransformUtility.WorldToScreenPoint(EventCamera, c.Rt.TransformPoint(c.Rt.rect.center));
                    return true;
                }
            screen = default;
            return false;
        }

        public bool OverRows(Vector2 screen) => RectTransformUtility.RectangleContainsScreenPoint(_rowsArea, screen, EventCamera);
        private RectTransform _rowsArea;

        // ------------------------------------------------------------------ input

        private void HookKeyboards()
        {
            foreach (var d in InputSystem.devices)
                if (d is Keyboard k && _hooked.Add(k)) k.onTextInput += OnText;
        }

        private void OnText(char c)
        {
            if (_editPath == null || c < ' ' || c == (char)127) return;
            if (_replaceOnType) { _editText = ""; _replaceOnType = false; }
            _editText += c;
            RefreshRows();
        }

        private void HandleKeyboard()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (_editPath != null)
            {
                if (kb[Key.Enter].wasPressedThisFrame || kb[Key.NumpadEnter].wasPressedThisFrame) { CommitEdit(false); return; }
                if (kb[Key.Escape].wasPressedThisFrame) { SetStatus("Edit of " + _editPath + " dropped", false); _editPath = null; RefreshRows(); return; }
                if (kb[Key.Backspace].wasPressedThisFrame) { Backspace(); _backspaceHeldSince = Time.unscaledTime; _backspaceNextRepeat = Time.unscaledTime + 0.45f; }
                else if (kb[Key.Backspace].isPressed && _backspaceHeldSince >= 0f && Time.unscaledTime >= _backspaceNextRepeat) { Backspace(); _backspaceNextRepeat = Time.unscaledTime + 0.05f; }
                if (!kb[Key.Backspace].isPressed) _backspaceHeldSince = -1f;
                return;                                    // while a value is being typed, no key is a shortcut
            }
            for (int i = 0; i < FeatureSlots; i++)
                if (kb[Key.Digit1 + i].wasPressedThisFrame && i < Config.Features.Count) SelectFeature(Config.Features[i].Key);
            if (kb[Key.R].wasPressedThisFrame || kb[Key.Home].wasPressedThisFrame) WholeFace();
            if (kb[Key.O].wasPressedThisFrame) OuterWheel();
            if (kb[Key.Z].wasPressedThisFrame) Undo();
            // round 35 review: [ and ] step through every feature, so one added past the eight buttons can always be reached
            if (kb[Key.RightBracket].wasPressedThisFrame) StepFeature(+1);
            if (kb[Key.LeftBracket].wasPressedThisFrame) StepFeature(-1);
            double step = _view.WidthM * 0.1;
            if (kb[Key.LeftArrow].wasPressedThisFrame) Pan(-step, 0);
            if (kb[Key.RightArrow].wasPressedThisFrame) Pan(step, 0);
            if (kb[Key.UpArrow].wasPressedThisFrame) Pan(0, step);
            if (kb[Key.DownArrow].wasPressedThisFrame) Pan(0, -step);
            if (kb[Key.Equals].wasPressedThisFrame || kb[Key.NumpadPlus].wasPressedThisFrame) ZoomAt(_view.CentreX, _view.CentreY, true);
            if (kb[Key.Minus].wasPressedThisFrame || kb[Key.NumpadMinus].wasPressedThisFrame) ZoomAt(_view.CentreX, _view.CentreY, false);
            if (kb[Key.PageDown].wasPressedThisFrame) ScrollRows(VisibleRows - 1);
            if (kb[Key.PageUp].wasPressedThisFrame) ScrollRows(-(VisibleRows - 1));
        }

        private void Backspace()
        {
            if (_replaceOnType) { _editText = ""; _replaceOnType = false; }
            else if (_editText.Length > 0) _editText = _editText.Substring(0, _editText.Length - 1);
            RefreshRows();
        }

        private void HandleMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 pos = mouse.position.ReadValue();
            bool overMap = RectTransformUtility.RectangleContainsScreenPoint(_mapRect, pos, EventCamera);
            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0f && !_dragging)
            {
                if (overMap && PlanAt(pos, _view, out double zx, out double zy)) ZoomAt(zx, zy, scroll > 0f);
                else if (OverRows(pos)) ScrollRows(scroll > 0f ? -1 : 1);
            }
            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (overMap)
                {
                    if (_editPath != null) CommitEdit(true);
                    _dragging = true;
                    _dragMoved = false;
                    _dragFrom = pos;
                    _dragView = _view;
                }
                else ClickControl(pos);
            }
            if (_dragging)
            {
                if ((pos - _dragFrom).magnitude > 4f) _dragMoved = true;
                if (_dragMoved && PlanAt(_dragFrom, _dragView, out double ax, out double ay))
                {
                    PlanAt(pos, _dragView, out double bx, out double by);
                    double cx = _dragView.CentreX + (ax - bx), cy = _dragView.CentreY + (ay - by);
                    if (cx != _view.CentreX || cy != _view.CentreY) { _view.CentreX = cx; _view.CentreY = cy; _dirty = true; }
                }
                if (!mouse.leftButton.isPressed)
                {
                    _dragging = false;
                    if (!_dragMoved && PlanAt(pos, _view, out double px, out double py)) { _hasPick = true; _pickX = px; _pickY = py; }
                }
            }
            if (mouse.rightButton.wasPressedThisFrame && overMap) _hasPick = false;
            _pointerOnMap = overMap && PlanAt(pos, _view, out _pointerX, out _pointerY);
        }

        private bool _pointerOnMap;
        private double _pointerX, _pointerY;

        private void ClickControl(Vector2 pos)
        {
            for (int i = _controls.Count - 1; i >= 0; i--)
            {
                var c = _controls[i];
                if (!c.Live() || !RectTransformUtility.RectangleContainsScreenPoint(c.Rt, pos, EventCamera)) continue;
                string target = c.Key;
                if (_editPath != null && target != "field:" + _editPath)
                {
                    CommitEdit(true);
                    if (!c.Live() || c.Key != target) return; // the edit rebuilt the list: what was under the pointer has moved
                }
                c.Click();
                return;
            }
            if (_editPath != null) CommitEdit(true);
        }

        // ------------------------------------------------------------------ the view

        public void WholeFace()
        {
            _view = WheelViewRect.FullFace(Config, MapPixels());
            _dirty = true;
            SetStatus("The whole northern face", false);
        }

        /// The outer-ring wheel of the world's own wheel farthest east (the figure's insets g and h).
        public void OuterWheel()
        {
            var L = Config.Layout;
            double reach = L.RimM * L.WheelReach, ela = L.WorldElaDeg * (Math.PI / 180.0), turn = L.Clockwise ? 1.0 : -1.0;
            int best = 0;
            for (int j = 1; j < 12; j++)
                if (Math.Cos(ela - turn * j * (Math.PI / 6.0)) > Math.Cos(ela - turn * best * (Math.PI / 6.0))) best = j;
            double dirn = ela - turn * best * (Math.PI / 6.0);
            double cx = reach * LedgeWheel.ChildDist * Math.Cos(dirn), cy = reach * LedgeWheel.ChildDist * Math.Sin(dirn), r = reach * LedgeWheel.ChildSize;
            _view = new WheelViewRect { CentreX = cx, CentreY = cy, WidthM = 2.2 * r, Pixels = MapPixels() };
            _dirty = true;
            SetStatus($"The outer wheel of sector {best} ({Config.Names[best]}), farthest east: centre {Km(cx)}, {Km(cy)}; radius {Km(r)}", false);
        }

        private void Pan(double dx, double dy) { _view.CentreX += dx; _view.CentreY += dy; _dirty = true; }

        private void ZoomAt(double x, double y, bool zoomIn)
        {
            double maxWidth = 8.0 * Config.Layout.RimM;
            double w2 = zoomIn ? _view.WidthM / NotchFactor : _view.WidthM * NotchFactor;
            w2 = Math.Max(MinWidthM, Math.Min(maxWidth, w2));
            if (w2 == _view.WidthM) return;
            double s = w2 / _view.WidthM;
            _view.CentreX = x + (_view.CentreX - x) * s;
            _view.CentreY = y + (_view.CentreY - y) * s;
            _view.WidthM = w2;
            _dirty = true;
        }

        /// The next (+1) or previous (-1) feature in the settings' order, round the end.
        public void StepFeature(int by)
        {
            int n = Config.Features.Count, i = Config.Features.FindIndex(f => f.Key == FeatureName);
            SelectFeature(Config.Features[((i + by) % n + n) % n].Key);
        }

        public void SelectFeature(string name)
        {
            if (Config.Feature(name) == null || name == FeatureName) return;
            FeatureName = name;
            _dirty = true;
            if (_tab == "FEATURE") { _rowScroll = 0; RebuildRows(); }
            RefreshFeatureButtons();
            RefreshTabs();
        }

        // ------------------------------------------------------------------ settings

        private void SetStatus(string text, bool error) { _statusText = text; _statusError = error; }

        private void BeginEdit(string path)
        {
            _editPath = path;
            _editText = path == "ADD" || path == "ELEMENTS+" ? "" : Config.GetText(path);
            _replaceOnType = true;
            SetStatus("Editing " + path + ": type, Enter applies, Esc drops", false);
            RefreshRows();
        }

        /// Applies the value being typed. blur: the pointer went elsewhere; a value the program cannot run is then dropped.
        private void CommitEdit(bool blur)
        {
            string path = _editPath, text = _editText;
            if (path == null) return;
            string error = TryApply(path, text);
            if (error == null || blur) { _editPath = null; }
            if (error != null) SetStatus((blur ? "Dropped " : "Not kept: ") + path + " = '" + text + "': " + error, true);
            RefreshRows();
        }

        /// One edit through the library's door; null when applied.
        public string TryApply(string path, string text)
        {
            string error;
            WheelConfig updated;
            string what = path + " = " + text;
            if (path == "ADD")
            {
                error = Config.TryAddFeature(text, FeatureName, out updated);
                what = "new feature '" + text.Trim() + "' (a copy of " + FeatureName + ")";
            }
            else if (path == "ELEMENTS+")
            {
                int colon = text.IndexOf(':');
                string name = colon > 0 ? text.Substring(0, colon).Trim() : "";
                if (name.Length == 0 || name.Contains(".")) return "a new element is written 'Name: Colour, Colour'";
                if (Config.Elements.Any(e => e.Key == name)) return "'" + name + "' is already an element: edit its own row";
                error = Config.TrySet("ELEMENTS." + name, text.Substring(colon + 1), out updated);
                what = "new element " + text.Trim();
            }
            else error = Config.TrySet(path, text, out updated);
            if (error != null) return error;
            Apply(updated, what);
            if (path == "ADD") SelectFeature(text.Trim());
            return null;
        }

        private void Apply(WheelConfig updated, string what)
        {
            _undo.Push(Config);
            Config = updated;
            if (Config.Feature(FeatureName) == null) FeatureName = Config.Features[0].Key;
            _dirty = true;
            SetStatus("Applied: " + what + " (feature, zoom and pan kept)", false);
            RebuildFeatureButtons();
            RebuildRows();
        }

        public void Undo()
        {
            if (_undo.Count == 0) { SetStatus("Nothing to undo", false); return; }
            Config = _undo.Pop();
            if (Config.Feature(FeatureName) == null) FeatureName = Config.Features[0].Key;
            _dirty = true;
            SetStatus("Undone: the settings before the last change (" + _undo.Count + " more to undo)", false);
            RebuildFeatureButtons();
            RebuildRows();
        }

        public void ResetSettings()
        {
            Apply(WheelConfig.Reference(), "every setting back to the reference program's own (Undo brings yours back)");
        }

        public void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(_settingsPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(_settingsPath, Config.ToJson());
                SetStatus("Saved to " + _settingsPath, false);
            }
            catch (Exception e) { SetStatus("Could not save: " + e.Message, true); }
        }

        public void Load()
        {
            if (!File.Exists(_settingsPath)) { SetStatus("No saved settings at " + _settingsPath, true); return; }
            var loaded = WheelConfig.FromJson(File.ReadAllText(_settingsPath), out string error);
            if (loaded == null) { SetStatus("Could not read " + _settingsPath + ": " + error, true); return; }
            Apply(loaded, "the settings saved in " + _settingsPath);
        }

        private void Nudge(Row row, int sign)
        {
            if (row.Bool) { TryApplyAndReport(row.Path, Config.GetText(row.Path) == "true" ? "false" : "true"); return; }
            string now = Config.GetText(row.Path);
            if (!double.TryParse(now, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) { SetStatus(row.Path + " is null: type a number to set it", false); return; }
            double step = v == 0.0 ? 0.1 : Math.Abs(v) * 0.1;
            TryApplyAndReport(row.Path, WheelConfig.Num(v + sign * step));
        }

        private void TryApplyAndReport(string path, string text)
        {
            string error = TryApply(path, text);
            if (error != null) SetStatus("Not kept: " + path + " = " + text + ": " + error, true);
        }

        /// Every line the explorer offers, on every tab (the FEATURE tab once per feature): the coverage audit.
        public List<Row> AllRows()
        {
            var all = new List<Row>();
            foreach (var tab in Tabs)
            {
                if (tab == "FEATURE") foreach (var f in Config.FeatureNames) all.AddRange(RowsFor(tab, f));
                else all.AddRange(RowsFor(tab, FeatureName));
            }
            return all;
        }

        public List<Row> RowsFor(string tab, string feature)
        {
            var rows = new List<Row>();
            switch (tab)
            {
                case "LAYOUT":
                    foreach (var k in WheelConfig.LayoutKeys)
                        rows.Add(new Row { Label = k, Path = "LAYOUT." + k, Bool = k == "clockwise" || k == "ela_toward_pole", Numeric = k != "clockwise" && k != "ela_toward_pole" });
                    break;
                case "FEATURE":
                    foreach (var k in WheelConfig.FeatureKeys)
                        rows.Add(new Row { Label = k, Path = $"FEATURES.{feature}.{k}", Numeric = k != "unit", Nullable = k == "in_sea" || k == "low" || k == "high" });
                    rows.Add(new Row { Label = "elements (weights)", Path = $"FEATURES.{feature}.elements" });
                    rows.Add(new Row { Label = "new feature (a copy)", Path = "ADD" });
                    break;
                case "ELEMENTS":
                    foreach (var e in Config.Elements) rows.Add(new Row { Label = e.Key, Path = "ELEMENTS." + e.Key });
                    rows.Add(new Row { Label = "new element", Path = "ELEMENTS+" });
                    break;
                case "SUNLIGHT":
                    for (int i = 0; i < Config.Sunlight.Count; i++) rows.Add(new Row { Label = $"row {i}: share value", Path = "SUNLIGHT." + i.ToString(CultureInfo.InvariantCulture) });
                    break;
                case "NAMES":
                    rows.Add(new Row { Label = "the twelve, in order", Path = "NAMES" });
                    for (int i = 0; i < Config.Names.Count; i++) rows.Add(new Row { Label = $"colour {i}" + (i == 0 ? " (Ela's place)" : ""), Path = "NAMES." + i.ToString(CultureInfo.InvariantCulture) });
                    break;
            }
            return rows;
        }

        private List<Row> _tabRows = new List<Row>();

        private void ScrollRows(int by)
        {
            int max = Math.Max(0, _tabRows.Count - VisibleRows);
            int s = Mathf.Clamp(_rowScroll + by, 0, max);
            if (s == _rowScroll) return;
            _rowScroll = s;
            RefreshRows();
        }

        public void SelectTab(string tab)
        {
            if (Array.IndexOf(Tabs, tab) < 0) return;
            _tab = tab;
            _rowScroll = 0;
            RebuildRows();
            RefreshTabs();
        }

        private void RebuildRows()
        {
            _tabRows = RowsFor(_tab, FeatureName);
            _rowScroll = Mathf.Clamp(_rowScroll, 0, Math.Max(0, _tabRows.Count - VisibleRows));
            RefreshRows();
            RefreshTabs();
        }

        private void RefreshRows()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                var slot = _rows[i];
                int at = _rowScroll + i;
                var row = at < _tabRows.Count ? _tabRows[at] : null;
                slot.Row = row;
                slot.Root.gameObject.SetActive(row != null);
                if (row == null) continue;
                bool editing = _editPath == row.Path;
                slot.Label.text = row.Label;
                string value = editing ? (_replaceOnType ? _editText : _editText + "|") : row.Path == "ADD" ? "(type a name, Enter)" : row.Path == "ELEMENTS+" ? "(Name: Colour, Colour)" : Config.GetText(row.Path);
                slot.FieldText.text = value;
                slot.FieldText.color = editing || (row.Path != "ADD" && row.Path != "ELEMENTS+") ? TextColour : DimText;
                slot.FieldBg.color = editing ? FieldActive : FieldColour;
                bool nudge = row.Numeric || row.Bool;
                slot.Minus.gameObject.SetActive(nudge && !row.Bool);
                slot.Plus.gameObject.SetActive(nudge);
                slot.PlusText.text = row.Bool ? "flip" : "+";
            }
        }

        private void RefreshTabs()
        {
            foreach (var t in Tabs)
            {
                _tabImages[t].color = t == _tab ? ButtonOn : ButtonColour;
                _tabTexts[t].text = t == "FEATURE" ? "FEATURE" : t;
            }
        }

        private void RebuildFeatureButtons()
        {
            for (int i = 0; i < _featureSlots.Count; i++)
            {
                var s = _featureSlots[i];
                s.Feature = i < Config.Features.Count ? Config.Features[i].Key : null;
                s.Rt.gameObject.SetActive(s.Feature != null);
            }
            RefreshFeatureButtons();
        }

        private void RefreshFeatureButtons()
        {
            foreach (var s in _featureSlots)
            {
                if (s.Feature == null) continue;
                int i = _featureSlots.IndexOf(s) + 1;
                s.Text.text = i + "  " + s.Feature;
                s.Bg.color = s.Feature == FeatureName ? ButtonOn : ButtonColour;
            }
        }

        // ------------------------------------------------------------------ the words on the screen

        private static string Km(double m) => (m / 1000.0).ToString("#,0.0", CultureInfo.InvariantCulture) + " km";
        private static string Metres(double m) => m >= 10000.0 ? Km(m) : m.ToString(m >= 10 ? "#,0" : "0.###", CultureInfo.InvariantCulture) + " m";
        private static string Val(double v) => v.ToString("G7", CultureInfo.InvariantCulture);

        private string Describe(string who, double x, double y, double cell)
        {
            var c = Config;
            var f = c.Feature(FeatureName);
            double d = LedgeWheel.Hypot(x, y);
            var s = LedgeWheel.Sample(x, y, cell, c);
            double? v = LedgeWheel.Feature(FeatureName, x, y, cell, c);
            string where = $"{who}: x {Km(x)}, y {Km(y)}; {d / c.Layout.RimM:0.0000} of the way from the pole to the rim";
            string zone = s.Zone == LedgeWheel.Zone.Off ? "beyond the rim: no data" : s.Zone == LedgeWheel.Zone.Sea ? "the sea (between the wheels and the rim)" :
                          $"{s.Combination}  ({s.Address.Length} wheel{(s.Address.Length == 1 ? "" : "s")}; the smallest {Metres(s.SmallestRadiusM)} in radius)";
            string value = v.HasValue ? $"{FeatureName} = {Val(v.Value)} [{f.Unit}]" : $"{FeatureName}: no data (beyond the rim)";
            return where + "\n   " + zone + "\n   " + value + $"   (a cube {Metres(cell)} across: this view's pixel)";
        }

        private void RefreshTexts()
        {
            var L = Config.Layout;
            _title.text = "Ledge Wheel: the northern face in plan, seen from above the north pole (+x right, +y up).\n" +
                          $"Ela's wedge points at world_ela_deg = {Val(L.WorldElaDeg)} deg, anticlockwise from +x (90 = up); colours run {(L.Clockwise ? "clockwise" : "anticlockwise")} from Ela.";
            var f = Config.Feature(FeatureName);
            if (Shown != null)
            {
                string unit = Shown.Unit;
                bool any = Shown.Max >= Shown.Min;
                _legendLo.text = any ? $"low {Val(Shown.Min)} [{unit}]" : "no value in view";
                _legendHi.text = any ? $"high {Val(Shown.Max)} [{unit}]" : "";
            }
            _seaSwatch.color = f != null && f.InSea.HasValue ? (Color)new Color32(WheelRender.SeaRgb[0], WheelRender.SeaRgb[1], WheelRender.SeaRgb[2], 255) : new Color(0, 0, 0, 0);
            // round 35 review: the value the program gives at sea (in_sea, then the low and high limits), not in_sea raw
            double? seaValue = f == null ? null : LedgeWheel.SeaValue(f);
            _seaSwatchText.text = f == null ? "" : seaValue.HasValue
                ? $"the sea: a feature of the land, {Val(seaValue.Value)} at sea" + (seaValue.Value != f.InSea.Value ? $" (in_sea {Val(f.InSea.Value)}, held by its limit)" : "") + " (left out of the range)"
                : "the sea is coloured: this feature carries on at sea";
            _legendNote.text = "Each map on its own scale: this view's range. " + (f != null && f.Exponent == 0.0
                ? "Exponent 0: every size of wheel counts alike, so a pixel is the value at its centre, not the mean over it (the card: ~4% of the range at 16 km cubes)."
                : $"Exponent {Val(f?.Exponent ?? 0)}: larger wheels count for more.");
            _readout.text = (_pointerOnMap ? Describe("Pointer", _pointerX, _pointerY, _view.CellM) : "Pointer: off the map") +
                            (_hasPick ? "\n" + Describe("Picked", _pickX, _pickY, _view.CellM) : "\nPicked: click the map to pick a place");
            _viewLine.text = $"View: centre x {Km(_view.CentreX)}, y {Km(_view.CentreY)}; {Km(_view.WidthM)} across; {Metres(_view.CellM)} a pixel" +
                             (Shown == null ? "\nDrawing..." : $"\nDrawn {Shown.View.Pixels} px in {Shown.Milliseconds:0} ms; smallest wheel counted {Metres(Shown.SmallestRadiusCountedM)}, deepest combination {Shown.MaxDepth}" + (Busy ? "; redrawing..." : ""));
            _status.text = _statusText;
            _status.color = _statusError ? ErrorText : GoodText;
        }

        // ------------------------------------------------------------------ building the screen (once)

        private void BuildUi()
        {
            var cgo = new GameObject("WheelExplorerCanvas") { layer = _uiLayer };
            cgo.transform.SetParent(transform, false);
            _canvas = cgo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = cgo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Shrink;
            _canvasRect = (RectTransform)cgo.transform;
            var root = cgo.transform;

            Panel(root, "Map frame", MapX - 2, MapY - 2, MapSize + 4, MapSize + 4, new Color(0.22f, 0.23f, 0.27f));
            _mapRect = Box(root, "Map", MapX, MapY, MapSize, MapSize);
            _map = _mapRect.gameObject.AddComponent<RawImage>();
            _map.raycastTarget = false;
            _map.enabled = false;
            _pickH = PickBar(_mapRect, "Pick (across)", 15, 3);
            _pickV = PickBar(_mapRect, "Pick (up)", 3, 15);

            Panel(root, "Panel", PX - 4, 4, PW + 8, 712, PanelColour);
            _title = Label(root, "Title", PX, 4, PW, 44, 12, TextAnchor.UpperLeft, TextColour);
            for (int i = 0; i < FeatureSlots; i++)
            {
                float x = PX + (i % 4) * 138f, y = 50f + (i / 4) * 25f;
                var rt = Box(root, "Feature " + i, x, y, 134, 22);
                var slot = new FeatureSlot { Rt = rt, Bg = rt.gameObject.AddComponent<Image>() };
                slot.Bg.raycastTarget = false;
                slot.Text = Label(rt, "Text", 4, 0, 128, 22, 12, TextAnchor.MiddleLeft, TextColour);
                _featureSlots.Add(slot);
                _controls.Add(new Control { KeyFn = () => "feature:" + slot.Feature, Rt = rt, Live = () => slot.Feature != null && slot.Rt.gameObject.activeSelf, Click = () => SelectFeature(slot.Feature) });
            }

            // legend: the colour bar, the range, the sea, no data, the rim and the shore
            var bar = Box(root, "Colour bar", PX, 102, PW, 12);
            var barImg = bar.gameObject.AddComponent<RawImage>();
            barImg.raycastTarget = false;
            if (_gpu)
            {
                _barTex = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Viridis" };
                var px = new Color32[256];
                for (int i = 0; i < 256; i++) { WheelRender.Viridis(i / 255.0, out byte r, out byte g, out byte b); px[i] = new Color32(r, g, b, 255); }
                _barTex.SetPixels32(px);
                _barTex.Apply(false);
                barImg.texture = _barTex;
                _checkerTex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, name = "No data" };
                var a = new Color32(WheelRender.NoDataA[0], WheelRender.NoDataA[1], WheelRender.NoDataA[2], 255);
                var b2 = new Color32(WheelRender.NoDataB[0], WheelRender.NoDataB[1], WheelRender.NoDataB[2], 255);
                _checkerTex.SetPixels32(new[] { a, b2, b2, a });
                _checkerTex.Apply(false);
            }
            _legendLo = Label(root, "Low", PX, 115, PW / 2, 16, 12, TextAnchor.UpperLeft, TextColour);
            _legendHi = Label(root, "High", PX + PW / 2, 115, PW / 2, 16, 12, TextAnchor.UpperRight, TextColour);
            _seaSwatch = Panel(root, "Sea swatch", PX, 134, 26, 12, Color.clear);
            _seaSwatchText = Label(root, "Sea", PX + 32, 132, PW - 32, 16, 12, TextAnchor.UpperLeft, DimText);
            var checker = Box(root, "No data swatch", PX, 152, 26, 12);
            var checkerImg = checker.gameObject.AddComponent<RawImage>();
            checkerImg.raycastTarget = false;
            checkerImg.texture = _checkerTex;
            checkerImg.uvRect = new Rect(0, 0, 3, 1.5f);
            Label(root, "No data", PX + 32, 150, 150, 16, 12, TextAnchor.UpperLeft, DimText).text = "beyond the rim: no data";
            Panel(root, "Rim swatch", PX + 190, 156, 26, 4, Color.black);
            Label(root, "Rim", PX + 222, 150, 80, 16, 12, TextAnchor.UpperLeft, DimText).text = "the rim";
            for (int i = 0; i < 3; i++) Panel(root, "Shore dash " + i, PX + 300 + i * 10, 156, 6, 3, Color.white);
            Label(root, "Shore", PX + 334, 150, 216, 16, 12, TextAnchor.UpperLeft, DimText).text = "the shore (wheel_reach)";
            _legendNote = Label(root, "Legend note", PX, 168, PW, 30, 11, TextAnchor.UpperLeft, DimText);

            _readout = Label(root, "Readout", PX, 199, PW, 92, 12, TextAnchor.UpperLeft, TextColour);
            _viewLine = Label(root, "View", PX, 292, PW, 28, 11, TextAnchor.UpperLeft, DimText);

            string[] actions = { "whole-face", "outer-wheel", "undo", "reset-settings", "save", "load" };
            string[] actionText = { "Whole face (R)", "Outer wheel (O)", "Undo (Z)", "Reset settings", "Save", "Load" };
            Action[] actionDo = { WholeFace, OuterWheel, Undo, ResetSettings, Save, Load };
            float[] widths = { 104, 104, 70, 104, 68, 68 };
            float ax = PX;
            for (int i = 0; i < actions.Length; i++)
            {
                var rt = Box(root, "Action " + actions[i], ax, 322, widths[i] - 4, 22);
                rt.gameObject.AddComponent<Image>().color = ButtonColour;
                Label(rt, "Text", 0, 0, widths[i] - 4, 22, 12, TextAnchor.MiddleCenter, TextColour).text = actionText[i];
                var act = actionDo[i];
                string key = "action:" + actions[i];
                _controls.Add(new Control { KeyFn = () => key, Rt = rt, Live = () => true, Click = act });
                ax += widths[i];
            }
            for (int i = 0; i < Tabs.Length; i++)
            {
                string tab = Tabs[i];
                var rt = Box(root, "Tab " + tab, PX + i * 110f, 347, 106, 22);
                var img = rt.gameObject.AddComponent<Image>();
                _tabImages[tab] = img;
                _tabTexts[tab] = Label(rt, "Text", 0, 0, 106, 22, 12, TextAnchor.MiddleCenter, TextColour);
                _controls.Add(new Control { KeyFn = () => "tab:" + tab, Rt = rt, Live = () => true, Click = () => SelectTab(tab) });
            }
            _rowsArea = Box(root, "Rows", PX, RowsTop, PW, VisibleRows * RowH);
            for (int i = 0; i < VisibleRows; i++)
            {
                var r = Box(root, "Row " + i, PX, RowsTop + i * RowH, PW, RowH - 2);
                var slot = new RowSlot { Root = r };
                slot.Label = Label(r, "Label", 0, 0, 176, RowH - 2, 12, TextAnchor.MiddleLeft, DimText);
                slot.Field = Box(r, "Field", 180, 0, 300, RowH - 2);
                slot.FieldBg = slot.Field.gameObject.AddComponent<Image>();
                slot.FieldText = Label(slot.Field, "Text", 4, 0, 292, RowH - 2, 12, TextAnchor.MiddleLeft, TextColour);
                slot.FieldText.horizontalOverflow = HorizontalWrapMode.Overflow;
                slot.Minus = Box(r, "Minus", 484, 0, 30, RowH - 2);
                slot.MinusBg = slot.Minus.gameObject.AddComponent<Image>();
                slot.MinusBg.color = ButtonColour;
                slot.MinusText = Label(slot.Minus, "Text", 0, 0, 30, RowH - 2, 12, TextAnchor.MiddleCenter, TextColour);
                slot.MinusText.text = "-";
                slot.Plus = Box(r, "Plus", 517, 0, 33, RowH - 2);
                slot.PlusBg = slot.Plus.gameObject.AddComponent<Image>();
                slot.PlusBg.color = ButtonColour;
                slot.PlusText = Label(slot.Plus, "Text", 0, 0, 33, RowH - 2, 11, TextAnchor.MiddleCenter, TextColour);
                _rows.Add(slot);
                var s = slot;
                _controls.Add(new Control { KeyFn = () => s.Row == null ? "" : "field:" + s.Row.Path, Rt = s.Field, Live = () => s.Row != null && s.Field.gameObject.activeInHierarchy, Click = () => BeginEdit(s.Row.Path) });
                _controls.Add(new Control { KeyFn = () => s.Row == null ? "" : "minus:" + s.Row.Path, Rt = s.Minus, Live = () => s.Row != null && s.Minus.gameObject.activeInHierarchy, Click = () => Nudge(s.Row, -1) });
                _controls.Add(new Control { KeyFn = () => s.Row == null ? "" : "plus:" + s.Row.Path, Rt = s.Plus, Live = () => s.Row != null && s.Plus.gameObject.activeInHierarchy, Click = () => Nudge(s.Row, +1) });
            }
            _help = Label(root, "Help", PX, RowsTop + VisibleRows * RowH + 2, PW, 56, 11, TextAnchor.UpperLeft, DimText);
            _help.text = "Map: the wheel zooms at the pointer, drag pans, a click picks a place, right-click clears it. Keys: 1-8 or [ ] feature, R whole face, O outer wheel, arrows pan, +/- zoom, Z undo.\n" +
                         "Settings: click a value, type (it replaces the value), Enter applies, Esc drops; the view stays. -/+ nudge a number by a tenth. The wheel or PgUp/PgDn scrolls the list.";
            _status = Label(root, "Status", PX, 694, PW, 18, 12, TextAnchor.UpperLeft, GoodText);
            _status.horizontalOverflow = HorizontalWrapMode.Overflow;
            SetLayer(cgo.transform);
        }

        private void SetLayer(Transform t)
        {
            t.gameObject.layer = _uiLayer;
            foreach (Transform child in t) SetLayer(child);
        }

        private RectTransform PickBar(RectTransform parent, string name, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            var img = go.AddComponent<Image>();
            img.color = new Color(1f, 0.25f, 0.6f, 1f);
            img.raycastTarget = false;
            var outline = go.AddComponent<Outline>();
            outline.effectColor = Color.black;
            outline.effectDistance = new Vector2(1, -1);
            go.SetActive(false);
            return rt;
        }

        private static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        private static Image Panel(Transform parent, string name, float x, float y, float w, float h, Color colour)
        {
            var rt = Box(parent, name, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = colour;
            img.raycastTarget = false;
            return img;
        }

        private static Text Label(Transform parent, string name, float x, float y, float w, float h, int size, TextAnchor anchor, Color colour)
        {
            var rt = Box(parent, name, x, y, w, h);
            var text = rt.gameObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size;
            text.color = colour;
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }
    }
}
