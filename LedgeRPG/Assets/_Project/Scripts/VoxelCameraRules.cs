using System;

namespace Magi.LedgeRPG
{
    /// Round 38 B (the owner: "add extra room to zoom with the mouse wheel before we increase the scale at each scale. That applies when we
    /// scroll in too"): the wheel moves a CONTINUOUS camera zoom (log2 of the camera's distance on the ladder) by a quarter of a level a
    /// detent; the binary level drawn and picked follows it with hysteresis. A level k holds every zoom within 0.5 + Hysteresis of k: a
    /// steady roll changes the level every DetentsPerLevel detents, and a single detent back right after a change does not change it
    /// back (no rebuild thrash at a threshold). The camera's distance is always the ladder's at the continuous zoom - it never jumps.
    /// The turn tier and the orders read the integer camera level (the scale), never the distance. Pure C# (the .NET tests link it).
    public static class VoxelDollyBand
    {
        public const int DetentsPerLevel = 4;
        public const double Hysteresis = 0.125;

        /// The level a continuous zoom z belongs to, from the current one: unchanged while z stays within 0.5 + hysteresis of it.
        public static int LevelOf(double z, int current, double hysteresis, int top)
        {
            int k = Math.Max(0, Math.Min(top, current));
            for (int guard = 0; guard < 64 && k < top && z >= k + 0.5 + hysteresis; guard++) k++;
            for (int guard = 0; guard < 64 && k > 0 && z <= k - 0.5 - hysteresis; guard++) k--;
            return k;
        }

        /// One wheel detent (outward +1: farther, inward -1: nearer): the next zoom on the detent grid, within 0..top.
        public static double Detent(double z, int outward, int detentsPerLevel, int top)
        {
            double n = Math.Round(z * detentsPerLevel) + Math.Sign(outward);
            return Math.Max(0.0, Math.Min(top, n / detentsPerLevel));
        }
    }

    /// Round 38 C (the owner: "decouple the camera from the planet surface ... make the camera more free floating"): the free camera's
    /// pivot - the point the camera orbits and looks at - stays where it is put (W/A/S/D move it level, Z/X down and up); it never goes
    /// under the drawn ground (below the ground plus a margin it is raised to it) and (round 38 review, KeepWithin) never more than a
    /// ceiling above it.
    public static class FreeCameraRules
    {
        /// The ground under a point at level L: on the northern face the drawn ground straight below it (the floors' own rule,
        /// VoxelPlanet.GroundOver - dropping along the lens's tilted normal from far above lands over another column), elsewhere the
        /// lens along the local up (no lift there).
        public static OVec GroundBelow(VoxelPlanet p, int level, OVec q)
        {
            if (q.Y > 0)
            {
                double y = p.GroundOver(level, q.X, q.Z);
                if (!double.IsNaN(y)) return new OVec(q.X, y, q.Z);
            }
            p.LocalUp(q.X, q.Y, q.Z, out double ux, out double uy, out double uz, out double h);
            double lift = Lift(p, level, q);
            return new OVec(q.X - ux * (h - lift), q.Y - uy * (h - lift), q.Z - uz * (h - lift));
        }

        /// The pivot kept at least `margin` metres above the ground under it (on the northern face measured straight up from the drawn
        /// ground, as GroundBelow finds it; elsewhere along the local up); `raised` tells whether it moved. Never lowered.
        public static OVec KeepAbove(VoxelPlanet p, int level, OVec q, double margin, out bool raised)
        {
            raised = false;
            if (q.Y > 0)
            {
                double y = p.GroundOver(level, q.X, q.Z);
                if (!double.IsNaN(y))
                {
                    if (q.Y >= y + margin) return q;
                    raised = true;
                    return new OVec(q.X, y + margin, q.Z);
                }
            }
            p.LocalUp(q.X, q.Y, q.Z, out double ux, out double uy, out double uz, out double h);
            double above = h - Lift(p, level, q);
            if (above >= margin) return q;
            raised = true;
            double d = margin - above;
            return new OVec(q.X + ux * d, q.Y + uy * d, q.Z + uz * d);
        }

        /// Round 38 review: the pivot kept between `margin` and `ceiling` metres above the ground under it (measured as KeepAbove does):
        /// raised to the margin, or lowered to the ceiling. The demo's ceiling is a few ladder distances, so a pivot raised far up at a
        /// coarse zoom comes down as the wheel zooms in (the drawn level and its rings are sized for ground near the camera).
        public static OVec KeepWithin(VoxelPlanet p, int level, OVec q, double margin, double ceiling, out bool raised, out bool lowered)
        {
            lowered = false;
            var r = KeepAbove(p, level, q, margin, out raised);
            if (raised || !(ceiling > margin)) return r;
            if (r.Y > 0)
            {
                double y = p.GroundOver(level, r.X, r.Z);
                if (!double.IsNaN(y))
                {
                    if (r.Y <= y + ceiling) return r;
                    lowered = true;
                    return new OVec(r.X, y + ceiling, r.Z);
                }
            }
            p.LocalUp(r.X, r.Y, r.Z, out double ux, out double uy, out double uz, out double h);
            double above = h - Lift(p, level, r);
            if (above <= ceiling) return r;
            lowered = true;
            double d = above - ceiling;
            return new OVec(r.X - ux * d, r.Y - uy * d, r.Z - uz * d);
        }

        /// Height of the point above the ground under it (metres; negative below), as KeepAbove measures it.
        public static double HeightAboveGround(VoxelPlanet p, int level, OVec q)
        {
            if (q.Y > 0)
            {
                double y = p.GroundOver(level, q.X, q.Z);
                if (!double.IsNaN(y)) return q.Y - y;
            }
            p.LocalUp(q.X, q.Y, q.Z, out double _, out double _, out double _, out double h);
            return h - Lift(p, level, q);
        }

        private static double Lift(VoxelPlanet p, int level, OVec q)
        {
            if (p.Geo == null || q.Y <= 0) return 0.0;
            double s = VoxelPlanet.CubeEdge(level);
            return p.GeoLiftColumn(level, (int)Math.Floor(q.X / s), 0, (int)Math.Floor(q.Z / s));
        }
    }
}
