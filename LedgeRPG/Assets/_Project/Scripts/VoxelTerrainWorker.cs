using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using UnityEngine;

namespace Magi.LedgeRPG
{
    /// Round 38 (the owner: "I am seeing a lot of freezes now"): measured on round 37's build, every frame over 250 ms was the scaled
    /// body's terrain rebuild - collecting the rings' faces (42-336 ms) and building their meshes (77-432 ms) on the main thread, at
    /// every level change, pan recentre, 12-degree turn and continent jump. The rebuild is now a pure function of a request (TerrainBuild)
    /// run on one worker thread against the worker's OWN planet instance (the planet's caches and the geography's are not thread-safe;
    /// the two instances compute identical cubes: the rule is pure). The main thread keeps drawing and picking the committed ground
    /// until the new one is ready, then swaps it in whole (meshes, the ring list, the corner cache, the drawn-cube set) in one frame.
    /// `--sync-terrain` runs the same function on the main thread (the earlier rounds' timing, for like-for-like self-test runs).
    public sealed class TerrainRequest
    {
        public long Serial;
        public int Level, Needed, Cut;
        public bool Global, Culled, FrustumRings, CubeLocalMeshes, ShapeNear, LegacyGains;
        public double R0, Heading, Tilt, GuidedMaxShift;
        public OVec Centre, Origin, Eye;
        public bool HasView;
        public OVec ViewPos, ViewFwd, ViewRight, ViewUp;
        public double TanH, TanV;
        public string Mode;
    }

    public sealed class StyleMesh
    {
        public int Style;
        public bool Shaped;
        public Vector3[] V, N;
        public int[] T;
        public List<VoxelFace> Owners;
    }

    public sealed class TerrainResult
    {
        public TerrainRequest Req;
        public readonly List<VoxelFace> Fine = new List<VoxelFace>(), Coarse = new List<VoxelFace>();
        public readonly List<(int level, double rIn, double rOut)> RingRadii = new List<(int, double, double)>();
        public readonly HashSet<(int, int, int)> FineDrawn = new HashSet<(int, int, int)>();
        public Dictionary<(int, int, int, int), CubeLocal.Corner> Corners;
        public readonly List<StyleMesh> FineMeshes = new List<StyleMesh>(), CoarseMeshes = new List<StyleMesh>();
        public int Rings, Looked, CulledColumns, LastRingLevel, Shifted;
        public double CollectMs, FillMs, BuildMs;
        public bool OnWorker;
        public Exception Error;
    }

    public static class TerrainBuild
    {
        /// The cutaway (round 24's board, C/V): a level-k cube is hidden when it lies over the board's square at or above the cut.
        public static bool Hidden(int cut, int k, int x, int y, int z)
        {
            if (cut == BrickWalkPicking.NoCut) return false;
            double s = VoxelPlanet.CubeEdge(k);
            if (y * s < cut) return false;
            double cx = (x + 0.5) * s, cz = (z + 0.5) * s;
            return Math.Abs(cx) <= 40 && Math.Abs(cz) <= 40 && y > 0;
        }

        /// The camera's view as a test on world points (metres), widened by `pad` metres (the request carries the pose and the
        /// half-angles' tangents, field of view plus the cull margin).
        public static Func<double, double, double, bool> Visible(TerrainRequest q, double pad)
        {
            var pos = q.ViewPos; var fwd = q.ViewFwd; var right = q.ViewRight; var up = q.ViewUp; double th = q.TanH, tv = q.TanV;
            return (x, y, z) =>
            {
                double dx = x - pos.X, dy = y - pos.Y, dz = z - pos.Z;
                double zf = dx * fwd.X + dy * fwd.Y + dz * fwd.Z;
                if (zf < -pad) return false;
                double zz = Math.Max(zf, 0) + pad;
                return Math.Abs(dx * right.X + dy * right.Y + dz * right.Z) <= th * zz + pad && Math.Abs(dx * up.X + dy * up.Y + dz * up.Z) <= tv * zz + pad;
            };
        }

