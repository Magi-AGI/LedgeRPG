using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magi.LedgeRPG
{
    /// Round 24, Stage 1 of the round-23 plan (opt-in: BrickChunkBootstrap.PlanetArg, --planet). The PLANET LAYER under today's board:
    /// an Earth-size sphere (R = 6,378 km from NASA's diameter; 1 cube = 1 m, provisional) whose surface is drawn as cube-sphere
    /// quadtree tiles (BrickPlanet.cs ids, BrickPlanetTiles.cs geometry), chosen every frame by screen-space error with horizon and
    /// view culling, built under fixed per-frame budgets, the deepest built ancestor drawn while a tile loads. The board, its world
    /// and every rule are untouched: today's board sits on the planet's flat tangent patch at a fixed anchor (PlanetPatch.Default),
    /// at Unity's origin, and the planet's surface stays a few metres under the flat world wherever that is drawn.
    /// A VIEW: it never reads or changes the walker, an order, a turn or a cell. Render tiles are neutral nested tiles; nothing here
    /// decides gameplay topology (plan section 8).
    /// Precision: no rebase on this route (the camera stays above the board, which stays at the Unity origin); tile vertices are
    /// float32 relative to each tile's own centre, the tile's position float32 in board-local metres.
    [DefaultExecutionOrder(200)]
    public sealed class BrickPlanetView : MonoBehaviour
    {
        /// Per-frame budget (plan section 4: design intent enforced by budgets; illustrative numbers, recorded with every measure).
        public const int BuildBudgetTiles = 8;
        public const double BuildBudgetMs = 6.0;
        public const int ResidentCap = 2500;
        /// The finest tiles are about this long (m): 16 quads of about 2.5 m.
        public const double LeafTileEdge = 40.0;
        /// Above this altitude (m) the sky is space (a solid near-black background), below it the scene's own.
        public const double SpaceAltitude = 25000.0;
        public static readonly Color SpaceColor = new Color(0f, 0f, 0f, 1f);

        public PlanetPatch Patch { get; private set; }
        public PlanetTileSelector Selector => _selector;
        public double ThresholdPx => _selector.ThresholdPx;

        private PlanetTileSelector _selector;
        private Camera _cam;
        private Transform _root;
        private float _defaultNear, _defaultFar;

        private sealed class Tile
        {
            public PlanetCellId Id;
            public GameObject Go;
            public MeshRenderer Renderer;
            public Mesh Mesh;
            public int LastUsed;
        }

        private readonly Dictionary<ulong, Tile> _tiles = new Dictionary<ulong, Tile>();
        private readonly List<PlanetCellId> _selected = new List<PlanetCellId>();
        private readonly List<PlanetCellId> _drawn = new List<PlanetCellId>();
        private readonly HashSet<ulong> _wanted = new HashSet<ulong>();
        private readonly HashSet<ulong> _drawnSet = new HashSet<ulong>();
        private readonly System.Diagnostics.Stopwatch _watch = new System.Diagnostics.Stopwatch();
        private readonly System.Diagnostics.Stopwatch _tickWatch = new System.Diagnostics.Stopwatch();
        private static MaterialPropertyBlock _block;
        private CameraClearFlags _clearFlags;
        private Color _background;
        private Vector3 _lastPos;
        private Quaternion _lastRot;
        private float _lastFov;
        private int _lastWidth, _lastHeight;
        private bool _haveLast;
        private int _frame;

        // ------------------------------------------------------------------ measures (this frame, and peaks since ResetPeaks)
        public int Selected { get; private set; }
        public int Visited { get; private set; }
        public int Drawn { get; private set; }
        public int Fallbacks { get; private set; }
        public int Pending { get; private set; }
        public int BuiltThisFrame { get; private set; }
        public int Resident => _tiles.Count;
        public int MinLevelDrawn { get; private set; }
        public int MaxLevelDrawn { get; private set; }
        public bool SelectionSkipped { get; private set; }
        public double SelectionMs { get; private set; }
        public double BuildMs { get; private set; }
        public double TickMs { get; private set; }
        public double AltitudeM { get; private set; }
        public long TilesBuiltTotal { get; private set; }
        public long TilesEvictedTotal { get; private set; }
        public int PeakPending { get; private set; }
        public int PeakBuiltPerFrame { get; private set; }
        public int PeakResident { get; private set; }
        public int PeakDrawn { get; private set; }
        public int PeakVisited { get; private set; }
        public double PeakSelectionMs { get; private set; }
        public double PeakBuildMs { get; private set; }
        public double PeakTickMs { get; private set; }
        public int Ticks { get; private set; }
        public IReadOnlyList<PlanetCellId> DrawnTiles => _drawn;

        public void ResetPeaks()
        {
            PeakPending = PeakBuiltPerFrame = PeakResident = PeakDrawn = PeakVisited = 0;
            PeakSelectionMs = PeakBuildMs = PeakTickMs = 0;
        }

        /// Band colours: water deep and shallow, shore, lowland, highland, rock, snow.
        public static Color BandColor(PlanetTerrain.Band band)
        {
            switch (band)
            {
                case PlanetTerrain.Band.DeepWater: return new Color(0.05f, 0.12f, 0.36f);
                case PlanetTerrain.Band.Water: return new Color(0.11f, 0.30f, 0.58f);
                case PlanetTerrain.Band.Shore: return new Color(0.82f, 0.76f, 0.56f);
                case PlanetTerrain.Band.Lowland: return new Color(0.30f, 0.54f, 0.24f);
                case PlanetTerrain.Band.Highland: return new Color(0.46f, 0.50f, 0.30f);
                case PlanetTerrain.Band.Rock: return new Color(0.52f, 0.48f, 0.45f);
                default: return new Color(0.93f, 0.94f, 0.97f);
            }
        }

        public void Init(Camera cam)
        {
            _cam = cam;
            Patch = PlanetPatch.Default(PlanetPatch.EarthRadius);
            _selector = new PlanetTileSelector(Patch.Radius, PlanetTileSelector.LevelForTileEdge(Patch.Radius, LeafTileEdge));
            _root = new GameObject("Planet").transform;
            _root.SetParent(transform, worldPositionStays: false);
            _root.localPosition = Vector3.zero;
            if (_cam != null)
            {
                _clearFlags = _cam.clearFlags;
                _background = _cam.backgroundColor;
                _defaultNear = _cam.nearClipPlane;
                _defaultFar = _cam.farClipPlane;
            }
            for (int f = 0; f < PlanetCube.Faces; f++) Build(PlanetCellId.From(f, 0, 0, 0)); // the 6 roots: always resident
        }

        /// The camera's planet-frame viewer (board-local metres = cubes at Pitch 1).
        public PlanetViewer Viewer()
        {
            var t = _cam.transform;
            var p = t.position / BrickChunkBootstrap.Pitch;
            var f = t.forward;
            var u = t.up;
            return new PlanetViewer(Patch.ToPlanet(p.x, p.y, p.z), Patch.DirectionToPlanet(f.x, f.y, f.z),
                                    Patch.DirectionToPlanet(u.x, u.y, u.z), _cam.fieldOfView * Math.PI / 180.0,
                                    (double)_cam.pixelWidth / Math.Max(1, _cam.pixelHeight), _cam.pixelHeight);
        }

        /// One frame of the planet layer: planes and sky for the altitude, selection, the budgeted build, what is drawn, eviction.
        /// The bootstrap calls this at the end of its Update, after the camera has moved, so a capture in the same frame sees it.
        public void Tick(bool beyondBoard)
        {
            if (_cam == null) return;
            _tickWatch.Restart();
            _frame++;
            Ticks++;
            var viewer = Viewer();
            double r = viewer.Position.Length;
            AltitudeM = r - Patch.Radius;
            // Far: the horizon (and mountains just beyond it); near: kept as the board's until the view leaves it.
            double horizon = Math.Sqrt(Math.Max(0, r * r - Patch.Radius * Patch.Radius));
            double far = horizon + Math.Sqrt(2 * Patch.Radius * PlanetTerrain.MaxHeight) + 2000.0;
            // (Always from the board's default and the horizon, never from the last frame's value: no creep, the same far plane
            // whenever the camera is at the same height. The bootstrap's overview far plane, 8x the pose distance, is always nearer.)
            _cam.farClipPlane = (float)Math.Max(_defaultFar, far);
            _cam.nearClipPlane = beyondBoard ? (float)Math.Max(_defaultNear, Math.Min(1.0e4, AltitudeM * 1.0e-3)) : _defaultNear;
            bool space = AltitudeM > SpaceAltitude;
            _cam.clearFlags = space ? CameraClearFlags.SolidColor : _clearFlags;
            _cam.backgroundColor = space ? SpaceColor : _background;

            // Selection, skipped when nothing moved and nothing is waiting (the drawn set is still right).
            var t = _cam.transform;
            bool moved = !_haveLast || t.position != _lastPos || t.rotation != _lastRot || _cam.fieldOfView != _lastFov ||
                         _cam.pixelWidth != _lastWidth || _cam.pixelHeight != _lastHeight;
            SelectionSkipped = !moved && Pending == 0;
            if (!SelectionSkipped)
            {
                _watch.Restart();
                _selector.Select(viewer, _selected);
                PlanetTileSelector.Resolve(_selected, IsBuilt, _drawn, _wanted, out _);
                // The queue: wanted tiles not built, coarse first, then nearest; the budget caps how many are built this frame.
                var missing = new List<PlanetCellId>();
                foreach (ulong v in _wanted) if (!_tiles.ContainsKey(v)) { PlanetCellId.TryFromValue(v, out var id); missing.Add(id); }
                _watch.Stop();
                SelectionMs = _watch.Elapsed.TotalMilliseconds;
                Visited = _selector.LastVisited;
                Selected = _selected.Count;
                var cam = viewer.Position;
                missing.Sort((a, b) =>
                {
                    int c = a.Level.CompareTo(b.Level);
                    return c != 0 ? c : (_selector.Bounds(a).centre - cam).Length.CompareTo((_selector.Bounds(b).centre - cam).Length);
                });
                _watch.Restart();
                int built = 0;
                foreach (var id in missing)
                {
                    if (built >= BuildBudgetTiles || _watch.Elapsed.TotalMilliseconds >= BuildBudgetMs) break;
                    Build(id);
                    built++;
                }
                _watch.Stop();
                BuildMs = _watch.Elapsed.TotalMilliseconds;
                BuiltThisFrame = built;
                Pending = missing.Count - built;
                if (built > 0) PlanetTileSelector.Resolve(_selected, IsBuilt, _drawn, _wanted, out _);
                _haveLast = true;
                _lastPos = t.position;
                _lastRot = t.rotation;
                _lastFov = _cam.fieldOfView;
                _lastWidth = _cam.pixelWidth;
                _lastHeight = _cam.pixelHeight;
            }
            else
            {
                SelectionMs = 0;
                BuildMs = 0;
                BuiltThisFrame = 0;
            }

            // What is drawn this frame.
            _drawnSet.Clear();
            int fallbacks = 0, minLevel = int.MaxValue, maxLevel = -1;
            var selectedSet = new HashSet<ulong>(_selected.Select(s => s.Value));
            foreach (var id in _drawn)
            {
                _drawnSet.Add(id.Value);
                if (!selectedSet.Contains(id.Value)) fallbacks++;
                minLevel = Math.Min(minLevel, id.Level);
                maxLevel = Math.Max(maxLevel, id.Level);
            }
            foreach (var tile in _tiles.Values)
            {
                bool on = _drawnSet.Contains(tile.Id.Value);
                if (tile.Renderer.enabled != on) tile.Renderer.enabled = on;
                if (on || _wanted.Contains(tile.Id.Value)) tile.LastUsed = _frame;
            }
            Drawn = _drawn.Count;
            Fallbacks = fallbacks;
            MinLevelDrawn = minLevel == int.MaxValue ? -1 : minLevel;
            MaxLevelDrawn = maxLevel;
            Evict();
            _tickWatch.Stop();
            TickMs = _tickWatch.Elapsed.TotalMilliseconds;
            PeakPending = Math.Max(PeakPending, Pending);
            PeakBuiltPerFrame = Math.Max(PeakBuiltPerFrame, BuiltThisFrame);
            PeakResident = Math.Max(PeakResident, Resident);
            PeakDrawn = Math.Max(PeakDrawn, Drawn);
            PeakVisited = Math.Max(PeakVisited, SelectionSkipped ? 0 : Visited);
            PeakSelectionMs = Math.Max(PeakSelectionMs, SelectionMs);
            PeakBuildMs = Math.Max(PeakBuildMs, BuildMs);
            PeakTickMs = Math.Max(PeakTickMs, TickMs);
        }

        /// A fingerprint of the drawn set (order-independent): two frames drawing the same tiles give the same value.
        public ulong DrawnSetFingerprint()
        {
            ulong sum = 0, x = 0;
            foreach (var id in _drawn) { sum += id.Value * 0x9E3779B97F4A7C15UL; x ^= id.Value; }
            return sum ^ (x << 1);
        }

        /// The self-test's crack-detector control ONLY (never called by the demo): hides the drawn tile holding a planet-frame
        /// direction, so one render can show what a hole looks like. The next Tick re-enables everything drawn; ShowDrawnTile
        /// undoes it at once.
        public PlanetCellId? HideDrawnTileAt(PlanetVector direction)
        {
            foreach (var id in _drawn)
                if (PlanetCells.CellAt(direction, id.Level).Value == id.Value && _tiles.TryGetValue(id.Value, out var tile))
                {
                    tile.Renderer.enabled = false;
                    return id;
                }
            return null;
        }

        public void ShowDrawnTile(PlanetCellId id)
        {
            if (_drawnSet.Contains(id.Value) && _tiles.TryGetValue(id.Value, out var tile)) tile.Renderer.enabled = true;
        }

        private bool IsBuilt(PlanetCellId id) => _tiles.ContainsKey(id.Value);

        private void Evict()
        {
            if (_tiles.Count <= ResidentCap) return;
            var victims = _tiles.Values.Where(x => x.Id.Level > 0 && !_drawnSet.Contains(x.Id.Value) && !_wanted.Contains(x.Id.Value))
                                .OrderBy(x => x.LastUsed).Take(_tiles.Count - ResidentCap).ToList();
            foreach (var v in victims)
            {
                _tiles.Remove(v.Id.Value);
                Destroy(v.Mesh);
                Destroy(v.Go);
                TilesEvictedTotal++;
            }
        }

        private void Build(PlanetCellId id)
        {
            var g = PlanetTileGeometry.Build(id, Patch);
            var (cx, cy, cz) = Patch.ToBoard(g.Centre);
            var vertices = new Vector3[g.Positions.Length];
            var normals = new Vector3[g.Positions.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                var (x, y, z) = Patch.ToBoard(g.Positions[i]);
                vertices[i] = new Vector3((float)(x - cx), (float)(y - cy), (float)(z - cz));
                var (nx, ny, nz) = Patch.DirectionToBoard(g.Normals[i]);
                normals[i] = new Vector3((float)nx, (float)ny, (float)nz);
            }
            // Winding: the planet frame and Unity's differ in handedness, so check one grid triangle against "away from the centre"
            // in Unity's own terms and flip every triangle if needed (skirts were wound consistently with the grid).
            bool flip = false;
            foreach (var list in g.TrianglesByBand)
                if (list.Count >= 3)
                {
                    var a = vertices[list[0]];
                    var n = Vector3.Cross(vertices[list[1]] - a, vertices[list[2]] - a);
                    var outward = new Vector3((float)cx, (float)(cy + Patch.Radius), (float)cz) + a; // from the planet's centre (0, -R, 0)
                    flip = Vector3.Dot(n, outward) < 0;
                    break;
                }
            var mesh = new Mesh { name = "Planet " + id };
            mesh.indexFormat = vertices.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.subMeshCount = PlanetTerrain.BandCount;
            for (int b = 0; b < PlanetTerrain.BandCount; b++)
            {
                var list = g.TrianglesByBand[b];
                var tris = new int[list.Count];
                for (int k = 0; k < list.Count; k += 3)
                {
                    tris[k] = list[k];
                    tris[k + 1] = flip ? list[k + 2] : list[k + 1];
                    tris[k + 2] = flip ? list[k + 1] : list[k + 2];
                }
                mesh.SetTriangles(tris, b, false);
            }
            mesh.RecalculateBounds();
            var go = new GameObject(mesh.name);
            go.transform.SetParent(_root, worldPositionStays: false);
            go.transform.localPosition = new Vector3((float)cx, (float)cy, (float)cz) * BrickChunkBootstrap.Pitch;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterials = Enumerable.Repeat(PaperMaterials.Base, PlanetTerrain.BandCount).ToArray();
            if (_block == null) _block = new MaterialPropertyBlock();
            for (int b = 0; b < PlanetTerrain.BandCount; b++)
            {
                renderer.GetPropertyBlock(_block, b);
                var color = BandColor((PlanetTerrain.Band)b);
                _block.SetColor("_BaseColor", color);
                _block.SetColor("_Color", color);
                renderer.SetPropertyBlock(_block, b);
            }
            renderer.enabled = false;
            _tiles[id.Value] = new Tile { Id = id, Go = go, Renderer = renderer, Mesh = mesh, LastUsed = _frame };
            TilesBuiltTotal++;
        }

        /// A short HUD line.
        public string HudText(double zoom)
        {
            string alt = AltitudeM >= 10000 ? $"{AltitudeM / 1000.0:N0} km" : $"{AltitudeM:N0} m";
            return $"PLANET (--planet, view only): zoom x2^{zoom:0.##}, camera {alt} up; an Earth-size sphere (R 6,378 km, 1 cube = 1 m " +
                   $"provisional).\n  Tiles drawn {Drawn} (levels {MinLevelDrawn}-{MaxLevelDrawn}), loading {Pending}. Beyond x128 the " +
                   "wheel keeps zooming; clicks do nothing there.";
        }
    }
}
