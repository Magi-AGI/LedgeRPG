using System;
using System.Collections.Generic;
using LedgeRPG.Wheel;

namespace Magi.LedgeRPG
{
    /// Round 37 (the owner: "assume that this is basically a water world as a default ... where there are the 12 major wheels at the
    /// high level there are continents ... the other locations ... an amount of extra land proportionate to their earth or Metal values.
    /// Metal might go more tall, Earth might go more wide ... a landmass that also has an Ela color ... is probably wetter ... an inland
    /// lake ... air locations ... clouds"): the scaled body's geography, read from the Ledge Wheel's own fields. A PROVISIONAL first pass.
    ///  - Baseline: ocean. The sea's surface IS the trial lens's surface, so wherever there is no land nothing has moved.
    ///  - Continents: the 12 first-tier wheels (the world wheel's outermost ring of children, one per sector, centred 0.794 of the
    ///    wheels' reach from the pole). A place inside one gets a base land potential (the wheel's own strength there, which fades in
    ///    the outer 30% of its radius, so the 12 tangent wheels give 12 separate landmasses).
    ///  - Every other wheel (the inner rings, and every smaller wheel inside a continent): land ONLY in proportion to the card's
    ///    earth_width and metal values there (the overlay's own features, the card's formula).
    ///  - Earth (earth_width) widens the land and lifts it into plateaus; Metal (metal) raises mountains (rock, snow at the top);
    ///    Water (the Ela and Biz shares of the wheels a place lies in) makes inland lakes; Air (the Pfi and Quae shares) is reported for
    ///    clouds (PlanetClouds). Fire, Electricity and Dust do nothing this pass (the owner: hold off on fire and storm).
    ///  - The southern face, the band between the wheels' reach and the rim, and a calm sea round the pole (the start board): ocean.
    ///    The card defines no southern wheels; none is invented.
    ///  - Multiscale: everything is sampled at the drawn cube's own size (cell). A wheel counts fully once its radius is the cell's and
    ///    not at all below a quarter of it (the card's own window, 1 to 4, is for colours: here it would fade the continents out at
    ///    the whole-world view); the coastlines' fractal wiggle and the relief's detail (deterministic value noise, fixed in plan
    ///    coordinates) keep only waves of 4 cells or more. A coarser view keeps the large shapes; a finer one adds detail to them.
    /// Heights are a PROVISIONAL vertical exaggeration (one place: the constants below) so relief reads at the planet's own scales.
    /// Pure C# (the .NET tests link this file).
    public sealed class PlanetGeography
    {
        // ---- the rule's constants (round 37, first pass; tuned on a plan-view prototype, evidence/round37/prototype)
        public const double ContinentBase = 0.62, EarthWiden = 0.60, MetalWiden = 0.25, IslandGain = 0.95;
        public const double SubGain = 0.22, SubWater = 0.8, NoiseAmp = 0.22, Threshold = 0.5;
        public const double NoiseWaveM = 2400e3, LakeWaveM = 1200e3, RidgeWaveM = 1600e3, RoughWaveM = 900e3;
        public const double LandBaseM = 15e3, PlainM = 200e3, MountainM = 900e3, RoughM = 50e3;
        public const double SnowM = 700e3, RockM = 420e3, MetalRockM = 220e3, BeachM = 45e3;
        /// No land within this distance of the pole, fading in over PoleFadeM (the start board and its sea stay as they were).
        public const double PoleCalmM = 1500e3, PoleFadeM = 1000e3;
        /// Round 37 review: how much of the lake test's margin (wl below its 0.22 threshold) the land takes to come down to a lake.
        public const double LakeShore = 0.14;
        /// Round 37 review (b7 ran out of memory): the geography was not continuous at the finer levels - every wheel of the Wheel's
        /// chain down to a quarter of the cube counted in full, so at 8 m cubes the land's potential changed by 0.16 between
        /// neighbouring cubes (walls thousands of cubes tall), and the coasts and lake rims stepped straight to an 8 km floor. Now the
        /// chain is read no finer than ChainCellM (the wheels' fields come from wheels of a region's size, and the same chain serves
        /// every finer level); the land rises from sea level over CoastP of the potential; lakes weigh in continuously with the
        /// continent's strength (LakeFrom..LakeFull); and the noise's octaves finer than DetailWaveM shrink faster than they narrow
        /// (FineGain), so the fractal detail stays at every level but its slopes stay bounded.
        public const double ChainCellM = 131072.0, CoastP = 0.06, LakeFrom = 0.6, LakeFull = 0.7, DetailWaveM = 60e3, FineGain = 0.35;
        public const double LodGone = 0.25, LodFull = 1.0;

