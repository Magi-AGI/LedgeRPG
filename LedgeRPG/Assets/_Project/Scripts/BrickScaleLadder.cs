using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Magi.LedgeRPG
{
    /// Round 13 (owner: "in the full gameplay, we expect there to be 10 scales of gameplay, which may or may not directly
    /// correspond to the different scales of the graphical presentation. Considering that the 10 scales in the game are all
    /// powers of 10 greater than each other ... if we start with 1, then 2, then 4, 8, 16, 32, 64, 128, 128 would bring us up
    /// to that scale ... our first three scales like the scale zero scale one and scale two from the logical gameplay
    /// perspective um with as many visual scales in powers of two as we need between").
    ///
    /// Two ladders, kept apart and named apart. Lengths are in BASE HEXES: the fine hex, 2 cubes across.
    ///  - GAMEPLAY scales (logical, decimal): gameplay scale g's space is exactly 10^g base hexes across. Shipped: g = 0, 1, 2
    ///    (x1, x10, x100). The design target is g = 0..9 (x10^9): not built.
    ///  - VISUAL steps (the display LOD ladder, binary): visual step k draws hexes exactly 2^k base hexes across. Shipped:
    ///    k = 0..7 (x1 .. x128). Steps 0, 1, 2 are rounds 10-12's fine, parent and grandparent cells, unchanged; steps 3..7
    ///    are an overview (the board plus procedural surroundings, BrickOverviewTerrain).
    /// A visual step never changes a gameplay length. The gameplay scale SHOWN at visual step k is the largest g whose space is
    /// no longer than the visual hex (10^g <= 2^k): so a gameplay scale is bracketed by the visual steps that show it (g = 1
    /// by x16, x32, x64), and the readout gives the exact ratio 2^k / 10^g. 128 is never relabelled as 100: 128 / 100 = 1.28.
    public static class BrickScaleLadder
    {
        public const int VisualSteps = 8;                      // k = 0..7: x1 .. x128
        public const int TopVisualStep = VisualSteps - 1;
        public const int InteractiveVisualSteps = 3;           // k = 0, 1, 2: real cells, movement, round-11 terrain meshes
        public const int GameplayScalesShipped = 3;            // g = 0, 1, 2: x1, x10, x100
        public const int GameplayScalesDesign = 10;            // g = 0..9: the full game's ten scales (not built)
        /// Cubes across one base hex (the fine hex).
        public const int CubesPerBaseHex = 2;

        /// Visual step k's hex, in base hexes across: 2^k, exact.
        public static long VisualFactor(int k)
        {
            if (k < 0 || k > 62) throw new ArgumentOutOfRangeException(nameof(k));
            return 1L << k;
        }

        /// Gameplay scale g's space, in base hexes across: 10^g, exact.
        public static long GameplayFactor(int g)
        {
            if (g < 0 || g > 18) throw new ArgumentOutOfRangeException(nameof(g));
            long f = 1;
            for (int i = 0; i < g; i++) f *= 10;
            return f;
        }

        /// The gameplay scale shown at visual step k: the largest g with 10^g <= 2^k (exact integer comparison).
        public static int GameplayScaleAt(int k)
        {
            long v = VisualFactor(k);
            int g = 0;
            while (g < 18 && GameplayFactor(g + 1) <= v) g++;
            return g;
        }

        /// The first visual step whose hex is at least gameplay scale g's space: where g starts to be shown.
        public static int FirstStepShowing(int g)
        {
            long want = GameplayFactor(g);
            int k = 0;
            while (VisualFactor(k) < want) k++;
            return k;
        }

        /// The visual steps that show gameplay scale g (the whole bracket, shipped or not).
        public static (int first, int last) StepsShowing(int g) => (FirstStepShowing(g), FirstStepShowing(g + 1) - 1);

        /// The binary steps either side of a decimal length: the largest 2^k <= 10^g and the smallest 2^k >= 10^g (equal at g = 0).
        public static (int below, int above) BinaryNeighbours(int g)
        {
            long want = GameplayFactor(g);
            int above = FirstStepShowing(g);
            int below = VisualFactor(above) == want ? above : above - 1;
            return (below, above);
        }

        /// 2^k / 10^g, exact (a decimal: at most g decimal places).
        public static decimal Ratio(int k, int g) => (decimal)VisualFactor(k) / GameplayFactor(g);

        public static string Exact(decimal d) => d.ToString("0.##################", CultureInfo.InvariantCulture);
        public static string RatioText(int k, int g) => $"{VisualFactor(k)} / {GameplayFactor(g)} = {Exact(Ratio(k, g))}";
        /// log2 of a gameplay length, for the readout only (irrational for g >= 1: shown rounded, and said so).
        public static double Log2OfGameplay(int g) => g * Math.Log(10.0, 2.0);
        public static string VisualName(int k) => "x" + VisualFactor(k).ToString(CultureInfo.InvariantCulture);
        public static string GameplayName(int g) => "x" + GameplayFactor(g).ToString(CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ lattices (cubes)

        /// Visual step k is the binary lattice at level k + 1 (BrickScales): centres (2^k (2C + (R & 1) + 1) + offset,
        /// 2^k (2R + 1)), offset = BrickScales.OffsetX6(k + 1) / 6. So steps 0, 1, 2 are exactly the fine, parent and
        /// grandparent cells (checked in .NET).
        public static (double x, double z) VisualCentre(int k, int column, int row)
        {
            double s = VisualFactor(k);
            return (s * (2.0 * column + (row & 1) + 1) + BrickScales.OffsetX6(k + 1) / 6.0, s * (2.0 * row + 1));
        }

        /// The visual hex at step k holding a point (cubes): the base lattice's pick, undone for the step's scale and offset.
        public static (int column, int row) VisualCellAt(int k, double x, double z)
        {
            double s = VisualFactor(k);
            var chunk = BrickHexGrid.Pick((x - BrickScales.OffsetX6(k + 1) / 6.0) / s, z / s);
            return (chunk.Column, chunk.Row);
        }

        /// The six corners of a visual hex (N, NE, SE, S, SW, NW), cubes.
        public static (double x, double z)[] VisualCorners(int k, int column, int row)
        {
            var (cx, cz) = VisualCentre(k, column, row);
            return Corners(cx, cz, VisualFactor(k));
        }

        /// Gameplay scale g is the base lattice scaled by 10^g about the origin: centres (10^g (2C + (R & 1) + 1), 10^g (2R + 1)).
        /// Gameplay scale 0 is exactly the fine hexes.
        public static (double x, double z) GameplayCentre(int g, int column, int row)
        {
            double s = GameplayFactor(g);
            return (s * (2.0 * column + (row & 1) + 1), s * (2.0 * row + 1));
        }

        /// The gameplay space at scale g holding a point (cubes).
        public static (int column, int row) GameplaySpaceAt(int g, double x, double z)
        {
            double s = GameplayFactor(g);
            var chunk = BrickHexGrid.Pick(x / s, z / s);
            return (chunk.Column, chunk.Row);
        }

        public static (double x, double z)[] GameplayCorners(int g, int column, int row)
        {
            var (cx, cz) = GameplayCentre(g, column, row);
            return Corners(cx, cz, GameplayFactor(g));
        }

        private static (double x, double z)[] Corners(double cx, double cz, double scale)
        {
            var v = new (double, double)[6];
            for (int i = 0; i < 6; i++) v[i] = (cx + scale * BrickHexGrid.VertexDx3[i] / 3.0, cz + scale * BrickHexGrid.VertexDz3[i] / 3.0);
            return v;
        }

        public static string VisualCellName(int k, int column, int row) => $"{VisualName(k)}[{column},{row}]";
        public static string GameplaySpaceName(int g, int column, int row) => $"S{g}[{column},{row}]";

        // ------------------------------------------------------------------ the cube a visual hex stands for

        /// Round 11's rule at any step: the cube is as wide as the hex, 2^(k+1) cubes on a side (4 at x2, 8 at x4, 256 at x128).
        public static int VisualCubeSize(int k) => checked((int)(2 * VisualFactor(k)));

        /// The tier holding a point at height y (a point on a tier plane belongs to the tier below; 1e-4 absorbs float hits).
        public static int TierAt(int k, double y) => (int)Math.Floor((y - 1e-4) / VisualCubeSize(k));

        /// The upright cube under a visual hex, centred on it, in a tier.
        public static (double x0, double y0, double z0, double x1, double y1, double z1) VisualCube(int k, int column, int row, int tier)
        {
            int s = VisualCubeSize(k);
            var (cx, cz) = VisualCentre(k, column, row);
            return (cx - s / 2.0, tier * (double)s, cz - s / 2.0, cx + s / 2.0, (tier + 1) * (double)s, cz + s / 2.0);
        }

        public static List<((double x, double y, double z) a, (double x, double y, double z) b)> VisualCubeEdges(int k, int column, int row, int tier)
        {
            var (x0, y0, z0, x1, y1, z1) = VisualCube(k, column, row, tier);
            var c = new[]
            {
                (x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1),
                (x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1),
            };
            var e = new List<((double, double, double), (double, double, double))>();
            for (int i = 0; i < 4; i++)
            {
                e.Add((c[i], c[(i + 1) % 4]));
                e.Add((c[4 + i], c[4 + (i + 1) % 4]));
                e.Add((c[i], c[4 + i]));
            }
            return e;
        }

        // ------------------------------------------------------------------ round 14: one actionable cell per step

        /// Round 14 (owner: "you're drawing the hexes more fine-grained than the chunks. We need to make sure that there's still a
        /// one-to-one correspondence between the hexes and the chunks"). THE actionable cell at visual step k: the level-(k+1)
        /// chunk column whose hexagon holds the point. The bootstrap draws, hovers, clicks and moves with this one function at
        /// every step (at k = 0..2 it equals BrickScales.PickCell and the fine pick; checked in .NET). The decimal gameplay
        /// lattice is no longer drawn or picked: it survives as the TIME TIER below.
        public static (int column, int row) ActionableCellAt(int k, double x, double z) => VisualCellAt(k, x, z);

        /// The fine column a move to an actionable cell lands on: the one whose hexagon holds the cell's centre (a coarse centre
        /// can lie on a fine edge: then BrickHexGrid.Pick's tie order, south first, then west).
        public static BrickChunk CentreColumn(int k, int column, int row)
        {
            var (x, z) = VisualCentre(k, column, row);
            return BrickHexGrid.Pick(x, z);
        }

        // ------------------------------------------------------------------ round 14: time tiers

        /// Round 14 (owner: "somewhere between times 8 and times 16, it should switch to a higher, like each turn represents a larger
        /// unit of time ... So maybe like it goes back to like one move per hex at somewhere between x8 and x16, and then this
        /// happens again when we go between x64 and x128, that it takes about one turn to move one hex at that level because the
        /// turn length is increased"). The TIME TIER of a turn is the decimal gameplay scale of the visual step (GameplayScaleAt):
        /// tier 0 at x1..x8, tier 1 at x16..x64, tier 2 at x128. So it switches exactly where the decimal ladder passes a binary
        /// step: between x8 and x16 (10), and between x64 and x128 (100).
        public static int TimeTierAt(int k) => GameplayScaleAt(k);

        /// The movement a turn of a tier gives, in tenths. CALIBRATED FROM THE OWNER'S RULE, not by multiplication: at the step where a
        /// tier begins, crossing one hex there on open ground takes one turn. One hex of the first step showing tier t is
        /// 2^FirstStepShowing(t) base hexes, each 1.0 on open ground: tier 1 = 16.0 (x16), tier 2 = 128.0 (x128). Tier 0 keeps
        /// round 12's provisional 8.0, which already crosses one x8 hex per turn (the last step before the switch).
        public static int TurnAllowanceTenths(int tier) =>
            tier <= 0 ? BrickWalker.AllowanceTenths : checked((int)(10 * VisualFactor(FirstStepShowing(tier))));

        /// A tier's turn in base turns (tier 0's): 1, 2, 16.
        public static decimal TurnLengthInBaseTurns(int tier) => (decimal)TurnAllowanceTenths(tier) / BrickWalker.AllowanceTenths;

        public static string TimeTierText(int tier) =>
            $"time tier {tier}: a turn = {Exact(TurnLengthInBaseTurns(tier))} base turn{(TurnLengthInBaseTurns(tier) == 1 ? "" : "s")} " +
            $"({BrickTerrainCosts.Format(TurnAllowanceTenths(tier))} movement)";

        /// Hexes of visual step k crossed per turn of a tier on open ground (one hex = 2^k base hexes at 1.0 each): exact.
        public static decimal HexesPerTurnOnOpenGround(int k, int tier) => TurnAllowanceTenths(tier) / (10m * VisualFactor(k));

        /// The time tiers and their turns at every shipped step (for the log and the report).
        public static string TimeTierTable()
        {
            var b = new StringBuilder();
            b.AppendLine("visual step k | hex (base hexes) | time tier | movement a turn | open-ground hexes a turn (exact) | turns per hex");
            for (int k = 0; k < VisualSteps; k++)
            {
                int t = TimeTierAt(k);
                decimal per = HexesPerTurnOnOpenGround(k, t);
                b.AppendLine($"{k} | {VisualFactor(k)} | {t} | {BrickTerrainCosts.Format(TurnAllowanceTenths(t))} | {Exact(per)} | {Exact(1m / per)}");
            }
            return b.ToString();
        }

        // ------------------------------------------------------------------ the two ladders, written out

        /// Every shipped visual step with the gameplay scale it shows and the exact ratio (for the log and the report).
        public static string LadderTable()
        {
            var b = new StringBuilder();
            b.AppendLine("visual step k | visual hex (base hexes across) | cubes across | gameplay scale shown g | gameplay space (base hexes across) | visual / gameplay (exact)");
            for (int k = 0; k < VisualSteps; k++)
            {
                int g = GameplayScaleAt(k);
                b.AppendLine($"{k} | {VisualName(k)} = 2^{k} | {CubesPerBaseHex * VisualFactor(k)} | {g} | {GameplayName(g)} = 10^{g} | {RatioText(k, g)}");
            }
            return b.ToString();
        }

        /// The ten gameplay scales of the design against the binary steps that bracket them (arithmetic only; steps beyond
        /// TopVisualStep are not built).
        public static string DesignTable()
        {
            var b = new StringBuilder();
            b.AppendLine("gameplay scale g | space (base hexes) | log2 (rounded) | binary below | binary above | above / space (exact) | built here");
            for (int g = 0; g < GameplayScalesDesign; g++)
            {
                var (below, above) = BinaryNeighbours(g);
                bool built = above <= TopVisualStep;
                b.AppendLine($"{g} | {GameplayFactor(g).ToString(CultureInfo.InvariantCulture)} | {Log2OfGameplay(g).ToString("0.0000", CultureInfo.InvariantCulture)} | " +
                             $"2^{below} = {VisualFactor(below)} | 2^{above} = {VisualFactor(above)} | {Exact(Ratio(above, g))} | " +
                             (built ? $"yes: shown by visual steps {StepsShowing(g).first}..{Math.Min(StepsShowing(g).last, TopVisualStep)}" : "no"));
            }
            return b.ToString();
        }
    }
}