        /// Round 32: the corners a ring's cube-local mesh may not move (within 4 of its cubes of a seam with another ring).
        public static Func<int, int, int, bool> PinOf(IReadOnlyList<(int level, double rIn, double rOut)> rings, OVec centre, int L)
        {
            foreach (var r in rings)
            {
                if (r.level != L) continue;
                double sl = VoxelPlanet.CubeEdge(L), band = 4 * sl, rIn = r.rIn, rOut = r.rOut;
                var c = centre;
                return (X, Y, Z) =>
                {
                    double dx = X * sl - c.X, dy = Y * sl - c.Y, dz = Z * sl - c.Z, d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    return Math.Abs(d - rOut) < band || (rIn > 0 && Math.Abs(d - rIn) < band);
                };
            }
            return null;
        }

        /// The drawn ground for a request: the faces of every ring (or the whole body), then their meshes, as round 37's main-thread
        /// rebuild made them (the same calls in the same order). `corners` is the corner cache to fill (cleared here).
        public static TerrainResult Build(VoxelPlanet p, TerrainRequest q, Dictionary<(int, int, int, int), CubeLocal.Corner> corners)
        {
            var r = new TerrainResult { Req = q, Corners = corners ?? new Dictionary<(int, int, int, int), CubeLocal.Corner>() };
            var watch = Stopwatch.StartNew();
            r.Corners.Clear();
            int L = q.Level;
            double s = VoxelPlanet.CubeEdge(L);
            if (q.Global)
            {
                int o = (int)Math.Ceiling(p.EqRadius / s) + 2;
                p.CollectFacesBox(L, -o, o, -o, o, -o, o, null, null, r.Fine);
                r.Rings = 1;
                r.LastRingLevel = L;
            }
            else
            {
                for (int j = 0; j < q.Needed; j++)
                {
                    int Lj = L + j;
                    double sj = VoxelPlanet.CubeEdge(Lj);
                    double rOut = q.R0 * Math.Pow(2, j), rIn = j == 0 ? 0 : rOut / 2;
                    int cut = q.Cut;
                    Func<int, int, int, bool> hidden = (x, y, z) => Hidden(cut, Lj, x, y, z);
                    RingOptions opt = null;
                    if (q.FrustumRings) opt = new RingOptions { ParentEdge = true, Skirts = true, Visible = q.Culled && q.HasView ? Visible(q, 3 * sj) : null };
                    r.Looked += p.CollectFacesRing(Lj, q.Centre.X, q.Centre.Y, q.Centre.Z, rIn, rOut, hidden, j == 0 ? r.Fine : r.Coarse, opt);
                    if (opt != null) r.CulledColumns += opt.Culled;
                    r.RingRadii.Add((Lj, rIn, rOut));
                    r.Rings++;
                    r.LastRingLevel = Lj;
                }
            }
            r.CollectMs = watch.Elapsed.TotalMilliseconds;
            var solidOf = new Dictionary<int, Func<int, int, int, bool>>();
            Func<int, int, int, bool> SolidOf(int lv)
            {
                if (solidOf.TryGetValue(lv, out var f)) return f;
                var memo = new Dictionary<(int, int, int), bool>();
                int cut = q.Cut;
                f = (x, y, z) =>
                {
                    if (memo.TryGetValue((x, y, z), out bool b)) return b;
                    b = !Hidden(cut, lv, x, y, z) && p.Solid(lv, x, y, z);
                    if (memo.Count < 2_000_000) memo[(x, y, z)] = b;
                    return b;
                };
                solidOf[lv] = f;
                return f;
            }
            var pinOf = new Dictionary<int, Func<int, int, int, bool>>();
            Func<int, int, int, bool> Pin(int lv)
            {
                if (!pinOf.TryGetValue(lv, out var f)) { f = PinOf(r.RingRadii, q.Centre, lv); pinOf[lv] = f; }
                return f;
            }
            Meshes(r.Fine, q.CubeLocalMeshes && (q.Global || q.ShapeNear), q.Origin, SolidOf, Pin, r.Corners, r.FineMeshes);
            Meshes(r.Coarse, q.CubeLocalMeshes, q.Origin, SolidOf, Pin, r.Corners, r.CoarseMeshes);
            foreach (var f in r.Fine) r.FineDrawn.Add((f.X, f.Y, f.Z));
            foreach (var kv in r.Corners) if (kv.Value.SX != 0 || kv.Value.SY != 0 || kv.Value.SZ != 0) r.Shifted++;
            r.BuildMs = watch.Elapsed.TotalMilliseconds;
            r.FillMs = r.BuildMs - r.CollectMs;
            return r;
        }

