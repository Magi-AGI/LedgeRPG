using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using LedgeRPG.Wheel;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Round 36 part B (the owner: "apply the worked features to the 3D planet rendering so we can see it projected onto the 3D
    /// planet"): the Ledge Wheel features painted on the scaled body's own drawn surface (launch with VoxelPlanetDemo.FlagArg,
    /// VoxelPlanetDemo.ScaledArg and FlagArg). Nothing of the terrain, the Ring or the sky changes:
    ///   - every face the demo drew on the NORTHERN face (its centre above the equatorial plane) gets one colour, from the same C#
    ///     sampler as the flat explorer (LedgeRPG.Wheel), asked at the face's centre in plan - seen from above the north pole, plan
    ///     x = world X, plan y = world Z, so a top-down view at heading 0 shows the explorer's picture (Ela's wedge up at
    ///     world_ela_deg 90) - with cell = the face's cube edge: the rendered detail, finer as the demo draws finer cubes;
    ///   - the colours are drawn on COPIES of the demo's own face quads (the same vertices, in the same place), by an unlit
    ///     vertex-colour shader that draws after the ground with a polygon offset (so it never fights the face it copies);
    ///   - the southern face is left as drawn (no data there: the Wheel is a northern layout; nothing is mirrored); a face beyond
    ///     the rim in plan is the explorer's no-data grey; land features draw their sea pale; the rim and the shore are marked as
    ///     the explorer marks them;
    ///   - each map is on its own scale (viridis over the values of the faces drawn now), as in the explorer.
    /// Settings come from the same file the explorer saves (WheelExplorer.ConfigArg, or the player's persistent data folder),
    /// re-read when the file changes; the explorer is the editor.
    /// Round 36 review: the pointer reads the face under it as that face is painted (its centre, not its cube's: a side face's
    /// centre is half a cube from its cube's), and says so when only a coarser ring's far ground is under it; the range falls back
    /// to all the drawn ground when the near ground has no value, and to "no value in view" when none has (never infinities); the
    /// panel is laid out in boxes that the text cannot run out of.
    public sealed class WheelSurfaceOverlay : MonoBehaviour
    {
        public const string FlagArg = "--wheel-overlay";
        /// Round 37 (the owner: "create a button to disable the 3D overlay, so we don't see that all the time"): the overlay is
        /// installed with the scaled cube planet and starts OFF; its on-screen button (bottom right) or G turns it on. This flag starts
        /// it on; NoOverlayArg leaves it out. Diagnostic runs (the cube planet's self-test, the border probe) leave it out unless
        /// FlagArg asks for it, so their screens are round 36's.
        public const string StartOnArg = "--wheel-overlay-on", NoOverlayArg = "--no-wheel-overlay";
        public const int OverlayLayer = 0;
        public const float ButtonWidth = 250f, ButtonHeight = 30f, PanelGap = 6f;

        // ------------------------------------------------------------------ what the self-test reads
        public bool Ready { get; private set; }
        public bool On { get; private set; }
        public string FeatureName { get; private set; }
        public WheelConfig Config { get; private set; }
        public string SettingsSource { get; private set; } = "";
        /// The settings file the overlay reads (and re-reads when it changes): the explorer's --wheel-config, or its default.
        public string SettingsPath => _settingsPath;
        public int Rebuilds { get; private set; }
        public int Recolours { get; private set; }
        public double LastSampleMs { get; private set; }
        public double LastMeshMs { get; private set; }
        public int NorthFaces { get; private set; }
        public int SouthFaces { get; private set; }
        public int NoDataFaces { get; private set; }
        public int SeaFaces { get; private set; }
        public int RimFaces { get; private set; }
        public int ShoreFaces { get; private set; }
        public int OverlayVertices { get; private set; }
        public double Low { get; private set; }
        public double High { get; private set; }
        public string Unit { get; private set; } = "";
        public bool SeaPale { get; private set; }
        /// Round 36 review: what the colour scale's ends were taken over: "near" (the finest ring's faces, the ground round the
        /// focus), "all" (every drawn northern face: the whole-world view, or the near ground had no value) or "none" (no drawn face
        /// has a value: all sea for a land feature, or beyond the rim) - then Low and High are NaN, the bar is hidden and the panel
        /// says "no value in view".
        public string RangeOver { get; private set; } = "none";
        /// The near ground had no value, so the range is all the drawn ground's.
        public bool RangeFellBack { get; private set; }
        public bool HasRange => RangeOver != "none";
        public string PanelText => _title == null ? "" : string.Join("\n", Array.ConvertAll(Labels(), t => t.text));
        public Canvas PanelCanvas => _canvas;
        public bool BarShown => _bar != null && _bar.enabled;
        public IReadOnlyList<MeshRenderer> OverlayRenderers => _overlayRenderers;
        public long ManagedBytesAfterLastRebuild { get; private set; }

        /// Round 36 review: what the pointer reads. OnFace: a face of the drawn finest ring is under it (the demo's pick), read at
        /// that face's centre with its cube's edge as the cell - exactly as the face is painted. Far: only a coarser ring's ground is
        /// under it (no reading: its colour is a coarser cube's). South: the face's centre is on or below the equator (no data).
        public struct Reading
        {
            public bool OnFace, Far, South, Ring, NoFace, HasValue;
            public int Level, X, Y, Z, Dir;
            public double PlanX, PlanY, Cell, Value;
            public byte Zone;
        }
        public Reading Pointer => _reading;
        /// How many times the pointer's value has been worked out: once each time the face under it (or the feature, or the
        /// settings) changes, not every frame.
        public int PointerSamples { get; private set; }

        /// The value this overlay painted on a drawn face (NaN where it painted none), for the self-test's same-place probes.
        public bool TryPainted(MeshRenderer terrain, int faceIndex, out double value, out Color32 colour)
        {
            value = double.NaN; colour = default;
            if (!_layers.TryGetValue(terrain, out var l) || l.FaceSlot == null || faceIndex < 0 || faceIndex >= l.FaceSlot.Length || l.FaceSlot[faceIndex] < 0) return false;
            int at = l.FaceSlot[faceIndex];
            value = _values[l.FirstValue + at];
            colour = l.C[4 * at];
            return true;
        }

        /// The centre of a drawn face (world metres): its cube's centre moved half a cube along the face's direction (VoxelFace.Dir:
        /// 0 +X, 1 -X, 2 +Y, 3 -Y, 4 +Z, 5 -Z), and the cube's edge. The overlay paints a face with the sampler at this point in plan
        /// (x = world X, y = world Z), cell = the edge; the pointer reads the face the same way.
        public static void FaceCentre(int level, int x, int y, int z, int dir, out double cx, out double cy, out double cz, out double e)
        {
            e = VoxelPlanet.CubeEdge(level);
            int dx = dir == 0 ? 1 : dir == 1 ? -1 : 0, dy = dir == 2 ? 1 : dir == 3 ? -1 : 0, dz = dir == 4 ? 1 : dir == 5 ? -1 : 0;
            cx = (x + 0.5 + 0.5 * dx) * e; cy = (y + 0.5 + 0.5 * dy) * e; cz = (z + 0.5 + 0.5 * dz) * e;
        }

        /// The value the overlay paints on a face, worked out again (main thread, one reused buffer): null beyond the rim.
        public double? ValueOfFace(int level, int x, int y, int z, int dir, out double planX, out double planY, out byte zone)
        {
            FaceCentre(level, x, y, z, dir, out planX, out double _, out planY, out double e);
            var f = Config.Feature(FeatureName);
            double? v = LedgeWheel.Feature(f, ColourValuesOf(f), planX, planY, e, Config, _pointerBuffer, out var where);
            zone = ZoneByte(where);
            return v;
        }

        private VoxelPlanetDemo _demo;
        private Material _mat;
        private string _settingsPath;
        private DateTime _settingsStamp;
        private float _nextSettingsCheck;
        private bool _dirtyColours = true;
        private sealed class Layer
        {
            public MeshRenderer Terrain, Mr;
            public IReadOnlyList<VoxelFace> Owners;
            public Mesh Mesh;
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Color32> C = new List<Color32>();
            public readonly List<int> T = new List<int>();
            public int[] FaceSlot;
            public int FirstValue, Count;
            public bool WasEnabled;
        }
        private readonly Dictionary<MeshRenderer, Layer> _layers = new Dictionary<MeshRenderer, Layer>();
        private readonly List<MeshRenderer> _overlayRenderers = new List<MeshRenderer>();
        private readonly List<Vector3> _terrainVerts = new List<Vector3>();
        private readonly List<int> _terrainTris = new List<int>();
        // per face of the northern face, this rebuild: its plan centre, cell, value and zone (reused, grown only)
        private double[] _px = new double[0], _py = new double[0], _cell = new double[0], _values = new double[0];
        private byte[] _zone = new byte[0];
        private int _faceCount;
        // the feature's colour values, worked out once a feature and settings (not every rebuild or reading)
        private double[] _colourValues;
        private WheelFeature _colourValuesFeature;
        private WheelConfig _colourValuesConfig;
        // the pointer's reading: recomputed only when what is under the pointer, the feature or the settings change
        private readonly LedgeWheel.WheelBuffer _pointerBuffer = new LedgeWheel.WheelBuffer();
        private Reading _reading;
        private int _readState = -1, _readLevel, _readX, _readY, _readZ, _readDir;
        private string _readFeature;
        private WheelConfig _readConfig;

        private Canvas _canvas;
        private RectTransform _panelBack;
        private Image _buttonBack;
        private Text _buttonText, _sitesText;
        private Text _title, _keys, _low, _high, _rangeNote, _keyLine, _northNote, _pointerText, _settings;
        private RawImage _bar;
        private Texture2D _barTex;
        private bool _panelDirty = true;
        private string _settingsShort = "";
        public const float PanelWidth = 500f, PanelHeight = 172f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            bool asked = Array.IndexOf(args, FlagArg) >= 0 || Array.IndexOf(args, StartOnArg) >= 0;
            bool planet = Array.IndexOf(args, VoxelPlanetDemo.FlagArg) >= 0 && Array.IndexOf(args, VoxelPlanetDemo.ScaledArg) >= 0;
            bool diagnostic = Array.Exists(args, a => a.StartsWith("--cube-selftest", StringComparison.Ordinal) || a.StartsWith("--border-probe", StringComparison.Ordinal));
            if (Array.IndexOf(args, NoOverlayArg) >= 0 || !(asked || (planet && !diagnostic))) return;
            var go = new GameObject(nameof(WheelSurfaceOverlay));
            DontDestroyOnLoad(go);
            go.AddComponent<WheelSurfaceOverlay>();
        }

        private void Start()
        {
            string[] args = Environment.GetCommandLineArgs();
            int ci = Array.IndexOf(args, WheelExplorer.ConfigArg);
            _settingsPath = ci >= 0 && ci + 1 < args.Length ? args[ci + 1] : Path.Combine(Application.persistentDataPath, "ledge-wheel-settings.json");
            LoadSettings(true);
            FeatureName = Config.Features[0].Key;
            var shader = Resources.Load<Shader>("LedgeRPG/WheelOverlay");
            if (shader == null) UnityEngine.Debug.LogError("[WheelSurfaceOverlay] the overlay shader is not in the build (Resources/LedgeRPG/WheelOverlay)");
            _mat = new Material(shader != null ? shader : Shader.Find("Hidden/InternalErrorShader")) { name = "Wheel overlay" };
            BuildPanel();
            On = Array.IndexOf(args, StartOnArg) >= 0;
            _dirtyColours = true; _panelDirty = true;
            VoxelPlanetDemo.PointerOverControls = PointerOverControls;
        }

        private void OnDestroy()
        {
            if (VoxelPlanetDemo.PointerOverControls == (Func<Vector2, bool>)PointerOverControls) VoxelPlanetDemo.PointerOverControls = null;
        }

        // ------------------------------------------------------------------ round 37: fly to a continent (J, Shift+J)

        /// The first-tier wheel (continent) last flown to with J (0..11, its world sector's colour), or -1.
        public int Site { get; private set; } = -1;
        public const int SiteZoom = 21;
        private PlanetGeography _sitesGeo;

        /// "Wim (Metal)": a first-tier wheel's colour and its element (from the settings' ELEMENTS).
        public string SiteName(int j)
        {
            if (j < 0 || j >= Config.Names.Count) return "";
            string name = Config.Names[j];
            foreach (var e in Config.Elements) if (e.Value.Contains(name)) return name + " (" + e.Key + ")";
            return name;
        }

        /// The view flies to first-tier wheel j's centre on the lifted ground at camera level SiteZoom (the camera's heading and tilt
        /// are kept; the unit does not move). The wheels' places are the Wheel's own, with or without the geography.
        public void JumpToSite(int j)
        {
            var p = _demo.Planet;
            var g = p.Geo ?? (_sitesGeo ?? (_sitesGeo = new PlanetGeography()));
            j = ((j % 12) + 12) % 12;
            g.AnchorCentre(j, out double x, out double z);
            double r = Math.Min(Math.Sqrt(x * x + z * z), p.Lens.RimRadius);
            var p0 = new OVec(x, p.SurfaceHeight(r), z);
            // round 37 review: on the drawn ground at the site level's cubes (level 17 at k 21), straight above the wheel's centre
            _demo.SetFocus(_demo.OnLiftedGround(17, p0, out var ground) ? ground : p0);
            _demo.SetZoom(SiteZoom);
            Site = j;
            _panelDirty = true;
        }

        // ------------------------------------------------------------------ round 37: the on-screen button

        /// How many times the button has been clicked (for the self-test).
        public int ButtonClicks { get; private set; }
        public string ButtonText => _buttonText != null ? _buttonText.text : "";
        public string SitesText => _sitesText != null ? _sitesText.text : "";

        /// The button's and (when the overlay is on) the panel's rectangles in screen pixels: the canvas's own pixel rectangle (the
        /// screen, or the camera's when the canvas is drawn by a camera) and its scale, both anchored at its bottom right.
        public Rect ButtonScreenRect
        {
            get
            {
                var pr = _canvas != null ? _canvas.pixelRect : new Rect(0, 0, Screen.width, Screen.height);
                float sf = _canvas != null ? _canvas.scaleFactor : 1f;
                return new Rect(pr.xMax - (8f + ButtonWidth) * sf, pr.yMin + 8f * sf, ButtonWidth * sf, ButtonHeight * sf);
            }
        }

        public Rect PanelScreenRect
        {
            get
            {
                var pr = _canvas != null ? _canvas.pixelRect : new Rect(0, 0, Screen.width, Screen.height);
                float sf = _canvas != null ? _canvas.scaleFactor : 1f;
                return new Rect(pr.xMax - (8f + PanelWidth) * sf, pr.yMin + (8f + ButtonHeight + PanelGap) * sf, PanelWidth * sf, PanelHeight * sf);
            }
        }

        /// The demo asks this before it picks or orders: a pointer over the button, or over the panel while it shows, is the controls'.
        /// Round 37 review: the continent strip (left of the button) is a control too - a click on it flies to the next continent, as J.
        public Rect SitesScreenRect
        {
            get
            {
                var pr = _canvas != null ? _canvas.pixelRect : new Rect(0, 0, Screen.width, Screen.height);
                float sf = _canvas != null ? _canvas.scaleFactor : 1f;
                return new Rect(pr.xMax - (8f + ButtonWidth + 8f + SitesWidth) * sf, pr.yMin + 8f * sf, SitesWidth * sf, ButtonHeight * sf);
            }
        }
        public const float SitesWidth = 300f;
        public int SitesClicks { get; private set; }

        public bool PointerOverControls(Vector2 screen)
        {
            if (_canvas == null || !_canvas.enabled) return false;
            if (ButtonScreenRect.Contains(screen) || SitesScreenRect.Contains(screen)) return true;
            return On && _panelBack != null && _panelBack.gameObject.activeSelf && PanelScreenRect.Contains(screen);
        }

        private void HandleButton()
        {
            var mouse = Mouse.current;
            if (mouse == null || _canvas == null || !_canvas.enabled) return;
            if (mouse.leftButton.wasPressedThisFrame && ButtonScreenRect.Contains(mouse.position.ReadValue()))
            {
                ButtonClicks++;
                SetOn(!On);
            }
            else if (mouse.leftButton.wasPressedThisFrame && SitesScreenRect.Contains(mouse.position.ReadValue()))
            {
                SitesClicks++;
                JumpToSite(Site + 1);
            }
        }

        private void LoadSettings(bool first)
        {
            // the panel shows the file's name only (the whole path is in SettingsSource, for the reports)
            string name = Path.GetFileName(_settingsPath);
            if (File.Exists(_settingsPath))
            {
                var loaded = WheelConfig.FromJson(File.ReadAllText(_settingsPath), out string error);
                _settingsStamp = File.GetLastWriteTimeUtc(_settingsPath);
                if (loaded != null) { Config = loaded; SettingsSource = "settings from " + _settingsPath; _settingsShort = "settings: " + name + ", the explorer's file (re-read when it is saved)"; }
                else
                {
                    if (Config == null) Config = WheelConfig.Reference();
                    SettingsSource = "could not read " + _settingsPath + ": " + error + " (kept the settings before)";
                    _settingsShort = "settings: could not read " + name + " (kept the settings before): " + error;
                }
            }
            else
            {
                Config = WheelConfig.Reference();
                SettingsSource = "the reference program's own settings (no file at " + _settingsPath + ")";
                _settingsShort = "settings: the reference program's own (no explorer settings file yet)";
                _settingsStamp = default;
            }
            if (!first && Config.Feature(FeatureName) == null) FeatureName = Config.Features[0].Key;
            _dirtyColours = true;
            _panelDirty = true;
        }

        private void Update()
        {
            if (_demo == null) { _demo = FindAnyObjectByType<VoxelPlanetDemo>(); if (_demo == null) return; }
            if (!_demo.Ready || _demo.Planet == null || !_demo.Planet.Procedural) return;
            long probeStart = VoxelFrameProbe.Now; // round 38 review: this script's time in the frame record (it is outside the demo's phases)
            if (Time.unscaledTime >= _nextSettingsCheck)
            {
                _nextSettingsCheck = Time.unscaledTime + 1f;
                var stamp = File.Exists(_settingsPath) ? File.GetLastWriteTimeUtc(_settingsPath) : default;
                if (stamp != _settingsStamp) LoadSettings(false);
            }
            HandleKeys();
            HandleButton();
            Refresh();
            RefreshPanel();
            Ready = true;
            VoxelFrameProbe.External(VoxelFrameProbe.MsSince(probeStart));
        }

        // Keys checked against the cube planet's own (VoxelPlanetDemo: W A S D, Q E, Page Up/Down, R, F, L, H, C, V, Esc, Enter; the
        // mouse buttons and wheel): G, [ ] and the digits 1-9 are free there.
        private void HandleKeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb[Key.G].wasPressedThisFrame) SetOn(!On);
            if (kb[Key.J].wasPressedThisFrame) JumpToSite(Site + ((kb[Key.LeftShift].isPressed || kb[Key.RightShift].isPressed) ? -1 : 1));
            if (kb[Key.RightBracket].wasPressedThisFrame) Step(+1);
            if (kb[Key.LeftBracket].wasPressedThisFrame) Step(-1);
            for (int i = 0; i < 9 && i < Config.Features.Count; i++)
                if (kb[Key.Digit1 + i].wasPressedThisFrame) Select(Config.Features[i].Key);
        }

        public void SetOn(bool on) { On = on; foreach (var mr in _overlayRenderers) if (mr != null) mr.enabled = false; _dirtyColours = true; _panelDirty = true; }

        public void Step(int by)
        {
            int n = Config.Features.Count, i = Config.Features.FindIndex(f => f.Key == FeatureName);
            Select(Config.Features[((i + by) % n + n) % n].Key);
        }

        public void Select(string name)
        {
            if (Config.Feature(name) == null || name == FeatureName) return;
            FeatureName = name;
            _dirtyColours = true;
            _panelDirty = true;
        }

        private double[] ColourValuesOf(WheelFeature f)
        {
            if (!ReferenceEquals(f, _colourValuesFeature) || !ReferenceEquals(Config, _colourValuesConfig) || _colourValues == null)
            {
                _colourValues = LedgeWheel.ColourValues(f.Elements, Config);
                _colourValuesFeature = f; _colourValuesConfig = Config;
            }
            return _colourValues;
        }

        private static byte ZoneByte(LedgeWheel.Zone z) => z == LedgeWheel.Zone.Wheels ? WheelRender.ZoneWheels : z == LedgeWheel.Zone.Sea ? WheelRender.ZoneSea : WheelRender.ZoneOff;

        // ------------------------------------------------------------------ following the demo's drawn ground

        private readonly List<MeshRenderer> _terrain = new List<MeshRenderer>();

        private void Refresh()
        {
            _terrain.Clear();
            foreach (var mr in _demo.FineRenderers) _terrain.Add(mr);
            foreach (var mr in _demo.CoarseRenderers) _terrain.Add(mr);
            bool changed = _dirtyColours;
            foreach (var mr in _terrain)
            {
                var owners = _demo.FaceOwners(mr);
                if (!_layers.TryGetValue(mr, out var l)) { _layers[mr] = l = NewLayer(mr); changed = true; }
                if (!ReferenceEquals(l.Owners, owners) || l.WasEnabled != mr.enabled) changed = true;
            }
            if (changed && On) Rebuild();
            foreach (var kv in _layers) kv.Value.Mr.enabled = On && kv.Key.enabled && kv.Value.Count > 0;
        }

        private Layer NewLayer(MeshRenderer terrain)
        {
            var go = new GameObject("Wheel overlay of " + terrain.name);
            go.transform.SetParent(terrain.transform, false);
            go.layer = terrain.gameObject.layer;
            var mf = go.AddComponent<MeshFilter>();
            var mesh = new Mesh { name = go.name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.MarkDynamic();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.enabled = false;
            _overlayRenderers.Add(mr);
            return new Layer { Terrain = terrain, Mr = mr, Mesh = mesh, Count = 0 };
        }

        private void Rebuild()
        {
            _dirtyColours = false;
            _panelDirty = true;
            var f = Config.Feature(FeatureName);
            if (f == null) return;
            var watch = Stopwatch.StartNew();
            // 1. the northern faces' plan centres, over every terrain renderer drawn now (the finest ring's first)
            _faceCount = 0;
            int south = 0, fineCount = 0;
            int fineRenderers = 0;
            foreach (var _ in _demo.FineRenderers) fineRenderers++;
            int layerIndex = 0;
            foreach (var mr in _terrain)
            {
                if (layerIndex++ == fineRenderers) fineCount = _faceCount;
                var l = _layers[mr];
                l.Owners = _demo.FaceOwners(mr);
                l.WasEnabled = mr.enabled;
                l.FirstValue = _faceCount;
                l.Count = 0;
                if (!mr.enabled || l.Owners == null) { l.FaceSlot = null; continue; }
                if (l.FaceSlot == null || l.FaceSlot.Length < l.Owners.Count) l.FaceSlot = new int[Math.Max(l.Owners.Count, 16)];
                for (int i = 0; i < l.Owners.Count; i++)
                {
                    var face = l.Owners[i];
                    FaceCentre(face.Level, face.X, face.Y, face.Z, face.Dir, out double cx, out double cy, out double cz, out double e);
                    // the southern face: left as drawn (round 37: a face ON the equator plane belongs to the side it faces: +Y is northern)
                    if (cy < 0.0 || (cy == 0.0 && face.Dir != 2)) { l.FaceSlot[i] = -1; south++; continue; }
                    Grow(_faceCount + 1);
                    _px[_faceCount] = cx; _py[_faceCount] = cz; _cell[_faceCount] = e;
                    l.FaceSlot[i] = l.Count++;
                    _faceCount++;
                }
            }
            // 2. the feature at each, in parallel, one wheel buffer a thread
            var config = Config;
            var v = ColourValuesOf(f);
            int n = _faceCount;
            var px = _px; var py = _py; var cell = _cell; var values = _values; var zone = _zone;
            Parallel.For(0, n, () => new LedgeWheel.WheelBuffer(), (i, state, buf) =>
            {
                double? value = LedgeWheel.Feature(f, v, px[i], py[i], cell[i], config, buf, out var z);
                values[i] = value ?? double.NaN;
                zone[i] = ZoneByte(z);
                return buf;
            }, _ => { });
            LastSampleMs = watch.Elapsed.TotalMilliseconds;
            // 3. this view's own range, as the explorer's: the finest ring's faces (the ground round the focus; at the whole-world
            //    view the whole body), so a near view is not washed out by the far rings (farther values past it take the scale's
            //    end colours). Round 36 review: when the near ground has no value (all sea for a land feature, or beyond the rim) the
            //    range is every drawn face's; when no face has one there is no range (Low and High NaN; never the untouched
            //    infinities), and no face needs a scale colour then (each is sea, beyond the rim, rim or shore).
            if (fineRenderers >= _terrain.Count) fineCount = _faceCount;
            int rangeCount = fineCount > 0 ? fineCount : n;
            SeaPale = f.InSea.HasValue;
            RangeOf(rangeCount, out double lo, out double hi);
            RangeOver = rangeCount >= n ? "all" : "near";
            RangeFellBack = false;
            if (!(hi >= lo) && rangeCount < n) { RangeOf(n, out lo, out hi); RangeOver = "all"; RangeFellBack = true; }
            if (!(hi >= lo)) { RangeOver = "none"; lo = hi = double.NaN; }
            Low = lo; High = hi; Unit = f.Unit;
            double span = hi > lo ? hi - lo : 1.0;
            var L = config.Layout;
            double rim = L.RimM, reach = rim * L.WheelReach;
            int noData = 0, sea = 0, rimFaces = 0, shore = 0;
            // 4. the meshes: copies of the drawn quads, one colour a face
            var meshWatch = Stopwatch.StartNew();
            int verts = 0;
            foreach (var mr in _terrain)
            {
                var l = _layers[mr];
                l.V.Clear(); l.C.Clear(); l.T.Clear();
                if (l.Count == 0 || l.FaceSlot == null) { l.Mesh.Clear(); continue; }
                var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
                mesh.GetVertices(_terrainVerts);
                mesh.GetTriangles(_terrainTris, 0);
                for (int i = 0; i < l.Owners.Count; i++)
                {
                    int slot = l.FaceSlot[i];
                    if (slot < 0) continue;
                    int at = l.FirstValue + slot;
                    if (4 * i + 3 >= _terrainVerts.Count) break;   // a mesh not yet matching its record
                    double d = LedgeWheel.Hypot(px[at], py[at]), e = cell[at];
                    Color32 c;
                    if (Math.Abs(d - rim) <= 0.75 * e) { c = new Color32(WheelRender.RimRgb[0], WheelRender.RimRgb[1], WheelRender.RimRgb[2], 255); rimFaces++; }
                    else if (Math.Abs(d - reach) <= 0.6 * e && ((long)Math.Floor(Math.Atan2(py[at], px[at]) * reach / (6.0 * e)) & 1) == 0) { c = new Color32(WheelRender.ShoreRgb[0], WheelRender.ShoreRgb[1], WheelRender.ShoreRgb[2], 255); shore++; }
                    else if (zone[at] == WheelRender.ZoneOff) { c = new Color32(WheelRender.NoDataA[0], WheelRender.NoDataA[1], WheelRender.NoDataA[2], 255); noData++; }
                    else if (SeaPale && zone[at] == WheelRender.ZoneSea) { c = new Color32(WheelRender.SeaRgb[0], WheelRender.SeaRgb[1], WheelRender.SeaRgb[2], 255); sea++; }
                    else { WheelRender.Viridis((values[at] - lo) / span, out byte r, out byte g, out byte b); c = new Color32(r, g, b, 255); } // beyond the near range: the ends of the scale
                    for (int q = 0; q < 4; q++) { l.V.Add(_terrainVerts[4 * i + q]); l.C.Add(c); }
                }
                // the drawn triangles of the copied faces, whatever their number a face (face i owns vertices 4i..4i+3)
                for (int t = 0; t + 2 < _terrainTris.Count; t += 3)
                {
                    int face = _terrainTris[t] / 4;
                    if (face >= l.Owners.Count || l.FaceSlot[face] < 0) continue;
                    int b0 = 4 * l.FaceSlot[face] - 4 * face;
                    l.T.Add(_terrainTris[t] + b0); l.T.Add(_terrainTris[t + 1] + b0); l.T.Add(_terrainTris[t + 2] + b0);
                }
                l.Mesh.Clear();
                l.Mesh.SetVertices(l.V);
                l.Mesh.SetColors(l.C);
                l.Mesh.SetTriangles(l.T, 0, true);
                verts += l.V.Count;
            }
            LastMeshMs = meshWatch.Elapsed.TotalMilliseconds;
            NorthFaces = n; SouthFaces = south; NoDataFaces = noData; SeaFaces = sea; RimFaces = rimFaces; ShoreFaces = shore; OverlayVertices = verts;
            Rebuilds++;
            ManagedBytesAfterLastRebuild = GC.GetTotalMemory(false);
        }

        /// The lowest and highest value over the first `count` faces of this rebuild that carry one on the scale (not beyond the rim;
        /// not the sea of a land feature); lo > hi when none does.
        private void RangeOf(int count, out double lo, out double hi)
        {
            lo = double.PositiveInfinity; hi = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                if (_zone[i] == WheelRender.ZoneOff || (SeaPale && _zone[i] == WheelRender.ZoneSea)) continue;
                double v = _values[i];
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
        }

        private void Grow(int need)
        {
            if (_px.Length >= need) return;
            int size = Math.Max(need, _px.Length * 2 + 1024);
            Array.Resize(ref _px, size); Array.Resize(ref _py, size); Array.Resize(ref _cell, size); Array.Resize(ref _values, size); Array.Resize(ref _zone, size);
        }

        // ------------------------------------------------------------------ the pointer's reading

        /// What is under the pointer now (the demo's pick), read as the overlay paints it - only when that changes.
        private void ReadPointer()
        {
            var cube = _demo.HoverCube;
            int dir = _demo.HoverDir;
            // 0 nothing under it; 1 a face of the finest ring; 2 a coarser ring's far ground; 3 the Ring; 4 a finest-ring cube with no
            // face entered (the ray began inside the ground)
            int state = _demo.HoverOnRing ? 3 : !cube.HasValue ? 0 : cube.Value.level != _demo.DrawnLevel ? 2 : dir >= 0 ? 1 : 4;
            int level = cube?.level ?? 0, x = cube?.x ?? 0, y = cube?.y ?? 0, z = cube?.z ?? 0;
            if (state == _readState && level == _readLevel && x == _readX && y == _readY && z == _readZ && dir == _readDir &&
                FeatureName == _readFeature && ReferenceEquals(Config, _readConfig)) return;
            _readState = state; _readLevel = level; _readX = x; _readY = y; _readZ = z; _readDir = dir; _readFeature = FeatureName; _readConfig = Config;
            _panelDirty = true;
            var r = new Reading { Ring = state == 3, Far = state == 2, NoFace = state == 4, Level = level, X = x, Y = y, Z = z, Dir = dir, Value = double.NaN };
            if (state == 1)
            {
                r.OnFace = true;
                FaceCentre(level, x, y, z, dir, out double _, out double cy, out double _, out double e);
                r.Cell = e;
                if (cy < 0.0 || (cy == 0.0 && dir != 2)) r.South = true;
                else
                {
                    double? v = ValueOfFace(level, x, y, z, dir, out r.PlanX, out r.PlanY, out r.Zone);
                    PointerSamples++;
                    r.HasValue = v.HasValue;
                    if (v.HasValue) r.Value = v.Value;
                }
            }
            _reading = r;
        }

        // ------------------------------------------------------------------ the panel (bottom right; the demo's HUD is top and bottom left)

        private static readonly Color TextColour = Color.white, DimText = new Color(0.78f, 0.80f, 0.84f, 1f);

        private void BuildPanel()
        {
            var cgo = new GameObject("Wheel overlay panel");
            cgo.transform.SetParent(transform, false);
            _canvas = cgo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 5;
            cgo.AddComponent<CanvasScaler>();
            // round 37: the button (always shown with the HUD), the panel above it (shown while the overlay is on)
            var btn = new GameObject("Wheel overlay button", typeof(RectTransform)).GetComponent<RectTransform>();
            btn.SetParent(cgo.transform, false);
            btn.anchorMin = btn.anchorMax = btn.pivot = new Vector2(1, 0);
            btn.anchoredPosition = new Vector2(-8, 8);
            btn.sizeDelta = new Vector2(ButtonWidth, ButtonHeight);
            _buttonBack = btn.gameObject.AddComponent<Image>();
            _buttonBack.raycastTarget = false;
            var btt = new GameObject("Text", typeof(RectTransform)).GetComponent<RectTransform>();
            btt.SetParent(btn, false);
            btt.anchorMin = Vector2.zero; btt.anchorMax = Vector2.one; btt.offsetMin = new Vector2(6, 2); btt.offsetMax = new Vector2(-6, -2);
            _buttonText = btt.gameObject.AddComponent<Text>();
            _buttonText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _buttonText.fontSize = 13;
            _buttonText.alignment = TextAnchor.MiddleCenter;
            _buttonText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _buttonText.verticalOverflow = VerticalWrapMode.Truncate;
            _buttonText.raycastTarget = false;
            // the continent line, left of the button (J flies the view to the next first-tier wheel)
            var srt = new GameObject("Sites", typeof(RectTransform)).GetComponent<RectTransform>();
            srt.SetParent(cgo.transform, false);
            srt.anchorMin = srt.anchorMax = srt.pivot = new Vector2(1, 0);
            srt.anchoredPosition = new Vector2(-8 - ButtonWidth - 8, 8);
            srt.sizeDelta = new Vector2(SitesWidth, ButtonHeight);
            var sbg = srt.gameObject.AddComponent<Image>();
            sbg.color = new Color(0f, 0f, 0f, 0.55f);
            sbg.raycastTarget = false;
            var stt = new GameObject("Text", typeof(RectTransform)).GetComponent<RectTransform>();
            stt.SetParent(srt, false);
            stt.anchorMin = Vector2.zero; stt.anchorMax = Vector2.one; stt.offsetMin = new Vector2(6, 2); stt.offsetMax = new Vector2(-6, -2);
            _sitesText = stt.gameObject.AddComponent<Text>();
            _sitesText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _sitesText.fontSize = 12;
            _sitesText.color = Color.white;
            _sitesText.alignment = TextAnchor.MiddleCenter;
            _sitesText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _sitesText.verticalOverflow = VerticalWrapMode.Truncate;
            _sitesText.raycastTarget = false;
            var bg = new GameObject("Back", typeof(RectTransform)).GetComponent<RectTransform>();
            bg.SetParent(cgo.transform, false);
            bg.anchorMin = bg.anchorMax = bg.pivot = new Vector2(1, 0);
            bg.anchoredPosition = new Vector2(-8, 8 + ButtonHeight + PanelGap);
            bg.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            _panelBack = bg;
            var img = bg.gameObject.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.6f);
            img.raycastTarget = false;
            // round 36 review: each line in its own box, the colour bar in its own row with the low and high under it (the text could
            // not run into the bar, nor wrap out of its box: a self-test check reads PanelFits)
            const float X = 10, W = PanelWidth - 20;
            _title = Label(bg, "Title", X, 6, 300, 16, 12, TextAnchor.UpperLeft, TextColour);
            _keys = Label(bg, "Keys", X + 300, 7, W - 300, 16, 11, TextAnchor.UpperRight, DimText);
            var barRt = Box(bg, "Viridis", X, 26, W, 10);
            _bar = barRt.gameObject.AddComponent<RawImage>();
            _bar.raycastTarget = false;
            _barTex = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Viridis" };
            var colours = new Color32[256];
            for (int i = 0; i < 256; i++) { WheelRender.Viridis(i / 255.0, out byte r, out byte g, out byte b); colours[i] = new Color32(r, g, b, 255); }
            _barTex.SetPixels32(colours);
            _barTex.Apply(false);
            _bar.texture = _barTex;
            _low = Label(bg, "Low", X, 38, W / 2 - 2, 16, 12, TextAnchor.UpperLeft, TextColour);
            _high = Label(bg, "High", X + W / 2 + 2, 38, W / 2 - 2, 16, 12, TextAnchor.UpperRight, TextColour);
            _rangeNote = Label(bg, "Range note", X, 55, W, 15, 11, TextAnchor.UpperLeft, DimText);
            _keyLine = Label(bg, "Key", X, 70, W, 15, 11, TextAnchor.UpperLeft, DimText);
            _northNote = Label(bg, "North note", X, 85, W, 15, 11, TextAnchor.UpperLeft, DimText);
            _pointerText = Label(bg, "Pointer", X, 102, W, 34, 12, TextAnchor.UpperLeft, TextColour);
            _settings = Label(bg, "Settings", X, 138, W, 28, 11, TextAnchor.UpperLeft, DimText);
        }

        private static RectTransform Box(RectTransform parent, string name, float x, float y, float w, float h)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        private static Text Label(RectTransform parent, string name, float x, float y, float w, float h, int size, TextAnchor anchor, Color colour)
        {
            var t = Box(parent, name, x, y, w, h).gameObject.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = size;
            t.color = colour;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;     // never wider than its box
            t.verticalOverflow = VerticalWrapMode.Truncate;     // never taller (PanelFits checks nothing is cut)
            t.raycastTarget = false;
            return t;
        }

        private Text[] Labels() => new[] { _title, _keys, _low, _high, _rangeNote, _keyLine, _northNote, _pointerText, _settings };

        /// Round 36 review (the panel's text ran into the colour bar and wrapped out of place): every line's text fits its own box at
        /// the box's width (its wrapped height no more than the box's), and no two boxes - the bar's included - overlap.
        public bool PanelFits(out string detail)
        {
            var sb = new StringBuilder();
            bool ok = true;
            var boxes = new List<(string name, Rect r)>();
            foreach (var t in Labels())
            {
                var rt = t.rectTransform;
                var r = new Rect(rt.anchoredPosition.x, -rt.anchoredPosition.y, rt.sizeDelta.x, rt.sizeDelta.y);
                if (string.IsNullOrEmpty(t.text)) continue;
                boxes.Add((t.name, r));
                float need = t.preferredHeight;
                sb.Append($"{t.name} {need:0.#}/{r.height:0} px; ");
                if (need > r.height + 0.5f) { ok = false; sb.Append($"[{t.name} does not fit: '{t.text}'] "); }
            }
            if (_bar.enabled) { var br = _bar.rectTransform; boxes.Add(("bar", new Rect(br.anchoredPosition.x, -br.anchoredPosition.y, br.sizeDelta.x, br.sizeDelta.y))); }
            for (int i = 0; i < boxes.Count; i++)
                for (int j = i + 1; j < boxes.Count; j++)
                    if (boxes[i].r.Overlaps(boxes[j].r)) { ok = false; sb.Append($"[{boxes[i].name} overlaps {boxes[j].name}] "); }
            detail = sb.ToString().TrimEnd();
            return ok;
        }

        private static string V(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
        private static string Km(double m) => (m / 1000.0).ToString("#,0", CultureInfo.InvariantCulture);

        private void RefreshPanel()
        {
            if (_title == null) return;
            _canvas.enabled = _demo.HudShown;                                  // H hides the overlay's panel with the demo's own HUD
            ReadPointer();
            if (!_panelDirty) return;
            _panelDirty = false;
            var f = Config.Feature(FeatureName);
            int keys = Math.Min(9, Config.Features.Count);
            _buttonText.text = On ? "Wheel overlay: ON  (click, or G)" : "Wheel overlay: OFF  (click, or G)";
            _buttonText.color = On ? Color.black : Color.white;
            _buttonBack.color = On ? new Color(0.55f, 0.86f, 0.80f, 0.95f) : new Color(0.08f, 0.09f, 0.11f, 0.80f);
            _panelBack.gameObject.SetActive(On);
            _sitesText.text = Site < 0 ? "Click or J: fly to a continent (Shift+J back)" : $"{SiteName(Site)}: click or J next, Shift+J back";
            _title.text = On ? $"Wheel overlay ON: {FeatureName} [{f.Unit}]" : "Wheel overlay OFF";
            _keys.text = On ? $"G off; [ ] or 1-{keys}: feature" : "G on";
            _bar.enabled = On && HasRange;
            _low.text = On && HasRange ? $"low {V(Low)} [{Unit}]" : "";
            _high.text = On && HasRange ? $"high {V(High)} [{Unit}]" : "";
            _rangeNote.text = !On ? "" : RangeOver == "none" ? "no value in view: every drawn face is sea (a land feature) or beyond the rim"
                : RangeFellBack ? "the near ground has no value here: the range of all the drawn ground"
                : RangeOver == "near" ? "the near ground's range (the finest ring); farther ground takes the end colours"
                : "the range of all the drawn ground";
            _keyLine.text = !On ? "" : (SeaPale ? $"sea pale ({V(LedgeWheel.SeaValue(f) ?? 0)} at sea)" : "sea coloured") + "; beyond the rim grey; rim black; shore white dashes";
            _northNote.text = On ? "The northern face only: the southern face is left as drawn (no data)." : "";
            var r = _reading;
            string face = "";
            if (r.OnFace) { VoxelMesh.Normal(r.Dir, out int nx, out int ny, out int nz); face = VoxelPlanetDemo.FaceName(nx, ny, nz); }
            _pointerText.text = r.Ring ? "Pointer: the Ring (nothing read)"
                : r.Far ? "Pointer: far ground (a coarser ring, past the finest): no reading; pan or zoom in to read it"
                : r.NoFace ? "Pointer: no face to read here (inside the ground)"
                : !r.OnFace ? "Pointer: off the ground"
                : r.South ? "Pointer: the southern face: no data (the Wheel maps the northern face only)"
                : r.HasValue ? $"Pointer: {FeatureName} = {V(r.Value)} [{f.Unit}] at plan ({Km(r.PlanX)}, {Km(r.PlanY)}) km, the {face} of a {(r.Cell / 1000).ToString("#,0.#", CultureInfo.InvariantCulture)} km cube"
                : $"Pointer: beyond the Wheel's rim at plan ({Km(r.PlanX)}, {Km(r.PlanY)}) km: no data";
            _settings.text = _settingsShort;
        }
    }
}
