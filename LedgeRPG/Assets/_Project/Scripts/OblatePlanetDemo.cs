using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Round 26 (owner: "continue with the build ... a new demo that incorporates my previous feedback"; round 25: "we want the
    /// globe itself to be navigable with the same sort of block-based structure and hex-based structure"): the walkable oblate
    /// planet, playable. OPT-IN: BrickChunkBootstrap adds this component, and builds nothing of the flat board, only when the
    /// player is launched with FlagArg; without it nothing here exists and every other path is exactly as before.
    ///   - THE PLANET (OblatePlanetGraph, pure C#): round 25's walking-distance caps, the belt, the two seam tables. PROVISIONAL
    ///     shape (c/a 0.3, equatorial radius 100 cubes), labelled on the HUD.
    ///   - ONE TILE PER CHUNK: every displayed space is one chunk address, the tile the clicks pick (Pick casts against the very
    ///     triangles drawn). Inside each part it is today's hexagon; at x1 thin lines on it mark its 2 x 2 cube footprint (round 26
    ///     review: only a footprint; the cubes themselves are not drawn or stored one by one yet). Seam tiles (5, 7 or 8 sides) are
    ///     tinted blue; the belt is green, the caps sand.
    ///   - THE LOOP (the flat demo's controls, kept): the unit starts selected; hovering a hex previews the cheapest route and its
    ///     cost (white: this turn, red: later turns); a left click commits it and the unit walks this turn's part, step by step
    ///     along real links, standing on the ground's own up the whole way (local down); Enter ends the turn and walks on; Esc or a
    ///     right-click drops the order. Costs: a lattice step 1.0 as today, a seam step its length along the surface (PROVISIONAL).
    ///   - THE VIEW (never a game action: every view input goes through OblateController's economy guard): the wheel zooms x1..x128
    ///     (up in, down out), a middle-drag, Q/E and Page Up/Down turn and tilt, W/A/S/D pan, F centres on the unit, R returns to
    ///     the start view, H hides the panels. The start view is reproducible: the unit on N(0,46), three steps from the north
    ///     seam; the view centred on the seam, looking north at the unit with the belt below (StartViewFocus, StartTiltDeg, x2).
    ///   - NOT YET: terrain, floors, encounters, coarse cells (every zoom shows and selects the same fine chunks), live mode,
    ///     the cutaway. Renderer and ray-tracing choices are deferred: tiles are plain meshes; Unity's per-mesh frustum culling is
    ///     the only culling (provisional).
    [DefaultExecutionOrder(100)]
    public sealed class OblatePlanetDemo : MonoBehaviour
    {
        public const string FlagArg = "--oblate-planet";
        /// The start cell (three steps from the north seam) and the suggested belt destination two rows in (6 steps, 6.4).
        public static readonly OblateCellId StartId = new OblateCellId(OblateRegion.North, 0, 46);
        public static readonly OblateCellId SuggestedDestinationId = new OblateCellId(OblateRegion.Belt, 78, 2);
        /// The start view's focus: the middle of the leg's seam step, N(0,49) (the last cap hex) -> E(77,0) (the first belt hex),
        /// looking north towards the unit, so the belt (which bends away faster than the cap) is the near side of the view.
        public static readonly OblateCellId SeamStepFromId = new OblateCellId(OblateRegion.North, 0, 49);
        public static readonly OblateCellId SeamStepToId = new OblateCellId(OblateRegion.Belt, 77, 0);

        /// The start view's focus point: the middle (by its 32 samples) of the seam step's path along the surface.
        public static OVec StartViewFocus(OblatePlanetGraph g) =>
            g.StepPath(g.IndexOf(SeamStepFromId), g.IndexOf(SeamStepToId))[OblatePlanetGraph.PathSegments / 2];
        public const float StepSeconds = 0.4f;            // the unit's walk, per step: slow enough to see each link
        public const float DragClickGuardSeconds = 0.25f; // as the flat demo: a left press right after a turning drag is no click

        public static readonly Color NorthColor = new Color(0.82f, 0.74f, 0.55f); // the flat board's open ground
        public static readonly Color BeltColor = new Color(0.60f, 0.74f, 0.48f);
        public static readonly Color SouthColor = new Color(0.74f, 0.70f, 0.62f);
        public static readonly Color SeamColor = new Color(0.56f, 0.70f, 0.90f);
        public static readonly Color OutlineColor = new Color(0.10f, 0.11f, 0.14f);
        public static readonly Color CubeLineColor = new Color(0.36f, 0.33f, 0.28f);
        public static readonly Color HoverColor = BrickChunkBootstrap.HoverHexColor;     // orange
        public static readonly Color RouteNowColor = BrickChunkBootstrap.PathColor;       // white
        public static readonly Color RouteLaterColor = new Color(0.80f, 0.10f, 0.10f);    // red
        public static readonly Color OrderColor = BrickChunkBootstrap.BelowLineColor;     // teal: the committed route
        public static readonly Color UnitColor = BrickChunkBootstrap.MarkerColor;         // purple
        public static readonly Color NoseColor = new Color(0.98f, 0.80f, 0.15f);
        public static readonly Color SelectColor = new Color(0.97f, 0.97f, 0.97f);
        private static readonly float[] Shades = { 1.00f, 0.92f, 0.84f };

        private Camera _cam;
        private Light _light;
        private OblatePlanetGraph _g;
        private OblateController _ctl;
        private Transform _root;
        private MeshRenderer _outlineNear, _outlineMid, _outlineFar, _cubeLines;
        private MeshRenderer _hoverLine, _selectLine, _routeNow, _routeLater, _orderLine;
        private Transform _unit;
        private Canvas _canvas;
        private Text _status, _help, _hint;
        private RectTransform _statusPanel, _helpPanel, _hintPanel;
        private bool _hudShown = true;
        private Vector2? _dragFrom;
        private bool _dragMoved;
        private float _dragGuardUntil = -1f;
        private float _wheelAccumulator;
        private int _drawnHover = -2, _drawnStep = -1, _drawnUnitCell = -1;
        private bool _drawnSelected;
        private OblatePlan _drawnPlan;
        private int _drawnLeft = -1, _drawnPlanFrom = -1;
        private int _drawnOrderHash = -1;

        // The unit's walk (the walker has already moved: this is the picture catching up), queued as in the flat demo.
        private readonly Queue<List<int>> _walkQueue = new Queue<List<int>>();
        private readonly List<int> _walkCells = new List<int>();
        private readonly List<OVec[]> _walkPaths = new List<OVec[]>();
        private float _walkStart = -1f;
        private string _walkNote = "";
        private OVec _unitPoint, _unitUp, _unitFacing;

        // ---- what the self-test (and the HUD) read
        public OblatePlanetGraph Graph => _g;
        public OblateController Controller => _ctl;
        public Camera ViewCamera => _cam;
        public Canvas HudCanvas => _canvas;
        public bool Ready { get; private set; }
        public double BuildMs { get; private set; }
        public double MeshMs { get; private set; }
        public int StartCell { get; private set; } = -1;
        public int SuggestedDestination { get; private set; } = -1;
        /// The tile under the pointer (-1: none), whether the pointer is on the unit, and the route previewed to the hovered tile.
        public int HoverCell { get; private set; } = -1;
        public bool HoverOnUnit { get; private set; }
        public OblatePlan HoverPlan { get; private set; }
        public bool Animating => _walkStart >= 0f;
        public int WalkStepIndex { get; private set; } = -1;
        public int WalkFrom { get; private set; } = -1;
        public int WalkTo { get; private set; } = -1;
        /// Round 26 review: the cell the drawn unit stands in now (during a walk: the step's start until halfway, then its end), and the
        /// walk's last cell. The walker has already moved and paid at the click; these follow the picture.
        public int MarkerCell { get; private set; } = -1;
        public int WalkDestination { get; private set; } = -1;
        public Transform UnitTransform => _unit;
        public OVec UnitPoint => _unitPoint;
        public OVec UnitUp => _unitUp;
        public bool HudShown => _hudShown;
        public int OutlineBand { get; private set; } = -1;
        public string StatusText => _status != null ? _status.text : "";

        private void Start()
        {
            _cam = Camera.main;
            if (_cam == null) { Debug.LogError("[OblatePlanetDemo] no main camera"); return; }
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { _light = l; break; }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _g = new OblatePlanetGraph();
            BuildMs = watch.Elapsed.TotalMilliseconds;
            StartCell = _g.IndexOf(StartId);
            SuggestedDestination = _g.IndexOf(SuggestedDestinationId);
            var focus = StartViewFocus(_g);
            _ctl = new OblateController(_g, StartCell, focus, _g.P[StartCell] - focus);
            watch.Restart();
            _root = new GameObject("OblatePlanet").transform;
            _root.SetParent(transform, false);
            BuildTiles();
            _outlineNear = BuildOutlines("Outlines x1", 0.06f);
            _outlineMid = BuildOutlines("Outlines x2", 0.12f);
            _outlineFar = BuildOutlines("Outlines x4", 0.24f);
            _cubeLines = BuildCubeLines();
            _hoverLine = MakeRenderer("Hover outline", HoverColor);
            _selectLine = MakeRenderer("Selection outline", SelectColor);
            _routeNow = MakeRenderer("Route this turn", RouteNowColor);
            _routeLater = MakeRenderer("Route later turns", RouteLaterColor);
            _orderLine = MakeRenderer("Committed route", OrderColor);
            BuildUnit();
            MeshMs = watch.Elapsed.TotalMilliseconds;
            _cam.fieldOfView = 60f;
            _cam.nearClipPlane = 0.3f;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
            PlaceUnitAtCell(StartCell, _g.P[SuggestedDestination] - _g.P[StartCell]);
            MarkerCell = StartCell;
            BuildHud();
            ApplyView();
            Ready = true;
            RefreshHud();
            Debug.Log($"[OblatePlanetDemo] built: {_g.Count} cells, {_g.LinkCount} links, digest {_g.Digest()}, graph {BuildMs:0} ms, meshes {MeshMs:0} ms");
        }

        // ------------------------------------------------------------------ input (production: the real devices)

        private void Update()
        {
            if (!Ready) return;
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            HandleWheel(mouse);
            bool escPressed = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
            bool rightPressed = mouse != null && mouse.rightButton.wasPressedThisFrame;
            if (keyboard != null)
            {
                if (BrickChunkBootstrap.EndTurnPressed(keyboard)) { var step = _ctl.EndTurn(); StartWalk(step); }
                if (escPressed) _ctl.Cancel(rightPressed ? "Esc and right-click" : "Esc");
                if (keyboard.hKey.wasPressedThisFrame) ToggleHud();
            }
            if (rightPressed && !escPressed) _ctl.Cancel("right-click");
            HandleViewKeys(keyboard, mouse);
            ApplyView();
            // A pointer outside the view points at nothing.
            Vector2? pointer = mouse != null ? mouse.position.ReadValue() : (Vector2?)null;
            if (pointer.HasValue && !_cam.pixelRect.Contains(pointer.Value)) pointer = null;
            Hover(pointer);
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && !DragBlocksClick(mouse))
            {
                var step = _ctl.Click(HoverCell, HoverOnUnit);
                StartWalk(step);
                Hover(pointer); // re-planned from where the unit now stands
            }
            TickWalk();
            AimLight();
            Redraw();
            RefreshHud();
        }

        /// The wheel, as the flat demo (inverted from the shared controller's mapping): up zooms in, down zooms out, one step a
        /// notch, threshold 0.1. A view: through the economy guard.
        private void HandleWheel(Mouse mouse)
        {
            if (mouse == null) return;
            float y = mouse.scroll.ReadValue().y;
            if (Mathf.Approximately(y, 0f)) { _wheelAccumulator = 0f; return; }
            _wheelAccumulator += y;
            if (_wheelAccumulator >= 0.1f) { _wheelAccumulator = 0f; _ctl.ViewZoom(-1); }
            else if (_wheelAccumulator <= -0.1f) { _wheelAccumulator = 0f; _ctl.ViewZoom(+1); }
        }

        /// The flat demo's view keys and middle-drag (BrickOrbit's angles, BrickPan's pace), all through the economy guard.
        private void HandleViewKeys(Keyboard keyboard, Mouse mouse)
        {
            double dYaw = 0, dTilt = 0, right = 0, forward = 0;
            bool reset = false, toUnit = false;
            if (keyboard != null)
            {
                if (keyboard.qKey.wasPressedThisFrame) dYaw -= BrickOrbit.KeyTurnDeg;
                if (keyboard.eKey.wasPressedThisFrame) dYaw += BrickOrbit.KeyTurnDeg;
                if (keyboard.pageUpKey.wasPressedThisFrame) dTilt += BrickOrbit.KeyTiltDeg;
                if (keyboard.pageDownKey.wasPressedThisFrame) dTilt -= BrickOrbit.KeyTiltDeg;
                if (keyboard.rKey.wasPressedThisFrame) reset = true;
                if (keyboard.fKey.wasPressedThisFrame) toUnit = true;
                if (keyboard.dKey.isPressed) right += 1;
                if (keyboard.aKey.isPressed) right -= 1;
                if (keyboard.wKey.isPressed) forward += 1;
                if (keyboard.sKey.isPressed) forward -= 1;
            }
            if (mouse != null)
            {
                var at = mouse.position.ReadValue();
                if (!mouse.middleButton.isPressed)
                {
                    if (_dragFrom.HasValue && _dragMoved) _dragGuardUntil = Time.unscaledTime + DragClickGuardSeconds;
                    _dragFrom = null;
                    _dragMoved = false;
                }
                else
                {
                    if (_dragFrom.HasValue)
                    {
                        var moved = at - _dragFrom.Value;
                        if (moved.sqrMagnitude > 0f)
                        {
                            dYaw += moved.x * BrickOrbit.DragDegPerPixel;
                            dTilt -= moved.y * BrickOrbit.DragDegPerPixel;
                            _dragMoved = true;
                        }
                    }
                    _dragFrom = at;
                }
            }
            if (right != 0 || forward != 0) _ctl.ViewPan(right, forward, Time.unscaledDeltaTime);
            if (dYaw != 0 || dTilt != 0) _ctl.ViewOrbit(dYaw, dTilt);
            if (toUnit) _ctl.ViewFocus(_unitPoint);
            if (reset) _ctl.ViewReset();
        }

        private bool DragBlocksClick(Mouse mouse) =>
            mouse != null && (mouse.middleButton.isPressed || mouse.middleButton.wasReleasedThisFrame || _dragFrom.HasValue ||
                              Time.unscaledTime < _dragGuardUntil);

        private void ToggleHud()
        {
            _hudShown = !_hudShown;
            _statusPanel.gameObject.SetActive(_hudShown);
            _helpPanel.gameObject.SetActive(_hudShown);
            _status.gameObject.SetActive(_hudShown);
            _help.gameObject.SetActive(_hudShown);
            _hint.text = _hudShown ? "H: hide info" : "H: show info";
        }

        // ------------------------------------------------------------------ the view

        public static Vector3 V(OVec v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);
        public static OVec O(Vector3 v) => new OVec(v.x, v.y, v.z);

        private void ApplyView()
        {
            _ctl.View.Pose(out var pos, out var fwd, out var up);
            _cam.transform.SetPositionAndRotation(V(pos), Quaternion.LookRotation(V(fwd), V(up)));
            _cam.farClipPlane = (float)(_ctl.View.Distance * 2.0 + 600.0);
            float s = UnitScale;
            if (_unit != null && Math.Abs(_unit.localScale.x - s) > 1e-6f) _unit.localScale = new Vector3(s, s, s);
        }

        /// The unit is drawn larger as the view pulls back, so it stays visible (the flat demo's legibility rule; capped at 16x).
        public float UnitScale => Mathf.Min(16f, _ctl.View.Step <= 1 ? 1f : (float)(1 << (_ctl.View.Step - 1)));
        /// The highlight and route lines keep about the same width on screen at every zoom.
        private float LineScale => (float)(1 << _ctl.View.Step);

        /// The light comes from behind and above the camera, so the side of the planet in view is lit (a view aid only).
        private void AimLight()
        {
            if (_light == null) return;
            var t = _cam.transform;
            _light.transform.rotation = Quaternion.LookRotation(t.forward * 0.80f - t.up * 0.45f + t.right * 0.20f, t.up);
        }

        // ------------------------------------------------------------------ hover and picking

        private void Hover(Vector2? pointer)
        {
            int cell = -1;
            bool onUnit = false;
            if (pointer.HasValue)
            {
                var ray = _cam.ScreenPointToRay(new Vector3(pointer.Value.x, pointer.Value.y, 0f));
                cell = _g.Pick(O(ray.origin), O(ray.direction), out double along);
                onUnit = RayHitsUnit(ray, cell >= 0 ? along : double.MaxValue);
            }
            HoverCell = cell;
            HoverOnUnit = onUnit;
            if (cell < 0 || onUnit || cell == _ctl.Walker.Position) { HoverPlan = null; return; }
            if (HoverPlan != null && HoverPlan.To == cell && HoverPlan.From == _ctl.Walker.Position) return;
            HoverPlan = _ctl.Walker.Preview(cell);
        }

        /// The pointer is on the unit when its ray passes within the pillar's radius of its axis, nearer than the ground it hits.
        private bool RayHitsUnit(Ray ray, double groundAlong)
        {
            if (_unit == null) return false;
            float s = UnitScale;
            Vector3 a = _unit.position, b = _unit.position + _unit.up * (1.4f * s);
            // Closest approach between the ray and the segment a-b.
            Vector3 u = ray.direction, v = b - a, w = ray.origin - a;
            float uu = Vector3.Dot(u, u), uv = Vector3.Dot(u, v), vv = Vector3.Dot(v, v), uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
            float den = uu * vv - uv * uv;
            float sc, tc;
            if (den < 1e-9f) { sc = 0f; tc = vv > 0 ? vw / vv : 0f; }
            else { sc = (uv * vw - vv * uw) / den; tc = (uu * vw - uv * uw) / den; }
            tc = Mathf.Clamp01(tc);
            sc = Vector3.Dot(a + v * tc - ray.origin, u) / uu;
            if (sc <= 0f || sc > groundAlong + 0.5 * s) return false;
            var p = ray.origin + u * sc;
            var q = a + v * tc;
            return (p - q).magnitude <= 0.42f * s;
        }

        // ------------------------------------------------------------------ the unit's walk

        private void StartWalk(OblateStep step)
        {
            if (step == null || step.Walked.Count < 2) return;
            if (Animating) { _walkQueue.Enqueue(new List<int>(step.Walked)); return; }
            BeginWalk(step.Walked);
        }

        private void BeginWalk(IReadOnlyList<int> cells)
        {
            _walkCells.Clear();
            _walkCells.AddRange(cells);
            _walkPaths.Clear();
            int paid = 0;
            for (int i = 1; i < cells.Count; i++)
            {
                _walkPaths.Add(_g.StepPath(cells[i - 1], cells[i]));
                paid += _g.CostTenths(cells[i - 1], cells[i]);
            }
            WalkDestination = cells[cells.Count - 1];
            _walkNote = $"Walking to {_g.Cells[WalkDestination]}: {_walkPaths.Count} step{(_walkPaths.Count == 1 ? "" : "s")}, " +
                        $"{OblateRoute.Format(paid)} (paid when the order was given). It says \"arrived\" once the unit lands.";
            _walkStart = Time.unscaledTime;
            TickWalk();
        }

        private void TickWalk()
        {
            if (!Animating) return;
            int steps = _walkPaths.Count;
            float f = (Time.unscaledTime - _walkStart) / StepSeconds;
            if (f >= steps)
            {
                int last = _walkCells[_walkCells.Count - 1];
                var lastPath = _walkPaths[steps - 1];
                PlaceUnitAtCell(last, lastPath[lastPath.Length - 1] - lastPath[lastPath.Length - 2]);
                _walkStart = -1f;
                WalkStepIndex = -1; WalkFrom = WalkTo = -1;
                MarkerCell = last;
                if (_walkQueue.Count > 0) BeginWalk(_walkQueue.Dequeue());
                return;
            }
            int i = Math.Max(0, Math.Min(steps - 1, (int)Math.Floor(f)));
            double local = f - i;
            var path = _walkPaths[i];
            double x = local * (path.Length - 1);
            int k = Math.Min(path.Length - 2, (int)Math.Floor(x));
            var p = OVec.Lerp(path[k], path[k + 1], x - k);
            var dir = path[k + 1] - path[k];
            WalkStepIndex = i; WalkFrom = _walkCells[i]; WalkTo = _walkCells[i + 1];
            MarkerCell = local < 0.5 ? WalkFrom : WalkTo;
            PlaceUnit(p, _g.Sp.NormalAtPoint(p), dir);
        }

        private void PlaceUnitAtCell(int cell, OVec facing) => PlaceUnit(_g.P[cell], _g.Nrm[cell], facing);

        /// The unit stands on the ground's own up at that point (gameplay down is its reverse), facing along its motion.
        private void PlaceUnit(OVec point, OVec up, OVec facing)
        {
            var f = facing - up * facing.Dot(up);
            if (f.Length < 1e-9) f = _unitFacing.Length > 0 ? _unitFacing - up * _unitFacing.Dot(up) : new OVec(0, 0, 1) - up * up.Z;
            f = f.Normalized();
            _unitPoint = point; _unitUp = up; _unitFacing = f;
            _unit.SetPositionAndRotation(V(point), Quaternion.LookRotation(V(f), V(up)));
        }

        // ------------------------------------------------------------------ drawing

        private MeshRenderer MakeRenderer(string name, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            PaperMaterials.Paint(mr, color);
            return mr;
        }

        private static void SetMesh(MeshRenderer mr, List<Vector3> v, List<Vector3> n, List<int> tri)
        {
            var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
            mesh.Clear();
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
        }

        /// A tile's family (0 north cap, 1 belt, 2 south cap, 3 seam) and shade (today's lattice 3-colouring of its own part).
        public static (int Family, int Shade) TileStyle(OblatePlanetGraph g, int i)
        {
            var c = g.Cells[i];
            int family = g.OnSeam(i) ? 3 : (int)c.Region;
            int q = c.I - (c.J - (c.J & 1)) / 2;
            int shade = ((q - c.J) % 3 + 3) % 3;
            return (family, shade);
        }

        private void BuildTiles()
        {
            var groups = new Dictionary<int, (List<Vector3> v, List<Vector3> n, List<int> t)>();
            for (int i = 0; i < _g.Count; i++)
            {
                var (family, shade) = TileStyle(_g, i);
                int key = family * 3 + shade;
                if (!groups.TryGetValue(key, out var gr)) groups[key] = gr = (new List<Vector3>(), new List<Vector3>(), new List<int>());
                int c0 = gr.v.Count;
                gr.v.Add(V(_g.P[i]));
                gr.n.Add(V(_g.Nrm[i]));
                var tile = _g.Tile[i];
                foreach (int t in tile)
                {
                    gr.v.Add(V(_g.Corner[t]));
                    gr.n.Add(V(_g.Sp.NormalAtPoint(_g.Corner[t])));
                }
                for (int k = 0; k < tile.Length; k++)
                {
                    gr.t.Add(c0);
                    gr.t.Add(c0 + 1 + k);
                    gr.t.Add(c0 + 1 + (k + 1) % tile.Length);
                }
            }
            var keys = new List<int>(groups.Keys);
            keys.Sort();
            foreach (int key in keys)
            {
                int family = key / 3, shade = key % 3;
                var baseColor = family == 0 ? NorthColor : family == 1 ? BeltColor : family == 2 ? SouthColor : SeamColor;
                var c = new Color(baseColor.r * Shades[shade], baseColor.g * Shades[shade], baseColor.b * Shades[shade]);
                var mr = MakeRenderer($"Tiles {(family == 3 ? "seam" : ((OblateRegion)family).ToString())} {shade}", c);
                SetMesh(mr, groups[key].v, groups[key].n, groups[key].t);
            }
        }

        /// A thin strip lying on the ground from a to b (lifted along the ground's up).
        private void AddStrip(List<Vector3> v, List<Vector3> n, List<int> t, OVec a, OVec b, double width, double lift)
        {
            var na = _g.Sp.NormalAtPoint(a);
            var nb = _g.Sp.NormalAtPoint(b);
            var dir = b - a;
            if (dir.Length < 1e-9) return;
            var side = na.Cross(dir).Normalized() * (width / 2);
            var sideB = nb.Cross(dir).Normalized() * (width / 2);
            int i0 = v.Count;
            v.Add(V(a - side + na * lift)); v.Add(V(a + side + na * lift));
            v.Add(V(b - sideB + nb * lift)); v.Add(V(b + sideB + nb * lift));
            n.Add(V(na)); n.Add(V(na)); n.Add(V(nb)); n.Add(V(nb));
            // Front faces outwards: (a-, b-, a+) and (a+, b-, b+) wind with the ground's up.
            t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 1);
            t.Add(i0 + 1); t.Add(i0 + 2); t.Add(i0 + 3);
        }

        /// Every tile edge once: for each link, the edge between its two tiles runs between its two triangles' corners.
        private MeshRenderer BuildOutlines(string name, float width)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int u = 0; u < _g.Count; u++)
                foreach (int w in _g.Adj[u])
                {
                    if (w < u) continue;
                    var (t1, t2) = _g.TrianglesOf(u, w);
                    AddStrip(v, n, t, _g.Corner[t1], _g.Corner[t2], width, 0.02 + width * 0.05);
                }
            var mr = MakeRenderer(name, OutlineColor);
            SetMesh(mr, v, n, t);
            return mr;
        }

        /// The 2 x 2 cube footprint of each chunk on the lattice: the cube boundaries inside its hexagon, from its top corner to its
        /// bottom corner and across the middle (in its part's chart, mapped onto the surface). Round 26 review: only on tiles
        /// that are exactly today's hexagon (OblatePlanetGraph.TileIsTodaysHexagon); a tile next to a seam is shifted and gets none.
        private MeshRenderer BuildCubeLines()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < _g.Count; i++)
            {
                if (!_g.TileIsTodaysHexagon(i)) continue;
                var region = _g.Cells[i].Region;
                double a = _g.ChartA[i], b = _g.ChartB[i];
                double halfA = region == OblateRegion.Belt ? _g.Wa / 2 : 1.0;
                AddChartLine(v, n, t, region, a, b - 4.0 / 3.0, a, b + 4.0 / 3.0);
                AddChartLine(v, n, t, region, a - halfA, b, a + halfA, b);
            }
            var mr = MakeRenderer("Cube lines (2 x 2 cubes per chunk)", CubeLineColor);
            SetMesh(mr, v, n, t);
            return mr;
        }

        private void AddChartLine(List<Vector3> v, List<Vector3> n, List<int> t, OblateRegion region, double a0, double b0, double a1, double b1)
        {
            const int pieces = 2;
            var prev = _g.FromChart(region, a0, b0);
            for (int k = 1; k <= pieces; k++)
            {
                double f = (double)k / pieces;
                var next = _g.FromChart(region, a0 + (a1 - a0) * f, b0 + (b1 - b0) * f);
                AddStrip(v, n, t, prev, next, 0.045, 0.025);
                prev = next;
            }
        }

        private void DrawTileOutline(MeshRenderer mr, int cell, double width, double lift)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            if (cell >= 0)
            {
                var tile = _g.Tile[cell];
                for (int k = 0; k < tile.Length; k++)
                {
                    // Pulled 8% towards the centre, so the outline sits inside the tile's own edges.
                    var a = OVec.Lerp(_g.Corner[tile[k]], _g.P[cell], 0.08);
                    var b = OVec.Lerp(_g.Corner[tile[(k + 1) % tile.Length]], _g.P[cell], 0.08);
                    AddStrip(v, n, t, a, b, width, lift);
                }
            }
            SetMesh(mr, v, n, t);
        }

        private void DrawRoute(MeshRenderer mr, IReadOnlyList<int> cells, int from, int to, double width, double lift)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int i = Math.Max(1, from); i <= to && i < cells.Count; i++)
            {
                var path = _g.StepPath(cells[i - 1], cells[i], 8);
                for (int k = 1; k < path.Length; k++) AddStrip(v, n, t, path[k - 1], path[k], width, lift);
            }
            SetMesh(mr, v, n, t);
        }

        /// The route previewed from the unit: this turn's part white, later turns red (the flat demo's colours).
        private void DrawPreview(OblatePlan plan)
        {
            double w = 0.10 * LineScale, lift = 0.06 * LineScale;
            if (plan == null || !plan.Ok || plan.StepCount == 0)
            {
                DrawRoute(_routeNow, Array.Empty<int>(), 0, -1, w, lift);
                DrawRoute(_routeLater, Array.Empty<int>(), 0, -1, w, lift);
                return;
            }
            int left = _ctl.Walker.RemainingTenths, cut = 0;
            for (int i = 0; i < plan.StepTenths.Count; i++) { if (plan.StepTenths[i] > left) break; left -= plan.StepTenths[i]; cut = i + 1; }
            DrawRoute(_routeNow, plan.Cells, 1, cut, w, lift);
            DrawRoute(_routeLater, plan.Cells, cut + 1, plan.StepCount, w, lift);
        }

        private void Redraw()
        {
            int step = _ctl.View.Step;
            int band = Math.Min(step, 3); // outlines at x1, x2, x4; from x8 the tiles' three shades show the hexes
            if (band != OutlineBand)
            {
                OutlineBand = band;
                _outlineNear.enabled = band == 0;
                _outlineMid.enabled = band == 1;
                _outlineFar.enabled = band == 2;
                _cubeLines.enabled = band == 0; // the 2 x 2 cubes at x1
            }
            bool zoomChanged = step != _drawnStep;
            if (zoomChanged || HoverCell != _drawnHover || HoverOnUnit)
            {
                DrawTileOutline(_hoverLine, HoverOnUnit ? -1 : HoverCell, 0.08 * LineScale, 0.03 * LineScale);
                _drawnHover = HoverCell;
            }
            int unitCell = _ctl.Walker.Position;
            int ringCell = Animating ? MarkerCell : unitCell; // round 26 review: the ring stays with the drawn unit while it walks
            if (zoomChanged || ringCell != _drawnUnitCell || _ctl.UnitSelected != _drawnSelected)
            {
                DrawTileOutline(_selectLine, _ctl.UnitSelected ? ringCell : -1, 0.07 * LineScale, 0.028 * LineScale);
                _drawnUnitCell = ringCell;
                _drawnSelected = _ctl.UnitSelected;
            }
            var plan = _ctl.UnitSelected ? HoverPlan : null;
            int left = _ctl.Walker.RemainingTenths;
            if (zoomChanged || plan != _drawnPlan || left != _drawnLeft || unitCell != _drawnPlanFrom)
            {
                DrawPreview(plan);
                _drawnPlan = plan;
                _drawnLeft = left;
                _drawnPlanFrom = unitCell;
            }
            int orderHash = _ctl.Walker.Order.Count * 31 + (_ctl.Walker.Order.Count > 0 ? _ctl.Walker.Order[_ctl.Walker.Order.Count - 1] : 0) + unitCell * 7;
            if (zoomChanged || orderHash != _drawnOrderHash)
            {
                var cells = new List<int> { unitCell };
                cells.AddRange(_ctl.Walker.Order);
                DrawRoute(_orderLine, cells, 1, cells.Count - 1, 0.07 * LineScale, 0.05 * LineScale);
                _drawnOrderHash = orderHash;
            }
            _drawnStep = step;
        }

        private void BuildUnit()
        {
            _unit = new GameObject("OblateUnit").transform;
            _unit.SetParent(_root, false);
            Part(PrimitiveType.Cylinder, new Vector3(0.9f, 0.03f, 0.9f), new Vector3(0f, 0.03f, 0f), UnitColor);     // the base disc
            Part(PrimitiveType.Cylinder, new Vector3(0.55f, 0.70f, 0.55f), new Vector3(0f, 0.70f, 0f), UnitColor);   // the pillar
            Part(PrimitiveType.Cube, new Vector3(0.20f, 0.20f, 0.46f), new Vector3(0f, 1.18f, 0.30f), NoseColor);     // the facing
        }

        private void Part(PrimitiveType type, Vector3 scale, Vector3 at, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(_unit, false);
            go.transform.localScale = scale;
            go.transform.localPosition = at;
            var r = go.GetComponent<Renderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            PaperMaterials.Paint(r, color);
        }

        // ------------------------------------------------------------------ the HUD

        private void BuildHud()
        {
            var canvasGo = new GameObject("OblateCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGo.AddComponent<CanvasScaler>();
            var topLeft = new Vector2(0, 1);
            var topRight = new Vector2(1, 1);
            _statusPanel = MakePanel(canvasGo.transform, "OblateStatusPanel", topLeft, new Vector2(8, -8));
            _helpPanel = MakePanel(canvasGo.transform, "OblateHelpPanel", topRight, new Vector2(-8, -8));
            _status = MakeText(canvasGo.transform, "OblateStatus", topLeft, new Vector2(16, -16), new Vector2(560, 300), TextAnchor.UpperLeft);
            _help = MakeText(canvasGo.transform, "OblateHelp", topRight, new Vector2(-16, -16), new Vector2(300, 300), TextAnchor.UpperRight);
            var bottomLeft = Vector2.zero;
            _hintPanel = MakePanel(canvasGo.transform, "OblateHintPanel", bottomLeft, new Vector2(8, 8));
            _hint = MakeText(canvasGo.transform, "OblateHint", bottomLeft, new Vector2(16, 16), new Vector2(200, 20), TextAnchor.LowerLeft);
            _hint.text = "H: hide info";
            _help.text = string.Join("\n", new[]
            {
                "Left-click the unit: select / deselect",
                "Left-click a hex: send the unit there",
                "Enter: end the turn (walks on)",
                "Esc or right-click: drop the order",
                "Wheel: zoom (up in, down out)",
                "Middle-drag, Q/E, PgUp/PgDn: turn, tilt",
                "W/A/S/D: pan;  F: centre on the unit",
                "R: back to the start view",
            });
            Fit(_helpPanel, _help);
            Fit(_hintPanel, _hint);
        }

        private static RectTransform MakePanel(Transform parent, string name, Vector2 corner, Vector2 offset)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = corner;
            rt.anchoredPosition = offset;
            var image = go.AddComponent<Image>();
            image.color = BrickChunkBootstrap.HudPanelColor;
            image.raycastTarget = false;
            return rt;
        }

        private static Text MakeText(Transform parent, string name, Vector2 corner, Vector2 offset, Vector2 size, TextAnchor alignment)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = corner;
            rt.anchoredPosition = offset;
            rt.sizeDelta = size;
            var text = go.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 14;
            text.color = Color.white;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(1, -1);
            return text;
        }

        private static void Fit(RectTransform panel, Text text)
        {
            var rt = text.rectTransform;
            float w = Mathf.Min(rt.sizeDelta.x, text.preferredWidth) + 16f;
            float h = text.preferredHeight + 16f;
            panel.sizeDelta = new Vector2(w, h);
        }

        private string _shownStatus = "";

        private void RefreshHud()
        {
            if (_status == null) return;
            var w = _ctl.Walker;
            var unitId = _g.Cells[w.Position];
            string selected = _ctl.UnitSelected ? "Selected." : "Not selected (click it to select it).";
            bool walking = Animating && MarkerCell >= 0 && WalkDestination >= 0;
            var lines = new List<string>
            {
                "WALKABLE OBLATE PLANET (opt-in). " + OblatePlanetGraph.ProvisionalLabel + ".",
                walking ? $"Unit: walking, now on {_g.Cells[MarkerCell]}, {OblatePlanetGraph.PartName(_g.Cells[MarkerCell])}; heading for {_g.Cells[WalkDestination]}. {selected}"
                        : $"Unit: {unitId}, {OblatePlanetGraph.PartName(unitId)}. {selected}",
                $"Turn {w.Turn}. Movement left: {OblateRoute.Format(w.RemainingTenths)} of {OblateRoute.Format(OblateWalker.AllowanceTenths)} (the view never changes it)." +
                    (walking ? " The walk under way is already paid." : ""),
                $"The unit's down: {OVec.AngleDeg(-_unitUp, new OVec(0, -1, 0)):0.0} deg from the planet's axis (it follows the ground).",
            };
            if (HoverOnUnit) lines.Add("Pointer: on the unit (click to " + (_ctl.UnitSelected ? "deselect" : "select") + " it).");
            else if (HoverCell >= 0)
            {
                var id = _g.Cells[HoverCell];
                string route = "";
                if (HoverPlan != null && HoverPlan.Ok && HoverPlan.StepCount > 0)
                {
                    int turns = _ctl.TurnsFor(HoverPlan);
                    route = $" Route: {HoverPlan.StepCount} step{(HoverPlan.StepCount == 1 ? "" : "s")}, {OblateRoute.Format(HoverPlan.CostTenths)}" +
                            (turns <= 1 ? " (fits this turn)." : $" ({turns} turns).");
                }
                lines.Add($"Pointer: {id}, {OblatePlanetGraph.PartName(id)}{(_g.OnSeam(HoverCell) ? " (seam)" : "")}.{route}");
            }
            else lines.Add("Pointer: no hex.");
            if (walking) lines.Add("Last: " + _walkNote);
            else if (_ctl.LastMove.Length > 0) lines.Add("Last: " + _ctl.LastMove);
            if (Animating && WalkFrom >= 0)
            {
                bool seam = _g.KindOf(WalkFrom, WalkTo) == OblateLinkKind.Seam;
                lines.Add($"Walking: step {WalkStepIndex + 1} of {_walkPaths.Count}: {_g.Cells[WalkFrom]} -> {_g.Cells[WalkTo]}" +
                          (seam ? $", across the seam ({OblateRoute.Format(_g.CostTenths(WalkFrom, WalkTo))})." : "."));
            }
            if (w.HasOrder) lines.Add($"Order: {w.Order.Count} step{(w.Order.Count == 1 ? "" : "s")} still to walk (teal). Enter walks on.");
            lines.Add($"Zoom {_ctl.View.ZoomText}. Belt green, caps sand, seam hexes blue. Each hex is one chunk you can click; at x1 thin " +
                      "lines mark its 2 x 2 cube footprint (the cubes are not drawn or stored one by one yet).");
            string text = string.Join("\n", lines);
            if (text == _shownStatus) return;
            _shownStatus = text;
            _status.text = text;
            Fit(_statusPanel, _status);
        }
    }
}
