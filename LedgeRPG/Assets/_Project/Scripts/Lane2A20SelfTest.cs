using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeRPG
{
    /// Lane 2, TEST ONLY (--lane2-a20-selftest, with --cube-planet --scaled; never in a command for the owner): plays the x1 board through
    /// the PRODUCTION input path (a virtual Mouse and Keyboard queued into the Input System, as VoxelPlanetSelfTest does), with or without
    /// --lane2-a20, so the two runs share every camera pose:
    ///   the start view; the pointer on the bridge deck (hover names the deck), click, Enter until the unit stands on the deck; the
    ///   cutaway (C) down to the road under the deck, the pointer on the road (hover names the road), click, Enter until the unit stands
    ///   on the road under the deck; V back; and, with --lane2-a20, the switch off at the same camera (every hidden cube triangle back)
    ///   and on again. Named frames are rendered offscreen at 1280 x 720 (with a GPU) and the unit's foot is measured against the drawn
    ///   a20 surface under it. Exit 0 only if every check passes.
    public sealed class Lane2A20SelfTest : MonoBehaviour
    {
        public const string FlagArg = "--lane2-a20-selftest";
        public const string OutArg = "--lane2-a20-selftest-out";
        public const string CaptureArg = "--lane2-a20-selftest-capture";
        private const string LogPrefix = "[Lane2A20SelfTest] ";
        private const int Width = 1280, Height = 720;
        private const float TimeoutSeconds = 900f;

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        [Serializable] public class Shot { public string name, file, note, a20; public int frame, cut, trianglesHidden; public string unit; }
        [Serializable] public class Report
        {
            public string result, failureReason, commandLine, graphics, a20Requested, a20StatusAtStart;
            public int exitCode;
            public float realtimeSeconds;
            public List<Check> checks = new List<Check>();
            public List<Shot> captures = new List<Shot>();
            public List<string> steps = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return;
            var go = new GameObject(nameof(Lane2A20SelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<Lane2A20SelfTest>();
            t._outPath = Arg(args, OutArg); t._captureDir = Arg(args, CaptureArg);
            t._report.commandLine = string.Join(" ", args);
            t._report.a20Requested = (Array.IndexOf(args, Lane2A20Terrain.FlagArg) >= 0).ToString();
        }

        private static string Arg(string[] a, string n) { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        private readonly Report _report = new Report();
        private string _outPath, _captureDir;
        private bool _finished, _gpu, _manualPump, _pumpPending;
        private float _deadline;
        private VoxelPlanetDemo _demo;
        private Camera _cam;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private RenderTexture _target;
        private Texture2D _full;
        private Vector2 _pointer = new Vector2(-10f, -10f);
        private VoxelPlanet P => _demo.Planet;
        private VoxelWalker W => _demo.Walker;
        private Lane2A20Terrain A20 => Lane2A20Terrain.Instance;

        private void Start()
        {
            _deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            Application.logMessageReceived += OnLog;
            StartCoroutine(Run());
        }

        private void OnDestroy() => Application.logMessageReceived -= OnLog;
        private void OnLog(string c, string s, LogType t) { if (!c.StartsWith(LogPrefix, StringComparison.Ordinal) && t != LogType.Log && _report.errorsLogged.Count < 40) _report.errorsLogged.Add(t + ": " + c); }

        private void Update()
        {
            if (_manualPump && _pumpPending) { _pumpPending = false; InputSystem.Update(); }
            if (!_finished && Time.realtimeSinceStartup > _deadline) Finish(3, $"timed out after {TimeoutSeconds}s");
        }

        private void Add(string name, bool pass, string detail) { _report.checks.Add(new Check { name = name, pass = pass, detail = detail }); Debug.Log(LogPrefix + (pass ? "PASS " : "FAIL ") + name + " :: " + detail); }
        private void Step(string what) { _report.steps.Add($"[{Time.realtimeSinceStartup:0.0}s] {what}"); Debug.Log(LogPrefix + "STEP " + what); }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = 120;
            _gpu = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            _report.graphics = SystemInfo.graphicsDeviceType.ToString();
            while (!_finished) { _demo = FindAnyObjectByType<VoxelPlanetDemo>(); if (_demo != null && _demo.Ready) break; yield return null; }
            if (_finished) yield break;
            if (!P.Procedural) { Finish(2, "needs --cube-planet --scaled"); yield break; }
            _cam = _demo.ViewCamera;
            _mouse = InputSystem.AddDevice<Mouse>("Lane2A20Mouse"); _keyboard = InputSystem.AddDevice<Keyboard>("Lane2A20Keyboard");
            int updates = 0; Action count = () => updates++;
            InputSystem.onAfterUpdate += count; for (int i = 0; i < 5; i++) yield return null; InputSystem.onAfterUpdate -= count;
            if (updates == 0) { _manualPump = true; InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually; }
            if (_gpu)
            {
                _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32); _target.Create(); _cam.targetTexture = _target;
                _full = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                var canvas = _demo.HudCanvas; canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = _cam; canvas.planeDistance = 1f;
            }
            QueueMouse(new Vector2(-10f, -10f));
            yield return Settle();
            bool wantA20 = _report.a20Requested == "True";
            _report.a20StatusAtStart = A20 != null ? A20.Status : "not installed";

            // ---- the start
            Add("the start: x1, the near ground at level 0, the unit on the start cell", _demo.ZoomLevel == 0 && _demo.DrawnLevel == 0 && W.Position == _demo.StartCell,
                $"zoom {_demo.ZoomLevel}, drawn level {_demo.DrawnLevel}, unit {W.Position}, start {_demo.StartCell}");
            if (wantA20)
            {
                Add("a20: loaded, placed at the board's own patch corner, drawn, and the cubes inside the patch hidden from the draw",
                    A20 != null && A20.Showing && A20.TrianglesHidden > 0 && A20.MeshTriangles > 50000 && A20.ResourceOrigin != null,
                    A20 == null ? "not installed" : $"{A20.Status}; corner {A20.OriginWorld}; asset corner [{string.Join(",", A20.ResourceOrigin ?? new int[0])}]; mesh {A20.MeshVertices} v / {A20.MeshTriangles} t");
            }
            else Add("baseline: no a20 component (the flag is off)", A20 == null, A20 == null ? "none" : A20.Status);
            yield return Capture("01-start-x1", "the x1 start view (the production camera and HUD)");
            Foot("at the start");

            // ---- the deck: aim, hover, click, Enter until the unit stands on it
            var deckColumn = new BrickChunk(1, 2);
            VoxelPlanet.PlanetColumnOf(deckColumn, out int c, out int r);
            var deck = new VoxelCellId(0, VoxelView.Top, c, r, P.BoardBase + 5);
            var road = new VoxelCellId(0, VoxelView.Top, c, r, P.BoardBase + 1);
            var floors = P.FloorsOf(0, VoxelView.Top, c, r);
            Add("the bridge column holds two walk cells: the deck (floor 5) and the road under it (floor 1)", floors.Length == 2 && floors.Contains(deck.Floor) && floors.Contains(road.Floor), $"column {c},{r}: floors [{string.Join(",", floors)}]");
            yield return AimAt(deck);
            Add("the pointer on the deck: the hover names the deck (the game's pick on the cubes)", _demo.HoverHex == deck, $"hover {Id(_demo.HoverHex)}");
            yield return Capture("02-aim-deck", "the pointer on the bridge deck: the orange hover hexagon and the planned route");
            yield return Click();
            yield return WalkUntil(deck, "the deck");
            Add("moved across onto the deck: the unit stands on the deck cell", W.Position == deck, $"unit {W.Position}");
            yield return Capture("03-on-deck", "the unit on the bridge deck");
            Foot("on the deck");

            // ---- the cutaway down to the road under the deck; aim, hover, click, walk under
            for (int i = 0; i < 3; i++) yield return Press(Key.PageUp);   // look nearly straight down into the trench (as the pilot's bridge test does)
            yield return Settle();
            int presses = 0;
            while (_demo.Cut == BrickWalkPicking.NoCut || _demo.Cut > road.Floor + 2) { yield return Press(Key.C); if (++presses > 8) break; }
            yield return DrawnCutCaughtUp();
            Add("C: the cutaway hides the board from the deck's height down to just above the road", _demo.DrawnCut != BrickWalkPicking.NoCut && _demo.DrawnCut <= road.Floor + 2,
                $"{presses} presses; cut at height {_demo.DrawnCut - P.BoardBase}");
            if (wantA20) Add("a20 follows the cutaway: the study's surface is clipped at the drawn cut", A20.Showing && A20.CutYScene < 1e8f, $"the deck clipped at the drawn cut (scene y {A20.CutYScene:0.00}), the ground at the cut + {Lane2A20Terrain.CapLift} m with a cap of {A20.CapCells} cells; {A20.Status}");
            yield return AimAt(road);
            Add("with the cutaway the pointer on the road under the deck: the hover names the road", _demo.HoverHex == road, $"hover {Id(_demo.HoverHex)}");
            yield return Capture("04-cutaway-aim-road", $"C x{presses}: the cutaway; the pointer on the road under the bridge (the orange hexagon)");
            yield return Click();
            yield return WalkUntil(road, "the road under the deck");
            Add("moved down onto the road under the deck: the unit stands on the road cell below the deck", W.Position == road, $"unit {W.Position}");
            yield return Capture("05-under-deck-cutaway", "the unit on the road under the deck, the cutaway on");
            Foot("on the road under the deck");
            yield return Press(Key.V);
            yield return DrawnCutCaughtUp();
            Add("V: the cutaway off again", _demo.DrawnCut == BrickWalkPicking.NoCut, $"cut {_demo.DrawnCut}");
            for (int i = 0; i < 3; i++) yield return Press(Key.PageDown);
            yield return Settle();
            yield return Capture("06-under-deck-cut-off", "the cutaway off: the unit is under the deck (the deck hides it from above)");

            // ---- the lifetime (a20 only): a commit while on, the switch with an exact restore, the component's own disable, x1 and back
            if (wantA20)
            {
                // a terrain commit while a20 shows: the rebuilt meshes are hidden again; nothing stale is written back
                int collapses = A20.Collapses, commits = _demo.TerrainCommits;
                _demo.ForceRedraw();
                yield return CommitAfter(commits);
                Add("a terrain commit while a20 shows: the rebuilt cube meshes are hidden again (a fresh hiding pass), a20 still drawn",
                    _demo.TerrainCommits > commits && A20.Collapses > collapses && A20.Showing && A20.TrianglesHidden > 0,
                    $"commits {commits} -> {_demo.TerrainCommits}; hiding passes {collapses} -> {A20.Collapses}; renderers left as rebuilt so far {A20.RenderersLeftRebuilt}; {A20.Status}");

                // the switch off at the same camera: every hidden triangle back, and the restored indices equal a fresh build by the demo
                int restoresBefore = A20.Restores, hiddenBefore = A20.TrianglesHidden;
                A20.Enabled = false; yield return Frames(4);
                var restored = Snapshot();
                bool noDegenerate = AllDemoTrianglesNonDegenerateInPatch();
                yield return Capture("07-switched-back-to-cubes", "the same camera, the a20 view switched off: the original cubes");
                int freshFrom = _demo.TerrainCommits; _demo.ForceRedraw(); yield return CommitAfter(freshFrom);
                bool rebuilt = _demo.TerrainCommits > freshFrom;                 // the comparison only means something if a fresh build landed
                var fresh = Snapshot();
                int same = 0, differ = 0, missing = 0, extra = fresh.Keys.Count(k => !restored.ContainsKey(k));
                foreach (var kv in restored) { if (!fresh.TryGetValue(kv.Key, out var f)) { missing++; continue; } if (f.Length == kv.Value.Length && f.SequenceEqual(kv.Value)) same++; else differ++; }
                Add("the way back: switched off at the same camera, a20 is gone and every cube triangle is drawn again, index for index as the demo builds it",
                    !A20.Showing && A20.TrianglesHidden == 0 && A20.Restores > restoresBefore && noDegenerate && rebuilt && SnapshotUnique && differ == 0 && missing == 0 && extra == 0 && same > 0,
                    $"{hiddenBefore} hidden before; restores {restoresBefore} -> {A20.Restores}; renderers restored exactly so far {A20.RenderersRestored}; a fresh build landed: {rebuilt} (commits {freshFrom} -> {_demo.TerrainCommits}); renderer names unique: {SnapshotUnique}; restored vs the fresh build: {same} renderers identical, {differ} different, {missing} missing, {extra} extra; no degenerate triangles: {noDegenerate}");
                A20.Enabled = true; yield return Frames(4);
                Add("and on again", A20.Showing && A20.TrianglesHidden > 0, A20.Status);
                yield return Capture("08-switched-on-again", "the same camera, a20 on again");

                // the component's own disable (Behaviour.enabled = false) restores too, and enabling it brings a20 back
                A20.enabled = false; yield return Frames(3);
                bool clean = AllDemoTrianglesNonDegenerateInPatch();
                Add("the component disabled: a20 hidden and every cube triangle back (OnDisable)", !A20.Showing && clean && A20.TrianglesHidden == 0, $"showing {A20.Showing}; no degenerate triangles {clean}");
                A20.enabled = true; yield return Frames(4);
                Add("the component enabled again: a20 back", A20.Showing && A20.TrianglesHidden > 0, A20.Status);

                // leaving x1 and coming back (a real wheel notch out, then in)
                for (int n = 0; n < 12 && _demo.ZoomLevel == 0; n++) yield return Notch(-1f);   // as many notches as one level takes
                yield return Settle();
                bool outClean = AllDemoTrianglesNonDegenerateInPatch();
                Add("leaving x1 (wheel out): the near ground is no longer level 0, a20 is not drawn, and no cube triangle is left hidden",
                    _demo.DrawnLevel > 0 && !A20.Showing && outClean, $"zoom {_demo.ZoomLevel}, drawn level {_demo.DrawnLevel}; showing {A20.Showing}; no degenerate {outClean}; {A20.Status}");
                yield return Capture("09-zoomed-out", "one wheel notch out of x1: the cubes as built (the trial shows at x1 only)");
                for (int n = 0; n < 12 && _demo.ZoomLevel != 0; n++) yield return Notch(1f);
                yield return Settle();
                Add("back at x1 (wheel in): a20 drawn again over the board's land", _demo.DrawnLevel == 0 && A20.Showing && A20.TrianglesHidden > 0, $"zoom {_demo.ZoomLevel}; {A20.Status}");
            }
            if (A20 != null) _report.steps.Add($"cube-hiding pass (per terrain commit, main thread): {A20.Collapses} passes, last {A20.LastCollapseMs:0.0} ms, worst {A20.WorstCollapseMs:0.0} ms (recorded, not a timing run); overhang vertices {A20.OverhangVertices}; restored exactly {A20.RenderersRestored}, left as rebuilt {A20.RenderersLeftRebuilt}");
            bool all = _report.checks.All(x => x.pass);
            Finish(all ? 0 : 1, all ? "" : "failed: " + string.Join("; ", _report.checks.Where(x => !x.pass).Select(x => x.name)));
        }

        /// Every enabled terrain renderer's indices, by its object name (the demo names them by style).
        private bool SnapshotUnique = true;
        private Dictionary<string, int[]> Snapshot()
        {
            var d = new Dictionary<string, int[]>();
            foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
            {
                if (mr == null || !mr.enabled) continue;
                if (d.ContainsKey(mr.name)) SnapshotUnique = false;               // a duplicate name would hide a renderer from the comparison
                d[mr.name] = mr.GetComponent<MeshFilter>().sharedMesh.triangles;
            }
            return d;
        }

        private IEnumerator CommitAfter(int commits) { int g = 0; while (_demo.TerrainCommits <= commits && g++ < 900) yield return null; yield return Frames(4); }
        private IEnumerator Notch(float scroll) { var st = new MouseState { position = _pointer, scroll = new Vector2(0f, scroll) }; _mouse.MakeCurrent(); InputSystem.QueueStateEvent(_mouse, st); if (_manualPump) _pumpPending = true; yield return Frames(1); QueueMouse(_pointer); yield return Frames(3); }

        private bool AllDemoTrianglesNonDegenerateInPatch()
        {
            foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
            {
                if (!mr.enabled) continue;
                var t = mr.GetComponent<MeshFilter>().sharedMesh.triangles;
                for (int i = 0; i + 2 < t.Length; i += 3) if (t[i] == t[i + 1] && t[i] == t[i + 2]) return false;
            }
            return true;
        }

        /// The unit's foot (its drawn point) against the drawn a20 surface right under it (a ray down onto a temporary collider).
        private void Foot(string where)
        {
            if (A20 == null || !A20.Showing) return;
            var mf = A20.Renderer.GetComponent<MeshFilter>();
            var mc = A20.Renderer.GetComponent<MeshCollider>() ?? A20.Renderer.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            Physics.SyncTransforms();
            Vector3 foot = _demo.ToUnity(_demo.DisplayPoint(_demo.UnitPoint));
            float baseY = _demo.ToUnity(A20.OriginWorld).y;
            // from head height down (under the deck too: a ray returns one hit per collider)
            var hits = Physics.RaycastAll(foot + Vector3.up * 1.2f, Vector3.down, 2.4f).Where(h => h.collider == mc).Select(h => h.point.y).OrderBy(y => Math.Abs(y - foot.y)).ToList();
            string detail = (hits.Count == 0 ? "no a20 surface under the unit" : $"nearest drawn surface {hits[0] - foot.y:+0.00;-0.00} m from the unit's foot (+ = above the foot, the unit partly hidden; - = below, the unit floats)") +
                $"; foot at local y {foot.y - baseY:0.00}; drawn hits at local y [{string.Join(", ", hits.Select(h => (h - baseY).ToString("0.00")))}]; unit cell {W.Position}";
            _report.steps.Add("foot " + where + ": " + detail);
            Add("the unit stands on the drawn a20 surface " + where + " (within 0.35 m)", hits.Count > 0 && Math.Abs(hits[0] - foot.y) <= 0.35f, detail);
        }

        private IEnumerator WalkUntil(VoxelCellId target, string what)
        {
            for (int turn = 0; turn < 12 && W.Position != target; turn++)
            {
                yield return Frames(2);
                float until = Time.realtimeSinceStartup + 40f;
                while (_demo.Animating && Time.realtimeSinceStartup < until) yield return null;
                if (W.Position == target || !W.HasOrder) break;
                yield return Press(Key.Enter);                         // end the turn: the order continues
            }
            float done = Time.realtimeSinceStartup + 40f;                 // the cell changes as the last step STARTS: let its walk picture finish
            while (_demo.Animating && Time.realtimeSinceStartup < done) yield return null;
            yield return Frames(3);
            Step($"walked toward {what}: unit {W.Position}, order {(W.HasOrder ? W.Destination.ToString() : "none")}, animating {_demo.Animating}");
        }

        /// The cutaway's rebuild lands off the main thread: wait until the drawn cut is the key's cut.
        private IEnumerator DrawnCutCaughtUp() { int g = 0; while (_demo.DrawnCut != _demo.Cut && g++ < 900) yield return null; yield return Settle(); }

        private IEnumerator Settle()
        {
            int guard = 0;
            while ((_demo.Settling || _demo.Gliding || _demo.Animating) && guard++ < 1200) yield return null;
            yield return Frames(6);
        }

        private OVec AimPoint(VoxelCellId id)
        {
            VoxelViews.FootprintCentre(id.Column, id.Row, out int ac, out int bc);
            VoxelViews.PointFromView(id.View, ac, bc, id.Floor + 0.02, out double x, out double y, out double z);
            return new OVec(x, y, z);
        }
        private IEnumerator AimAt(VoxelCellId id) { var sp = _cam.WorldToScreenPoint(_demo.ToUnity(AimPoint(id))); QueueMouse(new Vector2(sp.x, sp.y)); yield return Frames(4); }
        private IEnumerator Click() { QueueMouse(_pointer, true); yield return Frames(1); QueueMouse(_pointer); yield return Frames(3); }
        private IEnumerator Press(Key key) { Keys(key); yield return Frames(1); Keys(); yield return Frames(3); }
        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        private void QueueMouse(Vector2 p, bool left = false)
        {
            _pointer = p; _mouse.MakeCurrent();
            var s = new MouseState { position = p }; if (left) s = s.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(_mouse, s); if (_manualPump) _pumpPending = true;
        }
        private void Keys(params Key[] keys) { _keyboard.MakeCurrent(); InputSystem.QueueStateEvent(_keyboard, keys.Length > 0 ? new KeyboardState(keys) : new KeyboardState()); if (_manualPump) _pumpPending = true; }
        private static string Id(VoxelCellId? id) => id.HasValue ? id.Value.ToString() : "none";

        private IEnumerator Capture(string name, string note)
        {
            var shot = new Shot { name = name, note = "real in-game frame (the player's own camera, HUD and render; queued virtual input, not a hand): " + note, frame = Time.frameCount,
                                  cut = _demo.DrawnCut == BrickWalkPicking.NoCut ? -1 : _demo.DrawnCut - P.BoardBase, unit = W.Position.ToString(),
                                  a20 = A20 == null ? "not installed" : A20.Status, trianglesHidden = A20 == null ? 0 : A20.TrianglesHidden };
            _report.captures.Add(shot);
            if (!_gpu || string.IsNullOrEmpty(_captureDir)) yield break;
            yield return null;
            _cam.Render();
            var prev = RenderTexture.active; RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false); _full.Apply(false);
            RenderTexture.active = prev;
            Directory.CreateDirectory(_captureDir);
            shot.file = Path.Combine(_captureDir, name + ".png");
            File.WriteAllBytes(shot.file, _full.EncodeToPNG());
        }

        private void Finish(int exitCode, string reason)
        {
            if (_finished) return;
            _finished = true;
            _report.exitCode = exitCode; _report.result = exitCode == 0 ? "PASS" : "FAIL"; _report.failureReason = reason; _report.realtimeSeconds = Time.realtimeSinceStartup;
            try { if (!string.IsNullOrEmpty(_outPath)) { var d = Path.GetDirectoryName(_outPath); if (!string.IsNullOrEmpty(d)) Directory.CreateDirectory(d); File.WriteAllText(_outPath, JsonUtility.ToJson(_report, true)); } }
            catch (Exception e) { Debug.LogError(LogPrefix + "could not write the report: " + e.Message); }
            Debug.Log(LogPrefix + $"{_report.result} exit {exitCode} {reason}; checks {_report.checks.Count(x => x.pass)}/{_report.checks.Count}");
            if (_target != null && _cam != null) { _cam.targetTexture = null; _target.Release(); }
            Application.Quit(exitCode);
        }
    }
}