        public static class Biome
        {
            public const byte Ocean = 0, Lake = 1, Beach = 2, Grass = 3, Forest = 4, Dry = 5, Rock = 6, Snow = 7;
            public static readonly string[] Names = { "ocean", "lake", "beach", "grass", "forest", "dry", "rock", "snow" };
        }

        /// One place's geography.
        public struct Sample
        {
            /// Metres above sea level along the surface's outward normal (0 for the sea and lakes).
            public double Height;
            public byte Biome;
            /// The card's earth_width and metal values, as read here, and their 0..1 normalisations; the Water and Air shares.
            public double EarthWidth, MetalValue, Earth, Metal, Wet, Air;
            /// The first-tier (continent) and inner-ring (island) wheel strengths here, and the land potential (land above 0).
            public double Continent, Island, Potential;
            /// The first-tier wheel the place lies in (its world sector's colour index, 0..11), or -1.
            public int Anchor;
            public bool Land => Biome >= PlanetGeography.Biome.Beach;
        }

        public readonly WheelConfig Config;
        public readonly double Reach, Rim, FirstTierRadius, FirstTierCentre;
        private readonly WheelFeature _earth, _metal;
        private readonly double[] _vEarth, _vMetal;
        private readonly LedgeWheel.WheelBuffer _buf = new LedgeWheel.WheelBuffer();
        private readonly int _yun, _wim, _ela, _biz, _pfi, _quae;
        private readonly Dictionary<long, Cached> _cache = new Dictionary<long, Cached>();
        public int CacheBound = 400_000;
        public int Samples { get; private set; }
        public int CacheClears { get; private set; }

        public struct Cached { public float Height; public byte Biome; public float Air; }

        /// The card's own settings (the reference program's), with the geography's level-of-detail window.
        public PlanetGeography() : this(WheelConfig.Reference()) { }

        public PlanetGeography(WheelConfig card)
        {
            Config = card.Clone();
            Config.Layout.LodGone = LodGone;
            Config.Layout.LodFull = LodFull;
            Rim = Config.Layout.RimM;
            Reach = Rim * Config.Layout.WheelReach;
            FirstTierRadius = LedgeWheel.ChildSize * Reach;
            FirstTierCentre = LedgeWheel.ChildDist * Reach;
            _earth = Config.Feature("earth_width") ?? throw new ArgumentException("the settings have no earth_width feature");
            _metal = Config.Feature("metal") ?? throw new ArgumentException("the settings have no metal feature");
            _vEarth = LedgeWheel.ColourValues(_earth.Elements, Config);
            _vMetal = LedgeWheel.ColourValues(_metal.Elements, Config);
            _yun = Config.Names.IndexOf("Yun"); _wim = Config.Names.IndexOf("Wim");
            _ela = Config.Names.IndexOf("Ela"); _biz = Config.Names.IndexOf("Biz");
            _pfi = Config.Names.IndexOf("Pfi"); _quae = Config.Names.IndexOf("Quae");
        }

        /// The centre (plan metres: x = world X, y = world Z) of first-tier wheel j (the world sector j's outermost child).
        public void AnchorCentre(int j, out double x, out double y)
        {
            var L = Config.Layout;
            double turn = L.Clockwise ? 1.0 : -1.0, ang = L.WorldElaDeg * (Math.PI / 180.0) - turn * j * (Math.PI / 6.0);
            x = FirstTierCentre * Math.Cos(ang); y = FirstTierCentre * Math.Sin(ang);
        }

        public string AnchorName(int j) => j >= 0 && j < Config.Names.Count ? Config.Names[j] : "none";

