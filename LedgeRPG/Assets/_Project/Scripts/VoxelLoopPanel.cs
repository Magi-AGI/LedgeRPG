using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Magi.LedgeRPG
{
    /// LANE 3 (narrow 4X loop), slice 2: the WORDS of the loop's own panel, and the launch switch that gates it. Pure C#, no
    /// UnityEngine: every line a player would see is made here, so the .NET tests assert it with the Editor closed. VoxelLoopHud only
    /// draws what this hands it.
    ///
    /// PROVISIONAL, ALL OF IT, like VoxelLoop. Q-3 is the owner's open question: how a turn's production scales with its tier and its
    /// simulated time, and what these things are called in canon. Nothing here answers it. The panel's second line says so in every
    /// state, and its third names the placeholder scaling the numbers come from.
    ///
    /// It only reads: it calls no member that changes a VoxelLoop or a VoxelWalker. It names no key, because none is bound to the loop.
    public sealed class VoxelLoopPanel
    {
        /// The launch switch, OFF unless given: FlagArg RULE, where RULE is the exact name of one of LoopYields' placeholders. RULE is
        /// required: a loop cannot be built without a scaling and picking one is Q-3, so the launch says which placeholder it shows.
        public const string FlagArg = "--lane3-loop";

        public const string Title = "4X LOOP (prototype)";
        public const string Provisional = "PROVISIONAL \u2014 not canon, Q-3 open";

        /// Sites listed one by one, two lines each; the totals count every site. At the demo's 16 px a line that keeps the panel to 256 px
        /// unless a line wraps, about the room between the demo's hint and status panels on a 1280 x 720 screen.
        public const int MaxSiteRows = 4;

        // ------------------------------------------------------------------ the switch

        /// The placeholder scaling with exactly this name, or null. No default, and no nearest match.
        public static LoopYieldRule Scaling(string name)
        {
            if (name == nameof(LoopYields.PerSimulatedSecond)) return LoopYields.PerSimulatedSecond;
            if (name == nameof(LoopYields.PerTurnFlat)) return LoopYields.PerTurnFlat;
            return null;
        }

        /// Whether a launch with these arguments asks for the panel, and over which placeholder. False without FlagArg: nothing was
        /// asked, and `why` is empty. False too with FlagArg and no placeholder named after it: `why` then says what is missing, so a
        /// mistyped launch is not a silent one.
        public static bool Asked(string[] args, out string scaling, out LoopYieldRule rule, out string why)
        {
            scaling = null; rule = null; why = "";
            int i = args == null ? -1 : Array.IndexOf(args, FlagArg);
            if (i < 0) return false;
            string name = i + 1 < args.Length ? args[i + 1] : "";
            rule = Scaling(name);
            if (rule == null)
            {
                why = FlagArg + " needs the name of a placeholder scaling after it, " + nameof(LoopYields.PerSimulatedSecond) + " or " +
                      nameof(LoopYields.PerTurnFlat) + " (Q-3 is open, so there is no default): the loop stays off";
                return false;
            }
            scaling = name;
            return true;
        }

        // ------------------------------------------------------------------ the one decision, as the panel words it

        /// Which halves of the decision a site could take now. The rules decide (VoxelLoop.Invest, VoxelLoop.Draw); this reads the same
        /// public state they check, and a test holds the two together over many random games.
        public static void Open(VoxelLoop loop, LoopSite site, out bool invest, out bool draw)
        {
            bool acted = site.LastActionTurn == loop.Turn;
            invest = !acted && site.InvestLevel < loop.MaxInvestLevel && site.Stock >= loop.InvestCost(site.InvestLevel);
            draw = !acted && site.Stock > 0;
        }

        /// The action a site is still waiting for this turn, in words.
        public static string Pending(VoxelLoop loop, LoopSite site)
        {
            if (site.LastActionTurn == loop.Turn) return "none, " + site.LastAction + " taken this turn";
            Open(loop, site, out bool invest, out bool draw);
            string investFor = "Invest " + N(loop.InvestCost(site.InvestLevel));
            string notYet = site.InvestLevel >= loop.MaxInvestLevel ? "Invest: at the level cap" : "Invest needs " + N(loop.InvestCost(site.InvestLevel));
            if (invest && draw) return investFor + " or Draw " + N(site.Stock);
            if (invest) return investFor + " (nothing to Draw)";
            if (draw) return "Draw " + N(site.Stock) + " (" + notYet + ")";
            return "nothing possible yet (" + notYet + ", nothing to Draw)";
        }

        // ------------------------------------------------------------------ the panel

        private readonly string _scaling;
        private readonly List<string> _lines = new List<string>();
        private readonly StringBuilder _sb = new StringBuilder(160);

        public IReadOnlyList<string> Lines => _lines;
        /// The lines as one text, for drawing.
        public string Text { get; private set; } = "";
        /// How many times the words have been built: an unchanged Refresh builds nothing.
        public int Rebuilds { get; private set; }

        /// `scaling`: the name of the placeholder the loop was built with. The panel cannot read it off the loop, so whoever builds the
        /// loop passes both from one place (Asked).
        public VoxelLoopPanel(string scaling) { _scaling = scaling; }

        /// Brings the words up to date with the loop and, when given, the unit (read only). True when they were rebuilt. Called every
        /// frame it costs a few comparisons: with nothing changed it builds no string and allocates nothing.
        public bool Refresh(VoxelLoop loop, VoxelWalker unit = null)
        {
            if (Rebuilds > 0 && Unchanged(loop, unit)) return false;
            Remember(loop, unit);
            Build(loop, unit);
            Rebuilds++;
            return true;
        }

        private void Build(VoxelLoop loop, VoxelWalker unit)
        {
            _lines.Clear();
            _lines.Add(Title);
            _lines.Add(Provisional);
            _lines.Add("Scaling: " + (string.IsNullOrEmpty(_scaling) ? "NOT NAMED" : _scaling) + " (a placeholder)");
            if (loop == null) _lines.Add("No loop is running");
            else
            {
                _sb.Clear().Append("Turn ").Append(N(loop.Turn)).Append(": ");
                if (loop.TurnsAdvanced == 0) _sb.Append("none ended, 0 s simulated");
                else
                    _sb.Append(N(loop.TurnsAdvanced)).Append(" ended, ").Append(N(loop.AccruedSeconds)).Append(" s simulated; the last was tier ")
                       .Append(N(loop.LastEndedTier)).Append(" (").Append(N(VoxelLedger.TurnSeconds(loop.LastEndedTier))).Append(" s)");
                _lines.Add(_sb.ToString());

                // the unit's clock is the real one: a loop told of a turn twice, or not at all, shows here at once (and a loop built after
                // the unit's first turn has ended shows apart from the start, because it is)
                if (unit != null)
                {
                    long apart = unit.SimulatedSeconds - loop.AccruedSeconds;
                    _lines.Add("Unit's clock: " + N(unit.SimulatedSeconds) + " s, " + (apart == 0 ? "the same" : N(Math.Abs(apart)) + " s APART"));
                }

                long standing = 0;
                for (int i = 0; i < loop.Sites.Count; i++) standing = checked(standing + loop.Sites[i].Stock);
                _lines.Add(loop.Sites.Count == 0 ? "Sites 0: none founded yet"
                    : "Sites " + N(loop.Sites.Count) + ": stock " + N(standing) + ", banked " + N(loop.TotalBanked()) + ", produced " + N(loop.TotalProduced));

                for (int i = 0; i < loop.Sites.Count && i < MaxSiteRows; i++)
                {
                    var s = loop.Sites[i];
                    _sb.Clear().Append(N(i + 1)).Append(". ").Append(s.Cell.ToString());
                    if (s.NamedCell != s.Cell) _sb.Append(", founded as ").Append(s.NamedCell.ToString());
                    if (unit != null && unit.Position == s.Cell) _sb.Append(" (unit here)");
                    _sb.Append(": level ").Append(N(s.InvestLevel)).Append(", stock ").Append(N(s.Stock)).Append(", banked ").Append(N(s.Banked));
                    _lines.Add(_sb.ToString());
                    _lines.Add("   pending: " + Pending(loop, s));
                }
                int more = loop.Sites.Count - MaxSiteRows;
                if (more > 0) _lines.Add("and " + N(more) + " more, not listed");
            }
            Text = string.Join("\n", _lines);
        }

        private static string N(long v) => v.ToString("#,0", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ what the words were last built from

        // Everything Build reads, kept and compared value by value (not hashed), so an unchanged frame is certain to be unchanged.
        private VoxelLoop _loop;
        private VoxelWalker _unit;
        private int _turn, _ended, _tier, _levelCap;
        private long _seconds, _produced, _costUnit, _unitClock;
        private VoxelCellId _unitAt;
        private readonly List<Seen> _seen = new List<Seen>();

        private struct Seen
        {
            public LoopSite Site;
            public int Level, ActedTurn;
            public LoopAction Acted;
            public long Stock, Banked;
        }

        private bool Unchanged(VoxelLoop loop, VoxelWalker unit)
        {
            if (!ReferenceEquals(loop, _loop) || !ReferenceEquals(unit, _unit)) return false;
            if (unit != null && (unit.SimulatedSeconds != _unitClock || unit.Position != _unitAt)) return false;
            if (loop == null) return true;
            if (loop.Turn != _turn || loop.TurnsAdvanced != _ended || loop.LastEndedTier != _tier || loop.AccruedSeconds != _seconds ||
                loop.TotalProduced != _produced || loop.InvestCostUnit != _costUnit || loop.MaxInvestLevel != _levelCap ||
                loop.Sites.Count != _seen.Count) return false;
            for (int i = 0; i < _seen.Count; i++)
            {
                var s = loop.Sites[i]; var was = _seen[i];
                if (!ReferenceEquals(s, was.Site) || s.InvestLevel != was.Level || s.Stock != was.Stock || s.Banked != was.Banked ||
                    s.LastActionTurn != was.ActedTurn || s.LastAction != was.Acted) return false;
            }
            return true;
        }

        private void Remember(VoxelLoop loop, VoxelWalker unit)
        {
            _loop = loop; _unit = unit;
            if (unit != null) { _unitClock = unit.SimulatedSeconds; _unitAt = unit.Position; }
            _seen.Clear();
            if (loop == null) return;
            _turn = loop.Turn; _ended = loop.TurnsAdvanced; _tier = loop.LastEndedTier; _seconds = loop.AccruedSeconds;
            _produced = loop.TotalProduced; _costUnit = loop.InvestCostUnit; _levelCap = loop.MaxInvestLevel;
            for (int i = 0; i < loop.Sites.Count; i++)
            {
                var s = loop.Sites[i];
                _seen.Add(new Seen { Site = s, Level = s.InvestLevel, ActedTurn = s.LastActionTurn, Acted = s.LastAction, Stock = s.Stock, Banked = s.Banked });
            }
        }
    }
}
