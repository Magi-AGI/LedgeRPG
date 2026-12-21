using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Magi.LedgeRPG
{
    // =====================================================================================================================
    // LANE 3 (narrow 4X loop), the FIRST-CITY slice: what a city gathers, worked out in ONE place.
    //
    // FOR A PLAYTEST, NOT A CANONICAL ECONOMY. The owner has not chosen between gathering from every hex round a city and gathering
    // from discrete production sites in the world (structures or objects a player uses), and leans towards the second. This slice
    // plays the first, so the loop can be felt, and keeps the whole calculation behind one delegate, CityYieldSource:
    //   * VoxelLoop asks a source what a city standing on a cell would gather, and stores the answer; it never looks at terrain.
    //   * The panel and the HUD only print a CityYield's parts; they never look at terrain either.
    //   * A later playtest of production sites hands the loop a different CityYieldSource - one that finds the sites within a city's
    //     reach and returns them as the parts - and nothing else has to change. Nothing of that is built here: no structures, no
    //     second economy, no second resource.
    // Every number is PROVISIONAL and settable; nothing here decides how a turn's length scales production (Q-3, still open: the
    // loop multiplies this by the injected LoopYieldRule, as before).
    // =====================================================================================================================

    /// One map hex of a fixed level, as the cube planet's Top view lays them out (VoxelViews.ColumnOf: odd rows shifted half a hex).
    /// Cities are spaced and marked by it. Pure data.
    public readonly struct CityHex : IEquatable<CityHex>
    {
        public readonly int Level, Column, Row;

        public CityHex(int level, int column, int row) { Level = level; Column = column; Row = row; }

        /// The hex of `level` whose Top view footprint holds the plan point (world X, world Z) of the cell's floor centre.
        public static CityHex Of(VoxelCellId at, int level)
        {
            VoxelPlanet.FloorPoint(at, out double x, out double _, out double z);
            double s = VoxelPlanet.CubeEdge(level);
            VoxelViews.ColumnOf((int)Math.Floor(x / s), (int)Math.Floor(z / s), out int c, out int r);
            return new CityHex(level, c, r);
        }

        /// The plan point (metres: world X, world Z) of the hex's footprint centre: where the geography is sampled for it.
        public void Centre(out double x, out double z)
        {
            double s = VoxelPlanet.CubeEdge(Level);
            VoxelViews.FootprintCentre(Column, Row, out int ac, out int bc);
            x = ac * s; z = bc * s;
        }

        /// The six hexes round this one (VoxelViews.Neighbours: the drawn grid's own adjacency).
        public CityHex[] Ring()
        {
            var n = VoxelViews.Neighbours(Column, Row);
            var ring = new CityHex[n.Length];
            for (int i = 0; i < n.Length; i++) ring[i] = new CityHex(Level, n[i].Column, n[i].Row);
            return ring;
        }

        /// Steps between two hexes of one level, counted across the grid (0: the same hex; 1: neighbours).
        public int StepsTo(CityHex o)
        {
            if (o.Level != Level) throw new ArgumentException("hexes of two levels: " + this + " and " + o);
            int q1 = Column - (Row - (Row & 1)) / 2, q2 = o.Column - (o.Row - (o.Row & 1)) / 2;
            long dq = (long)q1 - q2, dr = (long)Row - o.Row;
            return (int)((Math.Abs(dq) + Math.Abs(dr) + Math.Abs(dq + dr)) / 2);
        }

        public bool Equals(CityHex o) => Level == o.Level && Column == o.Column && Row == o.Row;
        public override bool Equals(object obj) => obj is CityHex o && Equals(o);
        public override int GetHashCode() { unchecked { return (Level * 1000003 + Column) * 1000003 + Row; } }
        public static bool operator ==(CityHex a, CityHex b) => a.Equals(b);
        public static bool operator !=(CityHex a, CityHex b) => !a.Equals(b);
        public override string ToString() =>
            "L" + Level.ToString(CultureInfo.InvariantCulture) + " [" + Column.ToString(CultureInfo.InvariantCulture) + "," + Row.ToString(CultureInfo.InvariantCulture) + "]";
    }

    /// One line of what a city gathers: `Count` things of one kind, `Each` a turn apiece.
    public readonly struct CityYieldPart
    {
        public readonly string What;
        public readonly int Count;
        public readonly long Each;
        public CityYieldPart(string what, int count, long each) { What = what ?? ""; Count = count; Each = each; }
        public long Total => Count * Each;
        public override string ToString() =>
            Count.ToString(CultureInfo.InvariantCulture) + " " + What + " x" + Each.ToString(CultureInfo.InvariantCulture);
    }

    /// What a city standing on one cell would gather each turn, and from what - or why no city may stand there. Made only by a
    /// CityYieldSource; read by the loop (PerTurn, Hex), the panel and the HUD (everything).
    public sealed class CityYield
    {
        /// Null when a city may stand here; otherwise why not, in words a player reads.
        public string Refusal { get; }
        public bool Ok => Refusal == null;
        /// Gathered each turn by a city of size 1, BEFORE the loop's injected scaling (Q-3) multiplies it. 0 when refused.
        public long PerTurn { get; }
        /// What it is gathered from, largest share first. Empty when refused.
        public IReadOnlyList<CityYieldPart> Parts { get; }
        /// The map hex the city would stand in: spacing and markers use it.
        public CityHex Hex { get; }
        /// The kind of place the city itself would stand on ("dry", "grass", ...).
        public string Here { get; }
        /// Which source made this, in words ("terrain: ...").
        public string Source { get; }

        public CityYield(CityHex hex, string here, string source, IReadOnlyList<CityYieldPart> parts, string refusal)
        {
            Hex = hex; Here = here ?? ""; Source = source ?? ""; Refusal = refusal;
            Parts = refusal == null && parts != null ? parts : (IReadOnlyList<CityYieldPart>)Array.Empty<CityYieldPart>();
            long t = 0;
            for (int i = 0; i < Parts.Count; i++) t = checked(t + Parts[i].Total);
            PerTurn = t;
        }

        /// "4 grass x3, 2 ocean x1, 1 rock x1".
        public string Breakdown()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < Parts.Count; i++) { if (i > 0) sb.Append(", "); sb.Append(Parts[i].ToString()); }
            return sb.ToString();
        }
    }

    /// THE seam: what a city standing on `at` would gather. `at` is the cell the unit stands on or points at (any level); a source
    /// reads the planet and changes nothing. One implementation today (CityYields.TerrainRing); production sites would be another.
    public delegate CityYield CityYieldSource(VoxelPlanet planet, VoxelCellId at);

    /// PROVISIONAL sources. Today: the terrain of the city's hex and the six round it.
    public static class CityYields
    {
        /// PROVISIONAL: the hexes gathered from are those of level 17 (262 km across): the hexes the cube planet draws at camera levels
        /// 20 and 21, where a turn is tier 6 and the first land past the calm sea round the pole is one turn away. At the few-km hexes
        /// first talked about (levels 9 to 12) every hex within three turns of the start is that sea.
        public const int TerrainLevel = 17;

        /// PROVISIONAL: what one hex of each kind gives a turn, indexed by PlanetGeography.Biome (its Names, in order: the two water
        /// kinds 1 and 2, beach 1, grass 3, forest 2, dry 1, rock 1, snow 0). One resource only. Chosen so a near, poor site and a far, rich one differ (nearest land: 6 or 7 a turn; the grass
        /// continents two turns further out: up to 21); not balanced, not canon.
        public static long[] TerrainPerBiome() => new long[] { 1, 2, 1, 3, 2, 1, 1, 0 };

        /// A source reading the drawn terrain: the city's own hex and the six round it, at `level`, each worth `perBiome` of its kind
        /// (a copy is kept; null: TerrainPerBiome). No city on water (either water biome), and none on a body without geography.
        public static CityYieldSource TerrainRing(int level, long[] perBiome = null)
        {
            if (level < 0 || level > VoxelPlanet.ScaledTop) throw new ArgumentOutOfRangeException(nameof(level));
            var table = (long[])(perBiome ?? TerrainPerBiome()).Clone();
            if (table.Length != PlanetGeography.Biome.Names.Length) throw new ArgumentException("one value per biome: " + PlanetGeography.Biome.Names.Length);
            for (int i = 0; i < table.Length; i++) if (table[i] < 0) throw new ArgumentException("a hex cannot gather less than nothing");
            string source = "terrain: the city's hex and the 6 round it, " + VoxelLedger.Metres((long)(2 * VoxelPlanet.CubeEdge(level) * 10)) + " hexes";
            return (planet, at) => Ring(planet, at, level, table, source);
        }

        /// The kind of ground the cube planet draws on a hex of this level: the geography at its footprint centre (what
        /// VoxelPlanet.GeoColumn colours its cubes by). The southern face, and a body without geography, are open sea.
        public static byte BiomeOf(VoxelPlanet planet, CityHex hex, bool northern)
        {
            if (planet.Geo == null || !northern) return PlanetGeography.Biome.Ocean;
            hex.Centre(out double x, out double z);
            return planet.Geo.Cell(hex.Level, x, z).Biome;
        }

        public static string Name(byte biome) => biome < PlanetGeography.Biome.Names.Length ? PlanetGeography.Biome.Names[biome] : "unknown";

        /// Water: every biome below Beach (the sea and inland water), the same test as PlanetGeography.Sample.Land's.
        public static bool Water(byte biome) => biome < PlanetGeography.Biome.Beach;

        private static CityYield Ring(VoxelPlanet planet, VoxelCellId at, int level, long[] table, string source)
        {
            if (planet == null) throw new ArgumentNullException(nameof(planet));
            var hex = CityHex.Of(at, level);
            VoxelPlanet.FloorPoint(at, out double _, out double y, out double _);
            bool northern = y >= 0;
            byte here = BiomeOf(planet, hex, northern);
            if (planet.Geo == null) return new CityYield(hex, Name(here), source, null, "no terrain to gather from: this body has no geography");
            if (Water(here)) return new CityYield(hex, Name(here), source, null, "on water (" + Name(here) + "): a city stands on land");
            var counts = new int[table.Length];
            counts[here]++;
            foreach (var h in hex.Ring()) counts[BiomeOf(planet, h, northern)]++;
            var parts = new List<CityYieldPart>();
            for (int b = 0; b < counts.Length; b++) if (counts[b] > 0) parts.Add(new CityYieldPart(Name((byte)b), counts[b], table[b]));
            // largest share first, then more hexes, then by name: one order, so the words are the same every time
            parts.Sort((p, q) => p.Total != q.Total ? q.Total.CompareTo(p.Total) : p.Count != q.Count ? q.Count.CompareTo(p.Count) : string.CompareOrdinal(p.What, q.What));
            return new CityYield(hex, Name(here), source, parts, null);
        }
    }
}