        /// The geography at a plan point (metres; x = world X, y = world Z) for a cube of edge `cell` (metres).
        public void At(double x, double y, double cell, out Sample s)
        {
            Samples++;
            s = default;
            s.Anchor = -1;
            double d = Math.Sqrt(x * x + y * y);
            if (d >= Reach) return;                                                      // the sea between the wheels and the rim
            if (d <= PoleCalmM) return;                                                  // the calm sea round the pole: no land can be there
            if (LedgeWheel.WheelsAt(x, y, Math.Max(cell, ChainCellM), Config, _buf) != LedgeWheel.Zone.Wheels || _buf.Count == 0) return;
            // the card's earth_width and metal, from this one chain (LedgeWheel.Feature's formula, term for term)
            s.EarthWidth = FeatureHere(_earth, _vEarth, d);
            s.MetalValue = FeatureHere(_metal, _vMetal, d);
            double e = Clamp01((s.EarthWidth - 2750.0) / 3000.0), m = Clamp01((s.MetalValue - 0.05) / 0.5);
            s.Earth = e; s.Metal = m;
            // the shares: the mix (every wheel, by strength) and the wheels below the world's own
            double tot = 0, wetAll = 0, air = 0, tot1 = 0, wet1 = 0, sub = 0;
            for (int i = 0; i < _buf.Count; i++)
            {
                var w = _buf[i];
                double st = w.Strength, wt = w.Shares[_ela] + w.Shares[_biz];
                tot += st; wetAll += st * wt; air += st * (w.Shares[_pfi] + w.Shares[_quae]);
                if (i >= 1) { tot1 += st; wet1 += st * wt; }
                if (i >= 2) sub += SubGain * st * (w.Shares[_yun] + w.Shares[_wim] - SubWater * wt);
            }
            if (tot <= 0) return;
            double wet = 0.5 * (tot1 > 0 ? wet1 / tot1 : 0) + 0.5 * (wetAll / tot);
            s.Wet = wet; s.Air = air / tot;
            double cont = 0, isl = 0;
            if (_buf.Count > 1)
            {
                var w1 = _buf[1];
                int ring = (int)Math.Round(Math.Log(w1.Radius / FirstTierRadius) / Math.Log(LedgeWheel.RingStep));
                if (ring == 0) { cont = w1.Strength; s.Anchor = _buf[0].Colour; } else isl = w1.Strength;
            }
            double calm = LedgeWheel.Smooth((d - PoleCalmM) / PoleFadeM);
            cont *= calm; isl *= calm; sub *= calm;
            s.Continent = cont; s.Island = isl;
            double baseP = ContinentBase * cont + EarthWiden * cont * e + MetalWiden * cont * m + IslandGain * isl * (e + m);
            double gain = Math.Min(1.0, Math.Max(0.15, baseP / 0.4));
            // the largest the perturbation could be (the fractal noise's amplitudes sum below 2): skip the noise where land cannot be
            if (baseP - Threshold + (2.0 * NoiseAmp + Math.Max(0.0, sub)) * gain <= 0.0) { s.Potential = baseP - Threshold; return; }
            double n = Fbm(x, y, cell, NoiseWaveM, 11, false);
            double P = baseP - Threshold + (NoiseAmp * n + sub) * gain;
            s.Potential = P;
            if (P <= 0.0) return;                                                        // sea
            double wl = (wet - 0.30) * 2.2 + 0.25 * Fbm(x, y, cell, LakeWaveM, 71, false);
            if (cont >= LakeFull && wl > 0.22 && P > 0.08) { s.Biome = Biome.Lake; return; }    // an inland lake (at sea level)
            double ridge = Fbm(x, y, cell, RidgeWaveM, 37, true);
            double h = LandBaseM + PlainM * Math.Min(1.0, P / 0.45) * (0.6 + 0.5 * e)
                     + MountainM * m * ridge * Math.Min(1.0, P / 0.25) + RoughM * Fbm(x, y, cell, RoughWaveM, 53, false);
            // round 37 review: the land slopes down to its lakes (b6 dropped from full height straight to the lake's sea level: walls
            // tens of cubes tall at the finer levels); the shore ramp runs over the last LakeShore of the lake test's margin, weighed
            // in with the continent's strength (no step where lakes begin to be allowed); and it rises from the sea over CoastP
            double lakeW = LedgeWheel.Smooth((cont - LakeFrom) / (LakeFull - LakeFrom));
            h *= 1.0 - lakeW * (1.0 - LedgeWheel.Smooth((0.22 - wl) / LakeShore));
            h = Math.Max(0.0, h) * LedgeWheel.Smooth(P / CoastP);
            s.Height = h;
            s.Biome = h > SnowM ? Biome.Snow
                    : h > RockM || (m > 0.35 && h > MetalRockM) ? Biome.Rock
                    : h < BeachM ? Biome.Beach
                    : e > 0.5 ? Biome.Dry
                    : wet > 0.26 ? Biome.Forest
                    : Biome.Grass;
        }

