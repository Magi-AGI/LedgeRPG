using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Magi.LedgeRPG
{
    /// Round 37 (the owner: "if there's air locations, we should kind of represent those with either clouds or we could start to look
    /// at floating islands as another alternative"): clouds, the cheaper first pass (no floating islands this pass). Lightweight and
    /// bound to places: puffs stand over the northern face where the Wheel's Air share (Pfi and Quae, PlanetGeography.Sample.Air) is
    /// well above its even share, on a fixed grid in plan coordinates thinned by the same deterministic noise, each at CloudLiftM above
    /// the lifted surface, sized by the Air share. One mesh, built once; drawn at the regional and whole-world zooms (camera level
    /// ShowFromK and up), hidden nearer in. Visual only: a cloud is not ground (the pointer and the hex pick pass through it).
    public sealed class PlanetClouds : MonoBehaviour
    {
        public const double GridM = 520e3, CloudLiftM = 260e3, AirAbove = 0.30;
        public const int ShowFromK = 22;

        public int Puffs { get; private set; }
        public bool Shown => _mr != null && _mr.enabled;
        public MeshRenderer Renderer => _mr;
        /// The puffs' centres (world metres) and horizontal radii, for the self-test.
        public readonly List<(OVec centre, double radius, double air)> Centres = new List<(OVec, double, double)>();
        /// Test only: hide the clouds whatever the zoom.
        public static bool Suppressed;

        private VoxelPlanetDemo _demo;
        private MeshRenderer _mr;
        private Transform _t;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, VoxelPlanetDemo.FlagArg) < 0 || Array.IndexOf(args, VoxelPlanetDemo.ScaledArg) < 0) return;
            var go = new GameObject(nameof(PlanetClouds));
            DontDestroyOnLoad(go);
            go.AddComponent<PlanetClouds>();
        }

        private void Update()
        {
            if (_demo == null) { _demo = FindAnyObjectByType<VoxelPlanetDemo>(); if (_demo == null) return; }
            if (!_demo.Ready || _demo.Planet == null || !_demo.Planet.Procedural) return;
            if (_demo.Planet.Geo == null) { enabled = false; return; }                 // round 36's body: no clouds
            if (_mr == null) Build();
            _t.localPosition = VoxelPlanetDemo.V(new OVec(0, 0, 0));                     // the world's centre, as the floating origin moves
            _mr.enabled = !Suppressed && Puffs > 0 && _demo.ZoomLevel >= ShowFromK;
        }

        private void Build()
        {
            var p = _demo.Planet;
            var geo = p.Geo;
            var go = new GameObject("Clouds (the Wheel's Air)");
            go.transform.SetParent(_demo.transform, false);
            _t = go.transform;
            var mf = go.AddComponent<MeshFilter>();
            _mr = go.AddComponent<MeshRenderer>();
            _mr.shadowCastingMode = ShadowCastingMode.Off;
            _mr.receiveShadows = false;
            PaperMaterials.Paint(_mr, new Color(1f, 1f, 1f));
            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var tris = new List<int>();
            int n = (int)Math.Ceiling(geo.Reach / GridM);
            for (int i = -n; i <= n; i++)
                for (int j = -n; j <= n; j++)
                {
                    // a hex-like grid (odd rows offset half a step), fixed in plan coordinates
                    double x = (i + ((j & 1) == 0 ? 0.0 : 0.5)) * GridM, z = j * GridM * 0.866;
                    double r = Math.Sqrt(x * x + z * z);
                    if (r >= geo.Reach * 0.98 || r < PlanetGeography.PoleCalmM) continue;
                    geo.At(x, z, GridM, out var smp);
                    if (smp.Air < AirAbove) continue;
                    double keep = PlanetGeography.Fbm(x, z, GridM, 3000e3, 211, false) + (smp.Air - AirAbove) * 4.0;
                    if (keep < 0.35) continue;
                    // round 37 review: on the lifted surface ALONG ITS NORMAL (the lens point, then up by the lift and the cloud height)
                    double h0 = p.SurfaceHeight(r);
                    p.LocalUp(x, h0, z, out double ux, out double uy, out double uz, out double hl);
                    double rise = smp.Height + CloudLiftM - hl;
                    double radius = 150e3 + 270e3 * Math.Min(1.0, (smp.Air - AirAbove) * 3.0 + 0.2 * keep);
                    var c = new OVec(x + ux * rise, h0 + uy * rise, z + uz * rise);
                    Centres.Add((c, radius, smp.Air));
                    AddPuff(c, new OVec(ux, uy, uz), radius, 0.18 * radius, verts, norms, tris);
                }
            Puffs = Centres.Count;
            var mesh = new Mesh { name = "Clouds", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetTriangles(tris, 0, true);
            mf.sharedMesh = mesh;
        }

        /// A flattened ellipsoid (8 x 5 bands) about `c`, its short axis along `up`, in coordinates about the world's centre.
        private static void AddPuff(OVec c, OVec up, double radius, double thick, List<Vector3> v, List<Vector3> nrm, List<int> t)
        {
            var a = Math.Abs(up.Y) < 0.9 ? new OVec(0, 1, 0) : new OVec(1, 0, 0);
            var e1 = up.Cross(a).Normalized(); var e2 = up.Cross(e1).Normalized();
            const int Around = 8, Bands = 5;
            int start = v.Count;
            for (int b = 0; b <= Bands; b++)
            {
                double phi = Math.PI * b / Bands - Math.PI / 2, cp = Math.Cos(phi), sp = Math.Sin(phi);
                for (int i = 0; i < Around; i++)
                {
                    double th = 2 * Math.PI * i / Around, ct = Math.Cos(th), st = Math.Sin(th);
                    var dir = e1 * (ct * cp) + e2 * (st * cp) + up * sp;
                    var p = c + e1 * (radius * ct * cp) + e2 * (radius * st * cp) + up * (thick * sp);
                    v.Add(new Vector3((float)p.X, (float)p.Y, (float)p.Z));
                    nrm.Add(new Vector3((float)dir.X, (float)dir.Y, (float)dir.Z));
                }
            }
            for (int b = 0; b < Bands; b++)
                for (int i = 0; i < Around; i++)
                {
                    int i2 = (i + 1) % Around, a0 = start + b * Around + i, a1 = start + b * Around + i2, b0 = a0 + Around, b1 = a1 + Around;
                    t.Add(a0); t.Add(b0); t.Add(a1);
                    t.Add(a1); t.Add(b0); t.Add(b1);
                }
        }
    }
}
