using System;
using System.Collections.Generic;
using System.Linq;

namespace Magi.LedgeRPG
{
    /// Round 36: the faces a drawn ring holds, each put to the body itself and attributed to the VIEW that emitted it (round 35's
    /// probe used the dominant axis of the local up instead, which near the equator skipped or split the curtains: a review
    /// finding). Pure C#: the .NET tests and the player's probe share it.
    ///   view     the first view, in CollectFacesRing's order (VoxelViews.All), that could have emitted the face: for a side face,
    ///            the view whose up axis is not the face's axis and whose domain column through the cube has its floor f with
    ///            f - ColumnDepthCubes <= u <= f - 1 (the heightfield path's range); for a top face, the view whose up is the
    ///            face's direction and whose column's top cube it is. -1: none (a face of the cube-by-cube path).
    ///   own      is the cube the face belongs to solid in the body's occupancy (VoxelPlanet.Solid)?
    ///   neighbour is the cube across the face solid?
    ///   branch   for a side face: 1 = the neighbouring column of the same view has no floor (NoColumn: the curtain down to the
    ///            column depth), 2 = it has one (the side down to the neighbour's floor, or a skirt to the other ring's ground).
    /// A wall is a run of side faces of one column of the emitting view, stacked along that view's up axis.
    public static class VoxelWallAudit
    {
        public sealed class FaceInfo
        {
            public VoxelFace Face;
            public int View = -1, Branch, A, B, U, Floor, Candidates;
            public bool Top, OwnSolid, NeighbourSolid;
        }

        public sealed class Run
        {
            public int Level, View, A, B, Dir, Cubes, OwnAir, Covered, Branch;
            /// The run's top cube (the one nearest its column's floor), world metres of its centre.
            public double TopX, TopY, TopZ;
        }

        public sealed class Result
        {
            public int Faces, TopFaces, TopOnAir, SideFaces, SideUnknownView, SideAmbiguousView;
            public int SideOnAir, SideOnAirCurtain, SideOnAirFloorOrSkirt, SideCovered, SideExposedSolid;
            public int Runs, RunsAtLeast3, RunsAtLeast5, RunsAtLeast9, MaxRun, TallRunFaces, TallRunFacesOnAir;
            public readonly int[] Histogram = new int[11];
            public readonly List<Run> RunList = new List<Run>();
            public readonly List<FaceInfo> OnAirSamples = new List<FaceInfo>();
            public readonly List<FaceInfo> Infos = new List<FaceInfo>();
            public string HistogramText => string.Join(", ", Enumerable.Range(1, 10).Select(i => $"{(i == 10 ? "10+" : i.ToString())}: {Histogram[i]}"));
        }

        private static void Step(int dir, out int dx, out int dy, out int dz)
        {
            dx = dir == 0 ? 1 : dir == 1 ? -1 : 0;
            dy = dir == 2 ? 1 : dir == 3 ? -1 : 0;
            dz = dir == 4 ? 1 : dir == 5 ? -1 : 0;
        }

        private static int DirOf(int dx, int dy, int dz) => dx > 0 ? 0 : dx < 0 ? 1 : dy > 0 ? 2 : dy < 0 ? 3 : dz > 0 ? 4 : 5;

