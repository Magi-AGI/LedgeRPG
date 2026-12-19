using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magi.LedgeRPG
{
    /// Lane 2, OPT-IN (--lane2-a20, default off): the a20 terrain study drawn in place of the cubes on the x1 start board, as a VIEW only.
    ///
    /// The cubes stay the game's rule surface: picking (the chunk whose cubes the ray hits), cells, links, the walker, the hex grid and
    /// the cutaway all run exactly as without the flag, on the cubes. This component only changes what is DRAWN inside one patch (the
    /// board's own land: 31 x 24 m of the 47 x 40 m patch the study was built on; the patch's margin is sea and stays the game's):
    ///   - after each terrain commit, the drawn cube triangles inside the patch are made degenerate (zero area: their index count and
    ///     order are kept, so every per-face record the demo keeps still lines up; the vertices are untouched);
    ///   - the study's mesh (a Resources .bytes asset: the a20 method fitted to this board's own floors, road and bridge, with the a20
    ///     material baked into its vertex colour) is drawn there through the demo's floating origin;
    ///   - it follows the C/V cutaway (clipped above the drawn cut, the cut face drawn solid) and is shown only while the near ground is
    ///     level 0 (x1). At other levels, and when disabled, every collapsed triangle is restored as the demo built it.
    /// Without the flag nothing here is created and the demo is untouched.
    public sealed class Lane2A20Terrain : MonoBehaviour
    {
        public const string FlagArg = "--lane2-a20";
        public const string ResourcePath = "LedgeRPG/lane2-a20-g11v2";
        /// The cut is drawn this far above the game's cut: the ground the game keeps below its cut stays whole (the drawn ground sits
        /// within a few tenths of the cube tops); where the a20 ground rises above it, a flat cap is drawn at that height.
        public const float CapLift = 0.25f;
        public const string ShaderPath = "LedgeRPG/Lane2A20Terrain";
        public const double PatchX = 47, PatchY = 14, PatchZ = 40;
        /// The board's own land inside the patch (local metres): the a20 surface covers only this; the margin is the pole's sea, left to
        /// the game's water cubes.
        public const double FootX0 = 8, FootX1 = 39, FootZ0 = 8, FootZ1 = 32;
        private const string LogPrefix = "[Lane2A20Terrain] ";

        public static Lane2A20Terrain Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), FlagArg) < 0) return;
            var go = new GameObject(nameof(Lane2A20Terrain));
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<Lane2A20Terrain>();
        }

        private VoxelPlanetDemo _demo;
        private GameObject _go;
        private MeshRenderer _mr;
        private Material _mat;
        private bool _loaded, _failed;
        private OVec _origin;
        private int _collapsedForCommit = int.MinValue;
        private readonly Dictionary<MeshRenderer, int[]> _originals = new Dictionary<MeshRenderer, int[]>();

        /// The switch the self-test uses to prove the way back (no key is bound: the toggle for a player is the launch flag).
        public bool Enabled { get; set; } = true;
        public string Status { get; private set; } = "waiting for the demo";
        public bool Showing => _mr != null && _mr.enabled;
        public OVec OriginWorld => _origin;
        public int[] ResourceOrigin { get; private set; }
        public int MeshVertices { get; private set; }
        public int MeshTriangles { get; private set; }
        public int TrianglesHidden { get; private set; }
        public int RenderersTouched { get; private set; }
        public int Collapses { get; private set; }
        public int Restores { get; private set; }
        public float CutYScene { get; private set; } = 1e9f;
        public MeshRenderer Renderer => _mr;
        public int CapCells { get; private set; }
        /// Main-thread time of the last cube-hiding pass (it runs once per terrain commit while a20 shows) and the worst so far.
        public double LastCollapseMs { get; private set; }
        public double WorstCollapseMs { get; private set; }
        private MeshRenderer _cap; private Mesh _capMesh; private float[] _ground; private int _gw, _gh; private float _gx0, _gz0, _gc; private int _capForCut = int.MinValue;

        private void LateUpdate()
        {
            if (_failed) return;
            if (_demo == null)
            {
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                if (_demo == null || !_demo.Ready) { _demo = null; return; }
            }
            if (!_demo.Planet.Procedural) { Status = "off: not the scaled body (--scaled)"; return; }
            if (!_loaded && !Load()) return;

            bool want = Enabled && _demo.DrawnLevel == 0 && !_demo.Settling;
            if (want)
            {
                _go.transform.position = _demo.ToUnity(_origin);
                int cut = _demo.DrawnCut;
                CutYScene = cut == BrickWalkPicking.NoCut ? 1e9f : _demo.ToUnity(new OVec(_origin.X, cut, _origin.Z)).y + CapLift;
                if (cut != _capForCut) BuildCap(cut);
                _cap.enabled = cut != BrickWalkPicking.NoCut && CapCells > 0;
                _mat.SetFloat("_CutY", CutYScene);
                if (_collapsedForCommit != _demo.TerrainCommits) Collapse();
                _mr.enabled = true;
                Status = $"on: a20 (game-fitted) drawn over the x1 board patch; {TrianglesHidden} cube triangles hidden in {RenderersTouched} renderers";
            }
            else
            {
                if (_mr.enabled || _originals.Count > 0) Restore();
                _mr.enabled = false; if (_cap != null) _cap.enabled = false;
                Status = !Enabled ? "off: disabled (cubes restored)" : "off: not at x1 (the cubes as built)";
            }
        }

        private bool Load()
        {
            var asset = Resources.Load<TextAsset>(ResourcePath);
            var shader = Resources.Load<Shader>(ShaderPath);
            if (asset == null || shader == null) return Fail($"missing from the build: {(asset == null ? ResourcePath + ".bytes " : "")}{(shader == null ? ShaderPath : "")}");
            byte[] b = asset.bytes;
            if (b.Length < 28 || b[0] != (byte)'L' || b[1] != (byte)'A' || b[2] != (byte)'2' || b[3] != (byte)'0' || BitConverter.ToInt32(b, 4) != 2) return Fail("bad asset header (version 2 expected)");
            ResourceOrigin = new[] { BitConverter.ToInt32(b, 8), BitConverter.ToInt32(b, 12), BitConverter.ToInt32(b, 16) };
            // The patch's corner from the game's own board, as the study's exporter derived it; the asset is placed only if they agree.
            var P = _demo.Planet; var bd = P.Board;
            int x0 = bd.MinX + VoxelPlanet.BoardShiftX - 8, y0 = P.BoardBase + bd.MinY - 3, z0 = bd.MinZ + VoxelPlanet.BoardShiftZ - 8;
            if (x0 != ResourceOrigin[0] || y0 != ResourceOrigin[1] || z0 != ResourceOrigin[2])
                return Fail($"the board's patch corner ({x0},{y0},{z0}) is not the asset's ({ResourceOrigin[0]},{ResourceOrigin[1]},{ResourceOrigin[2]})");
            _origin = new OVec(x0, y0, z0);
            int nv = BitConverter.ToInt32(b, 20), ni = BitConverter.ToInt32(b, 24), o = 28;
            if (b.Length < 28 + nv * 36 + ni * 4 + 20) return Fail("bad asset size");
            var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var col = new Color[nv]; var idx = new int[ni];
            for (int i = 0; i < nv; i++, o += 12) pos[i] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            for (int i = 0; i < nv; i++, o += 12) nrm[i] = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
            for (int i = 0; i < nv; i++, o += 12) col[i] = new Color(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8), 1f);
            Buffer.BlockCopy(b, o, idx, 0, ni * 4); o += ni * 4;
            _gw = BitConverter.ToInt32(b, o); _gh = BitConverter.ToInt32(b, o + 4); _gx0 = BitConverter.ToSingle(b, o + 8); _gz0 = BitConverter.ToSingle(b, o + 12); _gc = BitConverter.ToSingle(b, o + 16); o += 20;
            if (b.Length != o + _gw * _gh * 4) return Fail("bad ground grid size");
            _ground = new float[_gw * _gh]; Buffer.BlockCopy(b, o, _ground, 0, _gw * _gh * 4);
            var mesh = new Mesh { name = "a20 (game-fitted) terrain", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(pos); mesh.SetNormals(nrm); mesh.SetColors(col); mesh.SetTriangles(idx, 0); mesh.RecalculateBounds();
            MeshVertices = nv; MeshTriangles = ni / 3;
            _mat = new Material(shader) { name = "a20 terrain (lane 2 trial)" };
            _go = new GameObject("Lane2 a20 terrain");
            _go.AddComponent<MeshFilter>().sharedMesh = mesh;
            _mr = _go.AddComponent<MeshRenderer>();
            _mr.sharedMaterial = _mat; _mr.shadowCastingMode = ShadowCastingMode.Off; _mr.receiveShadows = false; _mr.enabled = false;
            var capGo = new GameObject("Lane2 a20 cut cap"); capGo.transform.SetParent(_go.transform, false);
            _capMesh = new Mesh { name = "a20 cut cap", indexFormat = IndexFormat.UInt32 }; capGo.AddComponent<MeshFilter>().sharedMesh = _capMesh;
            _cap = capGo.AddComponent<MeshRenderer>(); _cap.sharedMaterial = _mat; _cap.shadowCastingMode = ShadowCastingMode.Off; _cap.receiveShadows = false; _cap.enabled = false;
            _loaded = true;
            Debug.Log(LogPrefix + $"loaded: {nv} vertices, {MeshTriangles} triangles, patch corner ({x0},{y0},{z0})");
            return true;
        }

        /// The cut's cap: a flat quad per ground cell (0.2 m) wherever the a20 ground rises above the drawn cut, just under it, so the
        /// clipped surface reads as solid ground cut through (the game's cut cubes show their tops there).
        private void BuildCap(int cut)
        {
            _capForCut = cut; _capMesh.Clear(); CapCells = 0;
            if (cut == BrickWalkPicking.NoCut) return;
            float y = (float)(cut - _origin.Y) + CapLift - 0.002f;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            var cap = new Color(0.20f, 0.18f, 0.15f, 1f);
            for (int i = 0; i < _gw; i++)
                for (int k = 0; k < _gh; k++)
                {
                    if (_ground[i * _gh + k] <= y) continue;
                    float x0 = _gx0 + i * _gc, z0 = _gz0 + k * _gc; int b0 = v.Count;
                    v.Add(new Vector3(x0, y, z0)); v.Add(new Vector3(x0, y, z0 + _gc)); v.Add(new Vector3(x0 + _gc, y, z0 + _gc)); v.Add(new Vector3(x0 + _gc, y, z0));
                    for (int q = 0; q < 4; q++) { n.Add(Vector3.up); c.Add(cap); }
                    t.Add(b0); t.Add(b0 + 1); t.Add(b0 + 2); t.Add(b0); t.Add(b0 + 2); t.Add(b0 + 3);
                    CapCells++;
                }
            _capMesh.SetVertices(v); _capMesh.SetNormals(n); _capMesh.SetColors(c); _capMesh.SetTriangles(t, 0); _capMesh.RecalculateBounds();
        }

        private bool Fail(string why) { _failed = true; Status = "FAILED: " + why; Debug.LogError(LogPrefix + Status); return false; }

        /// The drawn cube triangles inside the patch made zero-area (the demo's index count and order kept); originals kept for Restore.
        private void Collapse()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Restore();
            Vector3 lo = _demo.ToUnity(new OVec(_origin.X + FootX0, _origin.Y, _origin.Z + FootZ0)), hi = _demo.ToUnity(new OVec(_origin.X + FootX1, _origin.Y + PatchY + 64, _origin.Z + FootZ1));
            const float e = 1e-3f;
            int hidden = 0, touched = 0;
            foreach (var mr in Renderers())
            {
                if (!mr.enabled) continue;
                var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
                if (mesh == null || mesh.vertexCount == 0) continue;
                var v = mesh.vertices; var t = mesh.triangles; var m = mr.transform.localToWorldMatrix;
                int[] copy = null;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 c = m.MultiplyPoint3x4((v[t[i]] + v[t[i + 1]] + v[t[i + 2]]) / 3f);
                    if (c.x <= lo.x + e || c.x >= hi.x - e || c.z <= lo.z + e || c.z >= hi.z - e || c.y < lo.y - e || c.y > hi.y) continue;
                    if (copy == null) copy = (int[])t.Clone();
                    t[i + 1] = t[i]; t[i + 2] = t[i];
                    hidden++;
                }
                if (copy == null) continue;
                _originals[mr] = copy;
                mesh.SetTriangles(t, 0, false);
                touched++;
            }
            TrianglesHidden = hidden; RenderersTouched = touched; Collapses++;
            LastCollapseMs = sw.Elapsed.TotalMilliseconds; WorstCollapseMs = Math.Max(WorstCollapseMs, LastCollapseMs);
            _collapsedForCommit = _demo.TerrainCommits;
        }

        /// Every collapsed triangle back as the demo built it (only if the demo has not rebuilt that mesh since).
        private void Restore()
        {
            if (_originals.Count == 0) { _collapsedForCommit = int.MinValue; return; }
            bool sameCommit = _collapsedForCommit == _demo.TerrainCommits;
            foreach (var kv in _originals)
            {
                if (kv.Key == null || !sameCommit) continue;            // a newer commit already replaced the mesh with a fresh build
                var mesh = kv.Key.GetComponent<MeshFilter>().sharedMesh;
                if (mesh != null && mesh.GetIndexCount(0) == kv.Value.Length) mesh.SetTriangles(kv.Value, 0, false);
            }
            _originals.Clear();
            TrianglesHidden = 0; RenderersTouched = 0; Restores++;
            _collapsedForCommit = int.MinValue;
        }

        private IEnumerable<MeshRenderer> Renderers()
        {
            foreach (var r in _demo.FineRenderers) yield return r;
            foreach (var r in _demo.CoarseRenderers) yield return r;
        }

        private void OnGUI()
        {
            if (_demo == null || !_loaded) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.LowerRight };   // bottom right: clear of the demo's two HUD panels
            style.normal.textColor = new Color(1f, 0.95f, 0.75f);
            GUI.Label(new Rect(Screen.width - 620, Screen.height - 46, 610, 40), Showing ? "Terrain: a20 study, fitted to the board (lane 2 trial). Launch without --lane2-a20 for the original cubes."
                                                                        : "Terrain: original cubes (a20 trial off here: shown at x1 only)", style);
        }
    }
}