        /// LedgeWheel.Feature's value for this place from the chain already in the buffer (its zone is Wheels).
        private double FeatureHere(WheelFeature f, double[] v, double d)
        {
            var L = Config.Layout;
            double inland = Reach - d > 0.0 ? Reach - d : 0.0;
            double near = f.SeaReachM > 0.0 ? Math.Exp(-inland / f.SeaReachM) : (inland <= 0.0 ? 1.0 : 0.0);
            double value = f.Base + f.Out * d / Rim + f.Sun * LedgeWheel.Sunlight(d / Rim, Config) + f.Sea * near;
            for (int i = 0; i < _buf.Count; i++)
            {
                var w = _buf[i];
                double sum = 0.0;
                for (int q = 0; q < 12; q++) sum += w.Shares[q] * v[q];
                value += w.Strength * f.AtWorldSize * Math.Pow(w.Radius / Reach, f.Exponent) * sum;
            }
            if (f.InSea.HasValue)
            {
                double shore = L.ShoreBlend > 0.0 ? LedgeWheel.Smooth(inland / (L.ShoreBlend * Reach)) : (inland > 0.0 ? 1.0 : 0.0);
                value = f.InSea.Value + (value - f.InSea.Value) * shore;
            }
            if (f.Low.HasValue) value = value > f.Low.Value ? value : f.Low.Value;
            if (f.High.HasValue) value = value < f.High.Value ? value : f.High.Value;
            return value;
        }

        private static double Clamp01(double t) => t < 0 ? 0 : t > 1 ? 1 : t;

        /// The geography of a level-k cube's plan position, cached (the planet asks many times per column). The key quantises the plan
        /// point to half cubes, so cube centres and lattice corners (footprint centres) each have their own entry.
        public Cached Cell(int k, double x, double y)
        {
            double s = (double)(1L << k);
            long ix = (long)Math.Floor(2.0 * x / s + 0.5), iy = (long)Math.Floor(2.0 * y / s + 0.5);
            long key = ((long)k << 58) | ((ix & 0x1FFFFFFFL) << 29) | (iy & 0x1FFFFFFFL);
            if (_cache.TryGetValue(key, out var c)) return c;
            if (_cache.Count >= CacheBound) { _cache.Clear(); CacheClears++; }
            At(ix * 0.5 * s, iy * 0.5 * s, s, out var smp);
            c = new Cached { Height = (float)smp.Height, Biome = smp.Biome, Air = (float)smp.Air };
            _cache[key] = c;
            return c;
        }

        // ------------------------------------------------------------------ deterministic value noise (plan coordinates; no state)

        private static ulong Mix64(ulong a)
        {
            unchecked
            {
                a += 0x9E3779B97F4A7C15UL;
                a = (a ^ (a >> 30)) * 0xBF58476D1CE4E5B9UL;
                a = (a ^ (a >> 27)) * 0x94D049BB133111EBUL;
                return a ^ (a >> 31);
            }
        }

        private static double Lattice(long ix, long iz, int seed)
        {
            unchecked
            {
                ulong a = (ulong)(uint)ix | ((((ulong)(uint)iz) << 32) ^ ((ulong)seed * 0x632BE59BD9B4E019UL));
                return (Mix64(a) >> 11) * (1.0 / 9007199254740992.0) * 2.0 - 1.0;
            }
        }

        private static double Noise(double x, double z, int seed)
        {
            double fx0 = Math.Floor(x), fz0 = Math.Floor(z);
            long ix = (long)fx0, iz = (long)fz0;
            double fx = x - fx0, fz = z - fz0;
            double sx = fx * fx * (3 - 2 * fx), sz = fz * fz * (3 - 2 * fz);
            double a = Lattice(ix, iz, seed), b = Lattice(ix + 1, iz, seed), c = Lattice(ix, iz + 1, seed), d = Lattice(ix + 1, iz + 1, seed);
            double ab = a + (b - a) * sx, cd = c + (d - c) * sx;
            return ab + (cd - ab) * sz;
        }

        /// Fractal value noise: octaves from `wave0` (metres) halving, each counting fully when its wave is 4 cells or more and not at
        /// all at 2 (so a coarser cube never sees detail finer than it can draw, and a finer one adds the next octaves). Amplitudes halve.
        public static double Fbm(double x, double z, double cell, double wave0, int seed, bool ridged)
        {
            double total = 0, amp = 1, wave = wave0;
            for (int o = 0; o < 26; o++)
            {
                double w = (wave / cell - 2.0) / 2.0;
                if (w <= 0) break;
                if (w > 1) w = 1;
                double n = Noise(x / wave, z / wave, seed + o);
                if (ridged) { n = 1.0 - Math.Abs(n); n *= n; }
                total += w * amp * n;
                amp *= wave > DetailWaveM ? 0.5 : FineGain; wave *= 0.5;
            }
            return total;
        }
    }
}
