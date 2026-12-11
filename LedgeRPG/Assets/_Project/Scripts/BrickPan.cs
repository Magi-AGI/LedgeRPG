using System;

namespace Magi.LedgeRPG
{
    /// Round 15 (owner, Amendment 1: "WASD for panning the camera makes more sense, with the middle mouse to turn/tilt as we have it
    /// now"): the arithmetic of moving the view's focus, pure C# (no UnityEngine) so .NET tests it. The focus is the point the
    /// camera turns round and zooms over; the demo keeps it as a point in space (an offset from home in the ground plane, and a
    /// height).
    ///
    /// KEYS: W/A/S/D move the focus along the camera's own forward and right, flattened onto the ground, at a pace proportional to
    /// the camera's distance from the focus (so the same keys cross about the same share of the screen at every zoom, from any
    /// turn or tilt). W moves away from the viewer, S towards, A left, D right, as the player sees it.
    /// SIGHT: where a line of sight meets a horizontal plane (the focus is put on the ground in the middle of the view after a pan).
    /// BOUNDS: the focus never leaves the world's square (the demo passes +-800 chunk columns, in world units).
    /// RESAMPLE: the sampled ground round the focus is rebuilt once the focus has moved more than a share of its half-width away.
    /// The middle button does not pan (Amendment 1): it turns and tilts, as in round 9.
    public static class BrickPan
    {
        /// The share of the camera's distance to the focus that a held W/A/S/D key moves the focus per second.
        public const double KeyPaceOfDistance = 0.9;

        /// The sampled ground is rebuilt round the focus once the focus is more than this share of its half-width from its centre.
        public const double ResampleShare = 0.25;

        /// Where a ray meets the horizontal plane y = planeY, if it goes down to it in front of the camera and meets it within
        /// `reach` (horizontal distance from the ray's origin).
        public static bool PlaneHit(double ox, double oy, double oz, double dx, double dy, double dz, double planeY, double reach,
                                    out double hx, out double hz)
        {
            hx = hz = double.NaN;
            if (dy >= -1e-9) return false;              // level or looking up: never meets the ground plane ahead
            double t = (planeY - oy) / dy;
            if (t <= 0) return false;                    // the plane is behind (the camera is below it)
            hx = ox + t * dx;
            hz = oz + t * dz;
            double h = Math.Sqrt((hx - ox) * (hx - ox) + (hz - oz) * (hz - oz));
            return h <= reach;
        }

        /// The focus's move for held keys over `seconds`: `right` and `forward` in -1..1, along the camera's right and forward
        /// flattened onto the ground (forward: the camera's forward, or its up when it looks straight down).
        public static (double x, double z) KeyDelta(double rightX, double rightZ, double forwardX, double forwardZ,
                                                     double right, double forward, double distance, double seconds)
        {
            double rl = Math.Sqrt(rightX * rightX + rightZ * rightZ), fl = Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            if (rl < 1e-9 || fl < 1e-9 || distance <= 0 || seconds <= 0) return (0, 0);
            double pace = KeyPaceOfDistance * distance * seconds;
            return ((rightX / rl * right + forwardX / fl * forward) * pace, (rightZ / rl * right + forwardZ / fl * forward) * pace);
        }

        /// The focus kept inside [min, max] on both axes.
        public static (double x, double z) Clamp(double x, double z, double minX, double maxX, double minZ, double maxZ) =>
            (Math.Min(maxX, Math.Max(minX, x)), Math.Min(maxZ, Math.Max(minZ, z)));

        /// Whether the ground sampled round (centreX, centreZ) with this half-width should be rebuilt round the focus.
        public static bool NeedsResample(double focusX, double focusZ, double centreX, double centreZ, double halfWidth) =>
            Math.Abs(focusX - centreX) > ResampleShare * halfWidth || Math.Abs(focusZ - centreZ) > ResampleShare * halfWidth;
    }
}
