using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeRPG
{
    /// Round 35 part 3, round 36 part A: a DIAGNOSTIC of the scaled body's drawn rings at the rim, camera levels 21 and 22 (the
    /// owner: "artifacts at the border, for example at zooms k = 21 and k = 22"; round 36: "Let's try to fix those wall issues").
    /// It changes nothing play draws. At each pose it draws the terrain twice at the SAME camera - with the old rule
    /// (VoxelPlanet.LegacyAirSideFaces, the comparison switch) and with the fix - and measures each three ways:
    ///   occupancy      each drawn face put to the body (VoxelWallAudit): is its own cube solid, is the cube across it air;
    ///   emitted faces  the faces the demo drew (FacesNow), walls counted per the view that EMITTED them (round 35 used the local
    ///                  up's main axis, which near the equator skipped or split curtains - the review finding; its count is kept
    ///                  alongside as "local-up" for comparison);
    ///   visible pixels the two frames, rendered offscreen at 1280 x 720 with the HUD hidden (H), differenced; the changed pixels
    ///                  inside and outside the projected squares of the faces the fix removed; and, of the pixels that turned to
    ///                  space, how many look along a ray that meets the true lens (a hole would) and how many pass beside it.
    /// Poses: round 35's twelve (default, oblique, topdown, pan, rim, rim-oblique at k 21 and 22), the k 20 and k 23 controls, plus
    /// round 36's north/south pair (the rim pose on the south face) and a silhouette view (the rim, tilt 15, looking outward);
    /// with ExtraK21Arg, eight more k = 21 rim views after them (round 36 review), each marked extra.
    /// Launch with VoxelPlanetDemo.FlagArg, VoxelPlanetDemo.ScaledArg and FlagArg.
    public sealed class VoxelBorderProbe : MonoBehaviour
    {
        public const string FlagArg = "--border-probe";
        public const string OutArg = "--border-probe-out";
        public const string CaptureArg = "--border-probe-capture";
        /// Round 36 review: eight more k = 21 views of the rim (other tilts and headings), after the eighteen, to look for a k = 21
        /// view in which the removed curtains are on screen (the eighteen's eight k = 21 views showed 0 to 8 changed pixels).
        public const string ExtraK21Arg = "--border-probe-extra-k21";
        private const string LogPrefix = "[VoxelBorderProbe] ";
        public const int Width = 1280, Height = 720;

        [Serializable] public class Counts
        {
            public int faces, fineFaces, coarseFaces, topFaces, topOnAir, sideFaces, sideOnAir, sideOnAirCurtain, sideOnAirFloorOrSkirt, sideCovered, sideExposedSolid;
            public int sideUnknownView, sideAmbiguousView, walls, wallsAtLeast3, wallsAtLeast5, wallsAtLeast9, maxWall, tallWallFaces, tallWallFacesOnAir;
            public int localUpWallsAtLeast5, localUpMaxWall;
            public string histogram;
        }
        [Serializable] public class WallRow { public int level, cubes, onAir, covered; public string view, dir, where; public double axisKm, aboveEquatorKm, fromRimKm; }
        [Serializable] public class PoseRow
        {
            public string pose, note, camera, cameraAfter, ringRadii, representation, fileBefore, fileAfter, fileDiff;
            public int k, drawnLevel, lastRingLevel, ringCount;
            public bool sameCamera;
            public double distanceKm, tiltDeg, headingDeg, focusAxisKm, focusAboveEquatorKm, msBefore, msAfter;
            public Counts before = new Counts(), after = new Counts();
            public int removedFaces, removedOnAir, addedFaces;
            public int pixelsChanged, pixelsChangedInMask, pixelsChangedOutsideMask, maskPixels, turnedToSpace, turnedToSpaceRayHitsLens, turnedToSpaceRayMisses;
            /// Round 36 review: pixels with ANY change in a channel (no threshold), and of them outside the mask; and the turned-to-space
            /// rays by the earlier 2,048-step march (the count above is now the exact VoxelPlanet.RayHitsBody).
            public int pixelsChangedAny, pixelsChangedAnyOutsideMask, turnedToSpaceRayHitsLensMarch;
            public bool extra;
            public List<WallRow> tallestBefore = new List<WallRow>();
            /// Round 36: walls of 5 or more cubes the fix leaves (every one on cubes the body contains): what they are and where.
            public List<WallRow> tallAfter = new List<WallRow>();
            public string ringRadiiAfter;
        }
        [Serializable] public class Report
        {
            public string result, commandLine, unityVersion, graphicsDeviceType, screen, body, hud;
            public float realtimeSeconds;
            public List<PoseRow> poses = new List<PoseRow>();
            public List<string> notes = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        private readonly Report _report = new Report();
        private string _outPath, _captureDir;
        private VoxelPlanetDemo _demo;
        private Camera _cam;
        private Keyboard _keyboard;
        private Mouse _mouse;
        private RenderTexture _target;
        private Texture2D _full;
        private bool _gpu, _done, _extraK21;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return;
            var go = new GameObject(nameof(VoxelBorderProbe));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<VoxelBorderProbe>();
            t._outPath = Arg(args, OutArg);
            t._captureDir = Arg(args, CaptureArg);
            t._extraK21 = Array.IndexOf(args, ExtraK21Arg) >= 0;
            t._report.commandLine = string.Join(" ", args);
        }

        private static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private void Start()
        {
            Application.logMessageReceived += OnLog;
            StartCoroutine(Run());
        }

        private void OnDestroy() => Application.logMessageReceived -= OnLog;

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (condition.StartsWith(LogPrefix, StringComparison.Ordinal)) return;
            if (type != LogType.Log && _report.errorsLogged.Count < 40) _report.errorsLogged.Add(type + ": " + condition);
        }

        private VoxelPlanet P => _demo.Planet;

        private void Update()
        {
            if (!_done && Time.realtimeSinceStartup > 2400f) Finish("timed out");
        }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            _report.unityVersion = Application.unityVersion;
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            _gpu = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            while (true)
            {
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                if (_demo != null && _demo.Ready) break;
                yield return null;
            }
            if (!P.Procedural) { _report.notes.Add("not the scaled body: launch with --cube-planet --scaled"); Finish("FAIL"); yield break; }
            _cam = _demo.ViewCamera;
            _report.body = $"rim (equator) {P.Lens.RimRadius / 1000:#,0.0} km from the axis (y); pole {P.PolarRadius / 1000:#,0.0} km from the centre; ColumnDepthCubes {VoxelPlanet.ColumnDepthCubes}";
            _mouse = InputSystem.AddDevice<Mouse>("BorderProbeMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("BorderProbeKeyboard");
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(-10f, -10f) });
            for (int i = 0; i < 5; i++) yield return null;
            yield return Tap(Key.H);                                   // the HUD hidden (production key), so the frames compare the ground only
            _report.hud = _demo.HudShown ? "HUD still shown" : "HUD hidden with H";
            if (_gpu)
            {
                _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
                _target.Create();
                _cam.targetTexture = _target;
                _full = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            }
            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera pixelRect {_cam.pixelRect}; frames {(_gpu ? "offscreen 1280x720" : "none (-nographics)")}";

            foreach (int k in new[] { 21, 22 })
            {
                yield return Pose(k, "default", "the start view (the focus at the start cell, heading 0, tilt 55)", null, 0, 0);
                yield return Pose(k, "oblique", "the start view, Page Down x4 (tilt 15)", null, -4, 0);
                yield return Pose(k, "topdown", "the start view, Page Up x4 (tilt 89)", null, +4, 0);
                yield return Pose(k, "pan", "the focus moved half the camera's distance along the view's forward line, on the surface", "pan", 0, 0);
                yield return Pose(k, "rim", "the focus on the north face 0.5% of the rim radius in from the rim, tilt 55", "rim", 0, 0);
                yield return Pose(k, "rim-oblique", "the same rim focus, tilt 15", "rim", -4, 0);
            }
            yield return Pose(20, "rim", "control: the rim pose one camera level nearer (k = 20)", "rim", 0, 0);
            yield return Pose(23, "rim", "control: the rim pose one camera level farther (k = 23, the whole-body path)", "rim", 0, 0);
            yield return Pose(21, "rim-south", "round 36: the rim pose on the SOUTH face (the north/south pair with k21 rim)", "rim-south", 0, 0);
            yield return Pose(22, "rim-south", "round 36: the rim pose on the SOUTH face (the north/south pair with k22 rim)", "rim-south", 0, 0);
            yield return Pose(21, "silhouette", "round 36: the rim focus, tilt 15, turned 180 degrees (E x12): looking outward across the rim, its edge against space", "rim", -4, 12);
            yield return Pose(22, "silhouette", "round 36: the rim focus, tilt 15, turned 180 degrees (E x12): looking outward across the rim, its edge against space", "rim", -4, 12);
            if (_extraK21)
            {
                // round 36 review: added after the eighteen, marked extra (not part of the before-the-fix hypothesis test)
                int first = _report.poses.Count;
                yield return Pose(21, "rim-tilt35", "review extra: the rim focus, Page Down x2 (tilt 35)", "rim", -2, 0);
                yield return Pose(21, "rim-tilt75", "review extra: the rim focus, Page Up x2 (tilt 75)", "rim", +2, 0);
                yield return Pose(21, "rim-heading45-tilt35", "review extra: the rim focus, tilt 35, turned 45 degrees (E x3)", "rim", -2, 3);
                yield return Pose(21, "rim-heading90", "review extra: the rim focus, tilt 55, turned 90 degrees (E x6): along the rim", "rim", 0, 6);
                yield return Pose(21, "rim-heading270", "review extra: the rim focus, tilt 55, turned 270 degrees (E x18): along the rim the other way", "rim", 0, 18);
                yield return Pose(21, "rim-heading90-tilt15", "review extra: the rim focus, tilt 15, turned 90 degrees (E x6)", "rim", -4, 6);
                yield return Pose(21, "rim-heading270-tilt15", "review extra: the rim focus, tilt 15, turned 270 degrees (E x18)", "rim", -4, 18);
                yield return Pose(21, "rim-south-tilt15", "review extra: the SOUTH rim focus, tilt 15", "rim-south", -4, 0);
                for (int i = first; i < _report.poses.Count; i++) _report.poses[i].extra = true;
            }
            P.LegacyAirSideFaces = false;
            Finish("DONE");
        }

        private IEnumerator Tap(Key key)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private IEnumerator Settle()
        {
            for (int i = 0; i < 3; i++) yield return null;
            float until = Time.realtimeSinceStartup + 60f;
            while ((_demo.Gliding || _demo.Settling) && Time.realtimeSinceStartup < until) yield return null;
            for (int i = 0; i < 8; i++) yield return null;
        }

        private IEnumerator Pose(int k, string name, string note, string focus, int tiltPresses, int headingPresses)
        {
            var row = new PoseRow { pose = name, note = note, k = k };
            P.LegacyAirSideFaces = true;                               // the old rule first
            _demo.ResetView();
            _demo.SetZoom(k);
            yield return Settle();
            if (focus == "pan")
            {
                _demo.Pose(out var pos, out var target, out var up);
                var fwd = target - pos;
                fwd = fwd - up * fwd.Dot(up);
                var moved = _demo.Focus + fwd.Normalized() * (0.5 * _demo.ViewDistance);
                P.LocalUp(moved.X, moved.Y, moved.Z, out double ux, out double uy, out double uz, out double h);
                _demo.SetFocus(moved - new OVec(ux, uy, uz) * h);
            }
            else if (focus == "rim" || focus == "rim-south")
            {
                double r = 0.995 * P.Lens.RimRadius;
                var p0 = new OVec(r, (focus == "rim" ? 1 : -1) * P.Lens.HeightAt(r), 0);
                P.LocalUp(p0.X, p0.Y, p0.Z, out double ux, out double uy, out double uz, out double h);
                _demo.SetFocus(p0 - new OVec(ux, uy, uz) * h);
            }
            for (int i = 0; i < Math.Abs(tiltPresses); i++) yield return Tap(tiltPresses > 0 ? Key.PageUp : Key.PageDown);
            for (int i = 0; i < headingPresses; i++) yield return Tap(Key.E);
            yield return Settle();
            // the old rule drawn again AT this camera (the frustum's culling is decided when the ground is drawn, and the ground was
            // drawn while the camera still moved): off and on, so both drawings below see the same camera
            P.LegacyAirSideFaces = false;
            yield return Settle();
            P.LegacyAirSideFaces = true;
            yield return Settle();
            row.camera = CameraText(out double distance);
            row.distanceKm = distance / 1000; row.tiltDeg = _demo.TiltDeg; row.headingDeg = _demo.HeadingDeg;
            row.drawnLevel = _demo.DrawnLevel; row.lastRingLevel = _demo.LastRingLevel; row.ringCount = _demo.RingCount; row.representation = _demo.DrawnRepresentation;
            row.ringRadii = string.Join("; ", _demo.RingRadii.Select(r => $"level {r.level}: {r.rIn / 1000:#,0.#} to {r.rOut / 1000:#,0.#} km"));
            row.focusAxisKm = Math.Sqrt(_demo.Focus.X * _demo.Focus.X + _demo.Focus.Z * _demo.Focus.Z) / 1000; row.focusAboveEquatorKm = _demo.Focus.Y / 1000;
            row.msBefore = _demo.LastTerrainMs;
            var facesBefore = Faces();
            Measure(row.before, facesBefore, row, true);
            Color32[] pixBefore = null;
            if (_gpu) { pixBefore = Render(); row.fileBefore = Save($"k{k}-{name}-before", pixBefore); }
            // the fix, the same camera: the switch is part of the demo's mode key, so the terrain redraws
            P.LegacyAirSideFaces = false;
            yield return Settle();
            row.cameraAfter = CameraText(out double _);
            row.sameCamera = row.cameraAfter == row.camera;
            row.ringRadiiAfter = string.Join("; ", _demo.RingRadii.Select(r => $"level {r.level}: {r.rIn / 1000:#,0.#} to {r.rOut / 1000:#,0.#} km"));
            row.msAfter = _demo.LastTerrainMs;
            var facesAfter = Faces();
            Measure(row.after, facesAfter, row, false);
            var setAfter = new HashSet<(int, int, int, int, byte)>(facesAfter.Select(f => (f.Level, f.X, f.Y, f.Z, f.Dir)));
            var setBefore = new HashSet<(int, int, int, int, byte)>(facesBefore.Select(f => (f.Level, f.X, f.Y, f.Z, f.Dir)));
            var removed = facesBefore.Where(f => !setAfter.Contains((f.Level, f.X, f.Y, f.Z, f.Dir))).ToList();
            row.removedFaces = removed.Count;
            row.removedOnAir = removed.Count(f => !P.Solid(f.Level, f.X, f.Y, f.Z));
            row.addedFaces = facesAfter.Count(f => !setBefore.Contains((f.Level, f.X, f.Y, f.Z, f.Dir)));
            if (_gpu)
            {
                var pixAfter = Render();
                row.fileAfter = Save($"k{k}-{name}-after", pixAfter);
                PixelDiff(row, pixBefore, pixAfter, removed);
            }
            _report.poses.Add(row);
            Log($"k {k} {name}: same camera {row.sameCamera}; level {row.drawnLevel}; before: side {row.before.sideFaces}, on air {row.before.sideOnAir}, walls>=5 {row.before.wallsAtLeast5} (local-up {row.before.localUpWallsAtLeast5}), max {row.before.maxWall}; " +
                $"after: on air {row.after.sideOnAir}, walls>=5 {row.after.wallsAtLeast5}, max {row.after.maxWall}; removed {row.removedFaces} (on air {row.removedOnAir}), added {row.addedFaces}; " +
                $"pixels changed {row.pixelsChanged} (in mask {row.pixelsChangedInMask}, outside {row.pixelsChangedOutsideMask}); to space {row.turnedToSpace} (ray hits lens {row.turnedToSpaceRayHitsLens})");
        }

        private List<VoxelFace> Faces()
        {
            var list = new List<VoxelFace>(_demo.FacesNow(true));
            list.AddRange(_demo.FacesNow(false));
            return list;
        }

        private string CameraText(out double distance)
        {
            _demo.Pose(out var pos, out var target, out var up, out distance);
            return $"position ({pos.X:R}, {pos.Y:R}, {pos.Z:R}); target ({target.X:R}, {target.Y:R}, {target.Z:R}); up ({up.X:R}, {up.Y:R}, {up.Z:R}); fov {VoxelZoom.FovDeg}";
        }

        private void Measure(Counts c, List<VoxelFace> faces, PoseRow row, bool keepTallest)
        {
            var a = VoxelWallAudit.Audit(P, faces);
            c.faces = a.Faces; c.fineFaces = _demo.DrawnFineFaces; c.coarseFaces = _demo.DrawnCoarseFaces;
            c.topFaces = a.TopFaces; c.topOnAir = a.TopOnAir; c.sideFaces = a.SideFaces; c.sideOnAir = a.SideOnAir; c.sideOnAirCurtain = a.SideOnAirCurtain;
            c.sideOnAirFloorOrSkirt = a.SideOnAirFloorOrSkirt; c.sideCovered = a.SideCovered; c.sideExposedSolid = a.SideExposedSolid;
            c.sideUnknownView = a.SideUnknownView; c.sideAmbiguousView = a.SideAmbiguousView; c.walls = a.Runs; c.wallsAtLeast3 = a.RunsAtLeast3;
            c.wallsAtLeast5 = a.RunsAtLeast5; c.wallsAtLeast9 = a.RunsAtLeast9; c.maxWall = a.MaxRun; c.tallWallFaces = a.TallRunFaces; c.tallWallFacesOnAir = a.TallRunFacesOnAir;
            c.histogram = a.HistogramText;
            LocalUpWalls(faces, out c.localUpWallsAtLeast5, out c.localUpMaxWall);
            double R = P.Lens.RimRadius;
            var rows = keepTallest ? a.RunList.OrderByDescending(r => r.Cubes).Take(8) : a.RunList.Where(r => r.Cubes >= 5).OrderByDescending(r => r.Cubes).Take(12);
            foreach (var r in rows)
            {
                double axis = Math.Sqrt(r.TopX * r.TopX + r.TopZ * r.TopZ);
                (keepTallest ? row.tallestBefore : row.tallAfter).Add(new WallRow
                {
                    level = r.Level, cubes = r.Cubes, onAir = r.OwnAir, covered = r.Covered, view = ((VoxelView)r.View).ToString(), dir = new[] { "+x", "-x", "+y", "-y", "+z", "-z" }[r.Dir],
                    axisKm = axis / 1000, aboveEquatorKm = r.TopY / 1000, fromRimKm = (R - axis) / 1000, where = Math.Abs(R - axis) <= 64 * VoxelPlanet.CubeEdge(r.Level) ? "rim" : "inland",
                });
            }
        }

        /// Round 35's count, kept for comparison: walls stacked along the main axis of the local up at the face's cube.
        private void LocalUpWalls(List<VoxelFace> faces, out int atLeast5, out int max)
        {
            var set = new HashSet<(int, int, int, int, int)>();
            var side = new List<(VoxelFace f, int axis, int sign)>();
            foreach (var f in faces)
            {
                double e = VoxelPlanet.CubeEdge(f.Level);
                P.LocalUp((f.X + 0.5) * e, (f.Y + 0.5) * e, (f.Z + 0.5) * e, out double ux, out double uy, out double uz, out double _);
                double ax = Math.Abs(ux), ay = Math.Abs(uy), az = Math.Abs(uz);
                int a = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;
                int s = (a == 0 ? ux : a == 1 ? uy : uz) >= 0 ? 1 : -1;
                if (f.Dir / 2 == a) continue;
                set.Add((f.Level, f.X, f.Y, f.Z, f.Dir));
                side.Add((f, a, s));
            }
            atLeast5 = 0; max = 0;
            foreach (var (f, axis, sign) in side)
            {
                int bx = f.X - (axis == 0 ? sign : 0), by = f.Y - (axis == 1 ? sign : 0), bz = f.Z - (axis == 2 ? sign : 0);
                if (set.Contains((f.Level, bx, by, bz, f.Dir))) continue;
                int n = 0, x = f.X, y = f.Y, z = f.Z;
                while (set.Contains((f.Level, x, y, z, f.Dir))) { n++; x += axis == 0 ? sign : 0; y += axis == 1 ? sign : 0; z += axis == 2 ? sign : 0; }
                if (n >= 5) atLeast5++;
                max = Math.Max(max, n);
            }
        }

        // ------------------------------------------------------------------ frames

        private Color32[] Render()
        {
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            return _full.GetPixels32();
        }

        private string Save(string stem, Color32[] px)
        {
            if (string.IsNullOrEmpty(_captureDir)) return "";
            Directory.CreateDirectory(_captureDir);
            var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply(false);
            string file = Path.Combine(_captureDir, stem + ".png");
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Destroy(tex);
            return file;
        }

        /// Screen point (pixels from the bottom left) of a world point, through the demo's own camera pose.
        private bool Project(OVec p, OVec pos, OVec fwd, OVec right, OVec up, double focal, out float sx, out float sy)
        {
            var d = p - pos;
            double z = d.Dot(fwd);
            sx = sy = 0;
            if (z <= 0) return false;
            sx = (float)(Width / 2.0 + d.Dot(right) / z * focal);
            sy = (float)(Height / 2.0 + d.Dot(up) / z * focal);
            return true;
        }

        private void PixelDiff(PoseRow row, Color32[] a, Color32[] b, List<VoxelFace> removed)
        {
            _demo.Pose(out var pos, out var target, out var upHint, out double _);
            var fwd = (target - pos).Normalized();
            var right = upHint.Cross(fwd).Normalized();
            var up = fwd.Cross(right).Normalized();
            double focal = (Height / 2.0) / Math.Tan(VoxelZoom.FovDeg * 0.5 * Math.PI / 180.0);
            // the mask: the screen squares of the removed faces, widened by 3 pixels (the far rings' corners are shifted by their shaping)
            var mask = new bool[Width * Height];
            foreach (var f in removed)
            {
                double e = VoxelPlanet.CubeEdge(f.Level);
                int axis = f.Dir / 2; bool plus = f.Dir % 2 == 0;
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                bool any = false;
                for (int c = 0; c < 4; c++)
                {
                    double[] q = { f.X, f.Y, f.Z };
                    q[axis] += plus ? 1 : 0;
                    int o1 = (axis + 1) % 3, o2 = (axis + 2) % 3;
                    q[o1] += c & 1; q[o2] += (c >> 1) & 1;
                    if (!Project(new OVec(q[0] * e, q[1] * e, q[2] * e), pos, fwd, right, up, focal, out float sx, out float sy)) continue;
                    any = true;
                    x0 = Math.Min(x0, sx); y0 = Math.Min(y0, sy); x1 = Math.Max(x1, sx); y1 = Math.Max(y1, sy);
                }
                if (!any) continue;
                int ix0 = Math.Max(0, (int)Math.Floor(x0) - 3), iy0 = Math.Max(0, (int)Math.Floor(y0) - 3), ix1 = Math.Min(Width - 1, (int)Math.Ceiling(x1) + 3), iy1 = Math.Min(Height - 1, (int)Math.Ceiling(y1) + 3);
                if (ix1 - ix0 > Width || iy1 - iy0 > Height) continue;
                for (int y = iy0; y <= iy1; y++) for (int x = ix0; x <= ix1; x++) mask[y * Width + x] = true;
            }
            var clear = _cam.backgroundColor;
            // the clear colour as the frame stores it (a Color is given in the gamma space the 8-bit frame is read back in)
            byte cr = (byte)Mathf.RoundToInt(clear.r * 255), cg = (byte)Mathf.RoundToInt(clear.g * 255), cb = (byte)Mathf.RoundToInt(clear.b * 255);
            var diff = new Color32[a.Length];
            double R = P.Lens.RimRadius;
            for (int i = 0; i < a.Length; i++)
            {
                if (mask[i]) row.maskPixels++;
                if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b) { row.pixelsChangedAny++; if (!mask[i]) row.pixelsChangedAnyOutsideMask++; }
                bool changed = Math.Abs(a[i].r - b[i].r) > 20 || Math.Abs(a[i].g - b[i].g) > 20 || Math.Abs(a[i].b - b[i].b) > 20;
                diff[i] = changed ? (mask[i] ? new Color32(255, 40, 40, 255) : new Color32(255, 230, 0, 255)) : new Color32((byte)(b[i].r / 3), (byte)(b[i].g / 3), (byte)(b[i].b / 3), 255);
                if (!changed) continue;
                row.pixelsChanged++;
                if (mask[i]) row.pixelsChangedInMask++; else row.pixelsChangedOutsideMask++;
                bool space = Math.Abs(b[i].r - cr) <= 8 && Math.Abs(b[i].g - cg) <= 8 && Math.Abs(b[i].b - cb) <= 8;
                if (!space) continue;
                row.turnedToSpace++;
                // the pixel's ray against the true lens: exact (VoxelPlanet.RayHitsBody, both domes of the profile; round 36 review),
                // and the earlier march through the bounding sphere (r <= rim and |y| <= its height there) kept alongside
                int px = i % Width, py = i / Width;
                var dir = (fwd * focal + right * (px + 0.5 - Width / 2.0) + up * (py + 0.5 - Height / 2.0)).Normalized();
                if (P.RayHitsBody(pos.X, pos.Y, pos.Z, dir.X, dir.Y, dir.Z, out double _, out double _, out double _, out double _)) row.turnedToSpaceRayHitsLens++; else row.turnedToSpaceRayMisses++;
                if (RayMeetsLens(pos, dir, R)) row.turnedToSpaceRayHitsLensMarch++;
            }
            row.fileDiff = Save($"k{row.k}-{row.pose}-diff", diff);
        }

        private bool RayMeetsLens(OVec o, OVec d, double R)
        {
            double br = P.BoundingRadius;
            double bq = o.Dot(d), cq = o.Dot(o) - br * br, disc = bq * bq - cq;
            if (disc <= 0) return false;
            double sq = Math.Sqrt(disc), t0 = Math.Max(0, -bq - sq), t1 = -bq + sq;
            if (t1 <= 0) return false;
            for (int i = 0; i <= 2048; i++)
            {
                var p = o + d * (t0 + (t1 - t0) * i / 2048.0);
                double r = Math.Sqrt(p.X * p.X + p.Z * p.Z);
                if (r <= R && Math.Abs(p.Y) <= P.Lens.HeightAt(r)) return true;
            }
            return false;
        }

        private void Finish(string result)
        {
            if (_done) return;
            _done = true;
            _report.result = result;
            _report.realtimeSeconds = Time.realtimeSinceStartup;
            try
            {
                if (!string.IsNullOrEmpty(_outPath))
                {
                    var dir = Path.GetDirectoryName(_outPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(_outPath, JsonUtility.ToJson(_report, true));
                }
            }
            catch (Exception e) { Debug.LogError(LogPrefix + "could not write the report: " + e.Message); }
            Log(result + "; poses " + _report.poses.Count);
            if (_target != null && _cam != null) { _cam.targetTexture = null; _target.Release(); }
            Application.Quit(0);
        }

        private static void Log(string message) => Debug.Log(LogPrefix + message);
    }
}