        /// One mesh per style, in the order the styles first appear (round 32 adjudication: face i of a style owns vertices 4i..4i+3).
        private static void Meshes(List<VoxelFace> faces, bool shaped, OVec origin, Func<int, Func<int, int, int, bool>> solidOf,
                                   Func<int, Func<int, int, int, bool>> pinOf, Dictionary<(int, int, int, int), CubeLocal.Corner> corners, List<StyleMesh> into)
        {
            var index = new Dictionary<int, int>();
            var groups = new List<(List<float> p, List<float> n, List<int> t, List<VoxelFace> owners, int style)>();
            foreach (var f in faces)
            {
                if (!index.TryGetValue(f.Style, out int gi)) { gi = groups.Count; index[f.Style] = gi; groups.Add((new List<float>(), new List<float>(), new List<int>(), new List<VoxelFace>(), f.Style)); }
                var g = groups[gi];
                g.owners.Add(f);
                if (shaped) VoxelMesh.AppendDeformedFace(f, origin.X, origin.Y, origin.Z, solidOf(f.Level), pinOf(f.Level), corners, g.p, g.n, g.t);
                else VoxelMesh.AppendFace(f, origin.X, origin.Y, origin.Z, g.p, g.n, g.t);
            }
            foreach (var g in groups)
            {
                int nv = g.p.Count / 3;
                var v = new Vector3[nv]; var n = new Vector3[nv];
                for (int i = 0, j = 0; i < nv; i++, j += 3) { v[i] = new Vector3(g.p[j], g.p[j + 1], g.p[j + 2]); n[i] = new Vector3(g.n[j], g.n[j + 1], g.n[j + 2]); }
                into.Add(new StyleMesh { Style = g.style, Shaped = shaped, V = v, N = n, T = g.t.ToArray(), Owners = g.owners });
            }
        }
    }

    /// One worker thread building terrain requests one at a time against its own planet. Submit hands it the request (the main thread
    /// never waits); Done/Result are read on the main thread.
    public sealed class VoxelTerrainWorker
    {
        public sealed class Job
        {
            public TerrainRequest Request;
            public Dictionary<(int, int, int, int), CubeLocal.Corner> Corners;
            public volatile bool Done;
            public TerrainResult Result;
        }

        private readonly Func<VoxelPlanet> _makePlanet;
        private readonly Func<VoxelPlanet, Func<int, double, double, double, double>> _trueDepth;
        private readonly Func<VoxelPlanet, Func<int, double, double, double, bool>> _band;
        private readonly object _gate = new object();
        private Job _next;
        private Thread _thread;
        private VoxelPlanet _planet;
        private volatile bool _stop;
        // round 38 review: written on the worker, read on the main thread (Interlocked / Volatile, not plain fields)
        private int _built;
        private double _planetBuildMs;
        public int Built => Volatile.Read(ref _built);
        public double PlanetBuildMs => Volatile.Read(ref _planetBuildMs);

        /// Round 38 review: ends the thread (the demo calls it when it is destroyed or the player quits); a build in progress finishes
        /// first. A job submitted after Stop is never built.
        public void Stop()
        {
            lock (_gate) { _stop = true; _next = null; Monitor.PulseAll(_gate); }
        }

        public VoxelTerrainWorker(Func<VoxelPlanet> makePlanet, Func<VoxelPlanet, Func<int, double, double, double, double>> trueDepth,
                                  Func<VoxelPlanet, Func<int, double, double, double, bool>> band)
        {
            _makePlanet = makePlanet; _trueDepth = trueDepth; _band = band;
        }

