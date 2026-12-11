using System;

namespace Magi.LedgeRPG
{
    // Round 9, owner: "it's a little bit hard to navigate in this 3D perspective without being able to rotate, so why
    // don't we add some rotation to our input schema so that we can maybe use the middle mouse wheel or ... holding
    // down the middle mouse, dragging, or ... page up, page down ... or at least be able to glance over edges to be
    // able to see around these kinds of corners".
    //
    // VIEW only. The orbit turns the camera round the board and tilts it. It holds two angles and nothing else: it
    // never sees a walker, a cell or a link, so turning cannot step the marker or spend anything (A2: a view change
    // costs nothing; the player-side proof drives the real input handler, BrickChunkSelfTest).

    /// The camera's turn and tilt, both relative to the zoom controller's pose for the current scale, which stays
    /// the zero point: Reset() returns exactly to it (the round-8 fixed view at Scale0).
    ///  - Turn (yaw): round the vertical axis through the pivot. Positive moves the camera clockwise seen from above.
    ///  - Tilt: an added elevation over the pivot. Positive raises the camera towards straight down.
    /// The tilt is clamped per zoom pose: the camera's elevation over the pivot stays in [MinElevationDeg,
    /// MaxElevationDeg] (never level with the board or below it), and the camera never looks further down than
    /// MaxLookPitchDeg (never past straight down; Scale2's zoom pose already looks down 80 degrees).
    ///
    /// Round 9 review (Codex): a zoom step does not change the tilt asked for. Each zoom pose clamps it for itself
    /// (EffectiveTiltDeg), so zooming out and back in returns to exactly the same view; a turn made at a zoom starts
    /// from what that zoom shows.
    public sealed class BrickOrbit
    {
        // My choices, not inherited; say if you want them changed.
        public const double MinElevationDeg = 30;   // at Scale0 this keeps the camera above the bridge deck's top
        public const double MaxElevationDeg = 88;   // just short of straight down
        public const double MaxLookPitchDeg = 89;   // the camera itself never looks past straight down
        public const double KeyTurnDeg = 15;        // Q / E
        public const double KeyTiltDeg = 10;        // Page Up / Page Down
        public const double DragDegPerPixel = 0.25; // middle-mouse drag: 400 px is 100 degrees

        public double YawDeg { get; private set; }
        /// The tilt asked for: set by the last turn, clamped at the zoom it was made at; a zoom step leaves it alone.
        public double TiltDeg { get; private set; }
        public bool IsReset => YawDeg == 0 && TiltDeg == 0;

        /// The tilt the camera shows at a zoom pose: the asked tilt within that pose's clamps.
        public double EffectiveTiltDeg(double baseElevationDeg, double baseLookPitchDeg) => ClampTilt(TiltDeg, baseElevationDeg, baseLookPitchDeg);

        public void Reset()
        {
            YawDeg = 0;
            TiltDeg = 0;
        }

        /// Turns by dYaw and tilts by dTilt degrees from what the current zoom pose shows. baseElevationDeg is that
        /// pose's elevation over the pivot, baseLookPitchDeg how far down it looks; the clamps are measured from them.
        /// A turn with no tilt leaves the asked tilt alone.
        public void Turn(double dYaw, double dTilt, double baseElevationDeg, double baseLookPitchDeg)
        {
            YawDeg = Wrap(YawDeg + dYaw);
            if (dTilt != 0)
                TiltDeg = ClampTilt(EffectiveTiltDeg(baseElevationDeg, baseLookPitchDeg) + dTilt, baseElevationDeg, baseLookPitchDeg);
        }

        public static double ClampTilt(double tiltDeg, double baseElevationDeg, double baseLookPitchDeg)
        {
            double low = MinElevationDeg - baseElevationDeg;
            double high = Math.Max(low, Math.Min(MaxElevationDeg - baseElevationDeg, MaxLookPitchDeg - baseLookPitchDeg));
            return Math.Max(low, Math.Min(high, tiltDeg));
        }

        /// An angle in degrees, wrapped into (-180, 180].
        public static double Wrap(double deg)
        {
            deg %= 360;
            if (deg > 180) deg -= 360;
            if (deg <= -180) deg += 360;
            return deg;
        }

        /// Elevation in degrees of an offset (camera minus pivot) over the horizontal plane.
        public static double ElevationDeg(double x, double y, double z) => Math.Atan2(y, Math.Sqrt(x * x + z * z)) * 180.0 / Math.PI;

        /// The orbit applied to an offset from the pivot, in Unity's conventions: first the tilt, a rotation about the
        /// world x axis (positive raises a camera that looks along +z), then the turn about the world y axis. This is
        /// Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(tilt, Vector3.right) * offset; the player
        /// applies the same quaternion to the camera's rotation, so the camera keeps the zoom pose's own aim relative
        /// to the pivot: the zoom poses look 0.5 degrees shallower than the pivot at Scale0, 5.0 shallower at Scale1 and
        /// 11.8 steeper at Scale2, and each turned view keeps that offset.
        public static (double x, double y, double z) Apply(double x, double y, double z, double yawDeg, double tiltDeg)
        {
            double a = tiltDeg * Math.PI / 180.0, ca = Math.Cos(a), sa = Math.Sin(a);
            double y1 = y * ca - z * sa, z1 = y * sa + z * ca;
            double b = yawDeg * Math.PI / 180.0, cb = Math.Cos(b), sb = Math.Sin(b);
            return (x * cb + z1 * sb, y1, -x * sb + z1 * cb);
        }
    }
}