        public static Result Audit(VoxelPlanet p, IEnumerable<VoxelFace> faces, int sampleLimit = 24, bool keepInfos = false)
        {
            var res = new Result();
            var floors = new Dictionary<(int, int, int, int), int>();
            int FloorOf(int k, VoxelView v, int a, int b)
            {
                VoxelViews.ColumnOf(a, b, out int c, out int r);
                var key = (k, (int)v, c, r);
                if (!floors.TryGetValue(key, out int f)) { f = p.ShapeFloor(k, v, c, r); floors[key] = f; }
                return f;
            }
            var byColumn = new Dictionary<(int, int, int, int, int), List<FaceInfo>>();
            foreach (var face in faces)
            {
                res.Faces++;
                var info = new FaceInfo { Face = face };
                int k = face.Level, d = face.Dir, axis = d / 2;
                Step(d, out int dx, out int dy, out int dz);
                info.OwnSolid = p.Solid(k, face.X, face.Y, face.Z);
                info.NeighbourSolid = p.Solid(k, face.X + dx, face.Y + dy, face.Z + dz);
                foreach (var v in VoxelViews.All)
                {
                    VoxelViews.Up(v, out int ux, out int uy, out int uz);
                    int upAxis = ux != 0 ? 0 : uy != 0 ? 1 : 2;
                    VoxelViews.ToView(v, face.X, face.Y, face.Z, out int a, out int b, out int u);
                    int f = FloorOf(k, v, a, b);
                    if (f == VoxelPlanet.NoColumn) continue;
                    bool match = upAxis == axis
                        ? d == DirOf(ux, uy, uz) && u == f - 1                                 // a top face of this view's column
                        : u >= f - VoxelPlanet.ColumnDepthCubes && u <= f - 1;                  // a side face within the column's range
                    if (!match) continue;
                    info.Candidates++;
                    if (info.View >= 0) continue;
                    info.View = (int)v; info.Top = upAxis == axis; info.A = a; info.B = b; info.U = u; info.Floor = f;
                    if (!info.Top)
                    {
                        VoxelViews.ToView(v, face.X + dx, face.Y + dy, face.Z + dz, out int an, out int bn, out int _);
                        info.Branch = FloorOf(k, v, an, bn) == VoxelPlanet.NoColumn ? 1 : 2;
                    }
                }
                if (info.View < 0)
                {
                    // the cube-by-cube path (or no view's column holds it): a side face if its axis is not the local up's main axis
                    p.LocalUp((face.X + 0.5) * VoxelPlanet.CubeEdge(k), (face.Y + 0.5) * VoxelPlanet.CubeEdge(k), (face.Z + 0.5) * VoxelPlanet.CubeEdge(k),
                              out double lx, out double ly, out double lz, out double _);
                    int main = Math.Abs(lx) >= Math.Abs(ly) && Math.Abs(lx) >= Math.Abs(lz) ? 0 : Math.Abs(ly) >= Math.Abs(lz) ? 1 : 2;
                    info.Top = main == axis;
                }
                if (keepInfos) res.Infos.Add(info);
                if (info.Top)
                {
                    res.TopFaces++;
                    if (!info.OwnSolid) res.TopOnAir++;
                    continue;
                }
                res.SideFaces++;
                if (info.View < 0) res.SideUnknownView++;
                if (info.Candidates > 1) res.SideAmbiguousView++;
                if (!info.OwnSolid)
                {
                    res.SideOnAir++;
                    if (info.Branch == 1) res.SideOnAirCurtain++; else if (info.Branch == 2) res.SideOnAirFloorOrSkirt++;
                    if (res.OnAirSamples.Count < sampleLimit) res.OnAirSamples.Add(info);
                }
                else if (info.NeighbourSolid) res.SideCovered++;
                else res.SideExposedSolid++;
                if (info.View < 0) continue;
                var ckey = (k, info.View, info.A, info.B, d);
                if (!byColumn.TryGetValue(ckey, out var list)) byColumn[ckey] = list = new List<FaceInfo>();
                list.Add(info);
            }
            foreach (var kv in byColumn)
            {
                var list = kv.Value.OrderBy(i => i.U).ToList();
                int start = 0;
                for (int i = 1; i <= list.Count; i++)
                {
                    if (i < list.Count && list[i].U == list[i - 1].U + 1) continue;
                    var seg = list.GetRange(start, i - start);
                    var top = seg[seg.Count - 1];
                    double e = VoxelPlanet.CubeEdge(kv.Key.Item1);
                    var run = new Run
                    {
                        Level = kv.Key.Item1, View = kv.Key.Item2, A = kv.Key.Item3, B = kv.Key.Item4, Dir = kv.Key.Item5, Cubes = seg.Count,
                        OwnAir = seg.Count(s => !s.OwnSolid), Covered = seg.Count(s => s.OwnSolid && s.NeighbourSolid), Branch = top.Branch,
                        TopX = (top.Face.X + 0.5) * e, TopY = (top.Face.Y + 0.5) * e, TopZ = (top.Face.Z + 0.5) * e,
                    };
                    res.RunList.Add(run);
                    res.Runs++;
                    res.Histogram[Math.Min(10, run.Cubes)]++;
                    if (run.Cubes >= 3) res.RunsAtLeast3++;
                    if (run.Cubes >= 5) { res.RunsAtLeast5++; res.TallRunFaces += run.Cubes; res.TallRunFacesOnAir += run.OwnAir; }
                    if (run.Cubes >= 9) res.RunsAtLeast9++;
                    res.MaxRun = Math.Max(res.MaxRun, run.Cubes);
                    start = i;
                }
            }
            return res;
        }

        public static string SampleText(FaceInfo i) =>
            $"L{i.Face.Level} cube ({i.Face.X}, {i.Face.Y}, {i.Face.Z}) dir {new[] { "+x", "-x", "+y", "-y", "+z", "-z" }[i.Face.Dir]} view {(i.View >= 0 ? ((VoxelView)i.View).ToString() : "none")} " +
            $"u {i.U} (floor {i.Floor}, {i.Floor - 1 - i.U} below the top cube) branch {(i.Branch == 1 ? "curtain (neighbour column NoColumn)" : i.Branch == 2 ? "neighbour floor / skirt" : "?")}; own {(i.OwnSolid ? "solid" : "AIR")}, neighbour {(i.NeighbourSolid ? "solid" : "air")}";
    }
}