        public Job Submit(TerrainRequest q, Dictionary<(int, int, int, int), CubeLocal.Corner> corners)
        {
            var job = new Job { Request = q, Corners = corners };
            lock (_gate)
            {
                if (_stop) return job;
                _next = job;
                if (_thread == null) { _thread = new Thread(Loop) { IsBackground = true, Name = "VoxelTerrainWorker" }; _thread.Start(); }
                Monitor.Pulse(_gate);
            }
            return job;
        }

        private void Loop()
        {
            while (true)
            {
                Job job;
                lock (_gate)
                {
                    while (_next == null && !_stop) Monitor.Wait(_gate);
                    if (_stop) return;
                    job = _next; _next = null;
                }
                try
                {
                    if (_planet == null)
                    {
                        var w = Stopwatch.StartNew();
                        _planet = _makePlanet();
                        CubeLocal.TrueDepth = _trueDepth(_planet);
                        CubeLocal.LegacyBand = _band(_planet);
                        Volatile.Write(ref _planetBuildMs, w.Elapsed.TotalMilliseconds);
                    }
                    CubeLocal.LegacyGains = job.Request.LegacyGains;
                    CubeLocal.GuidedMaxShift = job.Request.GuidedMaxShift;
                    var r = TerrainBuild.Build(_planet, job.Request, job.Corners);
                    r.OnWorker = true;
                    job.Result = r;
                    Interlocked.Increment(ref _built);
                }
                catch (Exception e)
                {
                    job.Result = new TerrainResult { Req = job.Request, Error = e, Corners = job.Corners };
                }
                job.Done = true;
            }
        }
    }
}

namespace Magi.LedgeRPG
{
    /// Round 38: the hover's route preview off the main thread. Measured on round 38 b2, the only frames left over 33 ms in normal
    /// input were the preview's search (VoxelRoute.Find/FindCoarse: 60-90 ms for a far target at x64): the preview now plans on its own
    /// thread against its own planet (the search is a pure function of the planet, the unit's cell and the target), and appears when the
    /// plan lands. A click still plans on the spot when no plan is ready (preview = commit is unchanged). The newest request wins.
    public sealed class VoxelPlanWorker
    {
        public sealed class Job
        {
            public VoxelCellId From, To;
            public long Stamp;
            public volatile bool Done;
            public VoxelPlan Result;
            public double Ms;
            public Exception Error;
        }

        private readonly Func<VoxelPlanet> _makePlanet;
        private readonly object _gate = new object();
        private Job _next;
        private Thread _thread;
        private VoxelPlanet _planet;
        private volatile bool _stop;
        private int _planned;
        public int Planned => Volatile.Read(ref _planned);

        /// Round 38 review: ends the thread (as VoxelTerrainWorker.Stop).
        public void Stop()
        {
            lock (_gate) { _stop = true; _next = null; Monitor.PulseAll(_gate); }
        }

        public VoxelPlanWorker(Func<VoxelPlanet> makePlanet) { _makePlanet = makePlanet; }

        public Job Submit(VoxelCellId from, VoxelCellId to, long stamp)
        {
            var job = new Job { From = from, To = to, Stamp = stamp };
            lock (_gate)
            {
                if (_stop) return job;
                _next = job;
                if (_thread == null) { _thread = new Thread(Loop) { IsBackground = true, Name = "VoxelPlanWorker" }; _thread.Start(); }
                Monitor.Pulse(_gate);
            }
            return job;
        }

        private void Loop()
        {
            while (true)
            {
                Job job;
                lock (_gate)
                {
                    while (_next == null && !_stop) Monitor.Wait(_gate);
                    if (_stop) return;
                    job = _next; _next = null;
                }
                try
                {
                    if (_planet == null) _planet = _makePlanet();
                    var w = Stopwatch.StartNew();
                    job.Result = job.To.Level == 0 ? VoxelRoute.Find(_planet, job.From, job.To) : VoxelRoute.FindCoarse(_planet, job.From, job.To);
                    job.Ms = w.Elapsed.TotalMilliseconds;
                    Interlocked.Increment(ref _planned);
                }
                catch (Exception e) { job.Error = e; }
                job.Done = true;
            }
        }
    }
}
