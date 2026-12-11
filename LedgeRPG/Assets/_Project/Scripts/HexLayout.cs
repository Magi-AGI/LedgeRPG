using LedgeRPG.Core.World;
using UnityEngine;

namespace Magi.LedgeRPG
{
    /// Pointy-top hex layout in the XZ plane (Y is up, camera looks down).
    /// Matches the paper server's axial (q, r) coordinate system.
    public static class HexLayout
    {
        private const float Sqrt3 = 1.7320508075688772f;

        public static Vector3 ToWorld(HexCoord coord, float tileSize)
        {
            float x = Sqrt3 * (coord.Q + coord.R * 0.5f) * tileSize;
            float z = -1.5f * coord.R * tileSize;
            return new Vector3(x, 0f, z);
        }

        /// Inverse of <see cref="ToWorld"/> for a point on the board plane: returns the
        /// axial hex whose cell contains (x, z), using fractional-axial cube rounding.
        /// Mouse picking uses it; y is ignored.
        public static HexCoord FromWorld(Vector3 point, float tileSize)
        {
            float r = -point.z / (1.5f * tileSize);
            float q = point.x / (Sqrt3 * tileSize) - r * 0.5f;
            float s = -q - r;

            int rq = Mathf.RoundToInt(q);
            int rr = Mathf.RoundToInt(r);
            int rs = Mathf.RoundToInt(s);

            float dq = Mathf.Abs(rq - q);
            float dr = Mathf.Abs(rr - r);
            float ds = Mathf.Abs(rs - s);

            if (dq > dr && dq > ds) rq = -rr - rs;
            else if (dr > ds) rr = -rq - rs;

            return new HexCoord(rq, rr);
        }
    }
}
