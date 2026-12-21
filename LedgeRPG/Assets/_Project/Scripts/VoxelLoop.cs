using System;
using System.Collections.Generic;
using System.Globalization;

namespace Magi.LedgeRPG
{
    // =====================================================================================================================
    // LANE 3 (narrow 4X loop) — slice 1, the smallest rule that shows state changing over turns and ONE real decision.
    //
    // PROVISIONAL, ALL OF IT. Q-3, the owner's open question, is NOT decided here:
    //   (a) how per-turn change scales with each turn's tier and simulated time, and
    //   (b) what the 4X entities are in canon.
    // Therefore:
    //   * (a) is NOT written into this file. It is INJECTED as a LoopYieldRule delegate. The rules object cannot compute a
    //     yield without being handed one, so no scaling shape can be smuggled in as a "default". LoopYields below holds
    //     clearly-labelled PLACEHOLDER rules used only to exercise the mechanism in tests.
    //   * (b) every name here — "site", "stock", "Invest", "Draw", "InvestLevel" — is a PLACEHOLDER chosen to be obviously
    //     non-canonical. None of it is canon; none of it should be shown to a player until Q-3 is answered.
    // Every number below is provisional and is exposed as a settable field, so nothing is baked into the type.
    //
    // WHAT THIS BUILDS ON (existing rules only; nothing new about movement, routes, time or ids):
    //   VoxelCellId  — the spatial id. A site is anchored to a REAL cell of a REAL planet, validated through VoxelPlanet.
    //   VoxelPlanet  — IsCell / WalkTargetOf decide whether a hex exists and which walk cell stands for it.
    //   VoxelLedger  — TurnSeconds(tier) is the ONLY source of a turn's simulated length. This file never invents time.
    //   VoxelWalker  — READ ONLY. The loop reads Position / Turn / TurnTier and never writes them.
    //
    // THE FIRST-CITY SLICE (additive; slice 1's rules and numbers are unchanged): a city is a site founded by FoundCity, which spends
    // a settler and asks an injected CityYieldSource (VoxelCity.cs) what the city gathers; each turn a city adds the injected
    // LoopYieldRule's amount times that. A city's turn is Grow (Invest) or Settler (MakeSettler), one action a turn as before.
    // For a playtest, not a canonical economy: gathering from terrain is one CityYieldSource, and production sites would be another.
    //
    // THE CONTRACT THAT KEEPS THE LANE SAFE (it must not break movement, routes or the turn ledger):
    //   This file holds NO reference that lets it mutate a VoxelWalker or a VoxelPlanet. It calls only read-only members.
    //   A turn still ends in exactly one place — VoxelWalker.AdvanceTurn. This loop is told, afterwards, which tier the
    //   turn that just ended was run at; it never ends a turn itself and never advances the simulation clock.
    // =====================================================================================================================

    /// The actions. Slice 1: exactly one of Invest / Draw may be taken at a site in a turn: that mutual exclusion IS the decision.
    /// The first-city slice adds Settler (a city spends stock on a settler), under the same one-action-a-turn rule, so a city's
    /// turn is Grow (Invest) or Settler. PROVISIONAL names (Q-3 b).
    public enum LoopAction : byte { None = 0, Invest = 1, Draw = 2, Settler = 3 }

    /// The result of asking for an action: taken or refused, always with a reason. Never throws for a mere refusal, so a
    /// HUD can show the reason and a test can assert on it.
    public readonly struct LoopOutcome
    {
        public readonly bool Ok;
        public readonly LoopAction Action;
        public readonly long Amount;   // Invest: stock spent. Draw: stock banked.
        public readonly string Note;

        public LoopOutcome(bool ok, LoopAction action, long amount, string note)
        {
            Ok = ok; Action = action; Amount = amount; Note = note ?? "";
        }

        public override string ToString() =>
            (Ok ? "ok " : "refused ") + Action.ToString().ToLowerInvariant() +
            (Amount != 0 ? " " + Amount.ToString(CultureInfo.InvariantCulture) : "") +
            (Note.Length > 0 ? ": " + Note : "");
    }

    /// Q-3 (a), INJECTED AND UNDECIDED. Given the tier of the turn that just ended, that turn's simulated length in seconds
    /// (always VoxelLedger.TurnSeconds of that tier — the caller does not get to invent it), and a site's current invest
    /// level, return the stock that turn produced. Whatever Q-3 is answered with becomes one implementation of this
    /// delegate; nothing else in the lane has to change.
    public delegate long LoopYieldRule(int turnTier, long turnSeconds, int investLevel);

    /// PLACEHOLDER yield rules. These exist ONLY so the mechanism can be exercised before Q-3 is answered. They are not
    /// proposals and they are not canon. Two deliberately different SHAPES are provided, because the tests use the pair to
    /// prove the rules object is agnostic to the answer rather than quietly dependent on one shape.
    public static class LoopYields
    {
        /// PLACEHOLDER A — "time carries the change": a turn produces in proportion to the simulated seconds it spanned, so
        /// a coarse turn (a high tier) produces far more than a fine one. Shows the Q-3 question at its sharpest: tier is
        /// load-bearing, not cosmetic, because TurnSeconds = 6 x 10^n.
        public static long PerSimulatedSecond(int turnTier, long turnSeconds, int investLevel) =>
            checked(turnSeconds * investLevel);

        /// PLACEHOLDER B — "a turn is a turn": every turn produces the same regardless of its tier or simulated length.
        /// The opposite answer to Q-3 (a), and the reason the scaling must stay injected.
        public static long PerTurnFlat(int turnTier, long turnSeconds, int investLevel) => investLevel;
    }

    /// One PROVISIONAL site, anchored to one real walk cell. Mutated only by VoxelLoop.
    public sealed class LoopSite
    {
        /// The real walk cell this site stands on (level 0). A hex handed to Found is resolved to its walk target first.
        public VoxelCellId Cell { get; internal set; }
        /// The cell as the caller named it — a level-k hex keeps its own id here for the HUD. Equal to Cell when founded flat.
        public VoxelCellId NamedCell { get; internal set; }
        /// PROVISIONAL. Raises future yield; the only thing Invest buys.
        public int InvestLevel { get; internal set; }
        /// PROVISIONAL. Unbanked production sitting at the site. Invest spends it; Draw banks it.
        public long Stock { get; internal set; }
        /// PROVISIONAL. Total banked out of this site over the whole game.
        public long Banked { get; internal set; }
        public int InvestCount { get; internal set; }
        public int DrawCount { get; internal set; }
        /// The loop turn number in which an action was last taken here; 0 = never. Enforces one action per site per turn.
        public int LastActionTurn { get; internal set; }
        public LoopAction LastAction { get; internal set; }

        /// First-city slice: what this site gathers, when it is a city (VoxelLoop.FoundCity); null for a slice-1 site.
        public CityYield Yield { get; internal set; }
        public bool IsCity => Yield != null;
        /// 1 for the first city founded, 2 for the next, ...; 0 for a slice-1 site.
        public int CityNumber { get; internal set; }
        /// The loop turn the city was founded in; 0 for a slice-1 site.
        public int FoundedTurn { get; internal set; }
        public int SettlerCount { get; internal set; }
        /// What the injected rule's result is multiplied by each turn: a city's Yield.PerTurn; 1 for a slice-1 site (so slice 1's
        /// numbers are exactly what they were).
        public long YieldPerTurn => Yield != null ? Yield.PerTurn : 1;

        internal LoopSite(VoxelCellId cell, VoxelCellId named, int investLevel)
        {
            Cell = cell; NamedCell = named; InvestLevel = investLevel;
        }

        public override string ToString() =>
            Cell.ToString() + " lvl " + InvestLevel.ToString(CultureInfo.InvariantCulture) +
            " stock " + Stock.ToString(CultureInfo.InvariantCulture) +
            " banked " + Banked.ToString(CultureInfo.InvariantCulture) +
            (IsCity ? " city " + CityNumber.ToString(CultureInfo.InvariantCulture) + " " + Yield.Hex + " gathers " + Yield.PerTurn.ToString(CultureInfo.InvariantCulture) +
                      " settlers made " + SettlerCount.ToString(CultureInfo.InvariantCulture) : "");
    }

    /// Slice 1's rules object. Pure C#: no UnityEngine, so it runs in .NET with the Editor closed.
    ///
    /// The loop of one turn, as the lane drives it (VoxelPlanetDemo.cs has no line for it; in play, the first-city slice's HUD,
    /// VoxelCityHud, drives it when the launch asks, and learns of each turn's end by watching the unit's own turn count):
    ///     1. the player ends a turn            -> VoxelWalker.AdvanceTurn(tier)   (unchanged, still the only turn end)
    ///     2. the loop is told what just ended  -> VoxelLoop.AdvanceTurn(endedTier)
    ///     3. the player takes ONE action       -> Invest(site) xor Draw(site)
    public sealed class VoxelLoop
    {
        private readonly VoxelPlanet _planet;                 // read only: IsCell / WalkTargetOf
        private readonly LoopYieldRule _yield;                // Q-3 (a), injected; never defaulted
        private readonly List<LoopSite> _sites = new List<LoopSite>();
        private readonly Dictionary<VoxelCellId, LoopSite> _byCell = new Dictionary<VoxelCellId, LoopSite>();

        /// PROVISIONAL. Cost in stock to raise a site from level L to L+1 is InvestCostUnit * L. Settable so no number is
        /// baked into the type; the shape of the cost curve is itself a Q-3 follow-up and is NOT claimed to be right.
        public long InvestCostUnit = 12;

        /// PROVISIONAL ceiling, so a long cannot overflow at the scaled body's coarse tiers (tier 17 is 6 x 10^17 s a turn).
        public int MaxInvestLevel = 64;

        /// First-city slice, PROVISIONAL: what a settler costs a city, in stock.
        public long SettlerCost = 30;

        /// First-city slice, PROVISIONAL: the fewest hexes (of the yield source's level) between two cities. 3 keeps the rings of
        /// the terrain source (a hex and the six round it) apart.
        public int MinCitySpacing = 3;

        /// First-city slice: settlers waiting to found a city. They travel with the one unit on the map (the demo has one).
        public int Settlers { get; private set; }
        public int CitiesFounded { get; private set; }
        public int SettlersMade { get; private set; }

        /// The loop's own turn counter: how many turns the loop has been advanced through, starting at 1 like the walker's.
        /// This MIRRORS the walker's turn; it is not a second clock and nothing reads it as authority on time.
        public int Turn { get; private set; } = 1;

        /// Simulated seconds the loop has accrued over, summed from VoxelLedger.TurnSeconds of each ENDED turn's tier.
        /// Kept only so the loop can be checked against VoxelWalker.SimulatedSeconds; the walker remains the real clock.
        public long AccruedSeconds { get; private set; }

        /// The tier of the last turn the loop was advanced over; -1 before the first advance.
        public int LastEndedTier { get; private set; } = -1;

        public long TotalProduced { get; private set; }
        public int TurnsAdvanced { get; private set; }
        public IReadOnlyList<LoopSite> Sites => _sites;

        public VoxelLoop(VoxelPlanet planet, LoopYieldRule yieldRule)
        {
            _planet = planet ?? throw new ArgumentNullException(nameof(planet));
            // Deliberately no default: Q-3 (a) is open, so a caller MUST state which scaling it is using.
            _yield = yieldRule ?? throw new ArgumentNullException(nameof(yieldRule),
                "the per-turn scaling is Q-3, an open question, and is not decided here: inject a LoopYieldRule");
        }

        /// First-city slice: a loop that starts with `settlers` settlers (the slice starts with one, initially selected).
        public VoxelLoop(VoxelPlanet planet, LoopYieldRule yieldRule, int settlers) : this(planet, yieldRule)
        {
            if (settlers < 0) throw new ArgumentOutOfRangeException(nameof(settlers));
            Settlers = settlers;
        }

        public LoopSite SiteAt(VoxelCellId cell) => _byCell.TryGetValue(cell, out var s) ? s : null;

        /// Found a site on a real map cell. `cell` may be a level-0 walk cell or a level-k hex; a hex is resolved to the
        /// walk cell that stands for it, exactly as an order to that hex would be (VoxelPlanet.WalkTargetOf), so the loop
        /// and movement can never disagree about where a hex is.
        /// Refuses: a cell the planet does not have, a hex with no walk target, a cell already taken.
        public LoopOutcome Found(VoxelCellId cell, out LoopSite site)
        {
            site = null;
            VoxelCellId? resolved = _planet.WalkTargetOf(cell);
            if (!resolved.HasValue)
                return new LoopOutcome(false, LoopAction.None, 0, "no walk cell there: " + cell);
            VoxelCellId at = resolved.Value;
            if (!_planet.IsCell(at))
                return new LoopOutcome(false, LoopAction.None, 0, "not a walk cell: " + at);
            if (_byCell.ContainsKey(at))
                return new LoopOutcome(false, LoopAction.None, 0, "a site already stands at " + at);
            site = new LoopSite(at, cell, 1);
            _sites.Add(site);
            _byCell.Add(at, site);
            return new LoopOutcome(true, LoopAction.None, 0, "founded at " + at);
        }

        /// Found a site where a unit actually stands. The walker is READ ONLY here — this never moves it, never ends its
        /// turn and never touches its budget or clock.
        public LoopOutcome FoundWhereStanding(VoxelWalker walker, out LoopSite site)
        {
            site = null;
            if (walker == null) return new LoopOutcome(false, LoopAction.None, 0, "no unit");
            return Found(walker.Position, out site);
        }

        /// Accrue the turn that just ENDED. `endedTurnTier` is the tier that turn was run at — VoxelWalker.TurnTier read
        /// BEFORE AdvanceTurn, or equivalently the tier the walker's own clock just added. One call per ended turn: the
        /// caller must not call this twice for one turn (the demo's "no double integration of time" rule, VoxelTurns).
        public long AdvanceTurn(int endedTurnTier)
        {
            if (endedTurnTier < 0 || endedTurnTier > VoxelLedger.MaxTier)
                throw new ArgumentOutOfRangeException(nameof(endedTurnTier),
                    "tier " + endedTurnTier.ToString(CultureInfo.InvariantCulture) + ": the ledger's ceiling is tier " +
                    VoxelLedger.MaxTier.ToString(CultureInfo.InvariantCulture));

            long seconds = VoxelLedger.TurnSeconds(endedTurnTier);   // the ledger decides, not this file
            long produced = 0;
            for (int i = 0; i < _sites.Count; i++)
            {
                var s = _sites[i];
                long add = Gathers(s.YieldPerTurn, s.InvestLevel, endedTurnTier); // a city: x what its source says; slice 1: x 1
                s.Stock = checked(s.Stock + add);
                produced = checked(produced + add);
            }
            TotalProduced = checked(TotalProduced + produced);
            AccruedSeconds = checked(AccruedSeconds + seconds);
            LastEndedTier = endedTurnTier;
            TurnsAdvanced++;
            Turn++;
            return produced;
        }

        /// What a turn of `tier` adds to a site that gathers `perTurn` (a city's Yield.PerTurn; 1 for a slice-1 site) at `level`:
        /// the injected rule's amount (never below 0) times perTurn. AdvanceTurn adds exactly this, so a preview that calls it with the
        /// tier of the turn in progress shows what that turn's end will add.
        public long Gathers(long perTurn, int level, int tier)
        {
            long add = _yield(tier, VoxelLedger.TurnSeconds(tier), level);
            if (add < 0) add = 0;
            return checked(add * perTurn);
        }

        /// THE DECISION, half one: spend this site's stock to raise its invest level, so later turns produce more.
        /// Costs stock now and banks nothing.
        public LoopOutcome Invest(LoopSite site)
        {
            var gate = Gate(site, LoopAction.Invest);
            if (!gate.Ok) return gate;
            if (site.InvestLevel >= MaxInvestLevel)
                return new LoopOutcome(false, LoopAction.Invest, 0, "already at the provisional level cap");
            long cost = InvestCost(site.InvestLevel);
            if (site.Stock < cost)
                return new LoopOutcome(false, LoopAction.Invest, 0,
                    "needs " + cost.ToString(CultureInfo.InvariantCulture) + ", has " +
                    site.Stock.ToString(CultureInfo.InvariantCulture));
            site.Stock -= cost;
            site.InvestLevel++;
            site.InvestCount++;
            Take(site, LoopAction.Invest);
            return new LoopOutcome(true, LoopAction.Invest, cost,
                "level " + site.InvestLevel.ToString(CultureInfo.InvariantCulture));
        }

        /// THE DECISION, half two: bank everything standing at this site now. Takes the value immediately and gives up the
        /// chance to have spent it on a higher level this turn.
        public LoopOutcome Draw(LoopSite site)
        {
            var gate = Gate(site, LoopAction.Draw);
            if (!gate.Ok) return gate;
            if (site.Stock <= 0)
                return new LoopOutcome(false, LoopAction.Draw, 0, "nothing to draw");
            long taken = site.Stock;
            site.Stock = 0;
            site.Banked = checked(site.Banked + taken);
            site.DrawCount++;
            Take(site, LoopAction.Draw);
            return new LoopOutcome(true, LoopAction.Draw, taken, "banked " + taken.ToString(CultureInfo.InvariantCulture));
        }

        // ------------------------------------------------------------------ first-city slice: found a city, make a settler

        /// THE CHECK behind Found City, made without founding anything: the HUD's preview calls exactly this, so what a preview promises
        /// is what FoundCity does. `yield` is what a city on `at` would gather (null only when the source gave nothing), returned even
        /// when the outcome is a refusal, so a preview can show a spot's worth while saying why it cannot be taken yet.
        /// Refuses, in this order: no settler; no walk cell there; the source's own refusal (water); closer than MinCitySpacing hexes
        /// to a city (so standing in a city reads "too close to City N: 0 hexes apart"); any other site already on that walk cell.
        public LoopOutcome CityCheck(VoxelCellId at, CityYieldSource source, out CityYield yield)
        {
            if (source == null) throw new ArgumentNullException(nameof(source), "a city's yield comes from an injected CityYieldSource");
            yield = source(_planet, at);
            if (Settlers <= 0)
                return new LoopOutcome(false, LoopAction.None, 0, "no settler: a city makes one for " + SettlerCost.ToString(CultureInfo.InvariantCulture) + " stock");
            VoxelCellId? resolved = _planet.WalkTargetOf(at);
            if (!resolved.HasValue) return new LoopOutcome(false, LoopAction.None, 0, "no walk cell there: " + at);
            if (yield == null) return new LoopOutcome(false, LoopAction.None, 0, "the yield source said nothing about " + at);
            if (!yield.Ok) return new LoopOutcome(false, LoopAction.None, 0, yield.Refusal);
            for (int i = 0; i < _sites.Count; i++)
            {
                var c = _sites[i];
                if (!c.IsCity || c.Yield.Hex.Level != yield.Hex.Level) continue;
                int apart = c.Yield.Hex.StepsTo(yield.Hex);
                if (apart < MinCitySpacing)
                    return new LoopOutcome(false, LoopAction.None, 0,
                        "too close to City " + c.CityNumber.ToString(CultureInfo.InvariantCulture) + ": " + apart.ToString(CultureInfo.InvariantCulture) +
                        (apart == 1 ? " hex" : " hexes") + " apart, at least " + MinCitySpacing.ToString(CultureInfo.InvariantCulture));
            }
            if (_byCell.ContainsKey(resolved.Value)) return new LoopOutcome(false, LoopAction.None, 0, "a site already stands at " + resolved.Value);
            return new LoopOutcome(true, LoopAction.None, 0, "a city here gathers " + yield.PerTurn.ToString(CultureInfo.InvariantCulture) + " a turn at size 1");
        }

        /// Found a city where `at` names (the unit's own cell, in the HUD): CityCheck, then the site, then the settler is spent. The unit
        /// is never touched (it is not even passed in). Refusals are CityCheck's, word for word.
        public LoopOutcome FoundCity(VoxelCellId at, CityYieldSource source, out LoopSite city)
        {
            city = null;
            var check = CityCheck(at, source, out var yield);
            if (!check.Ok) return check;
            var founded = Found(at, out city);
            if (!founded.Ok) return founded; // cannot happen after CityCheck; kept so a refusal is never lost
            city.Yield = yield;
            city.CityNumber = ++CitiesFounded;
            city.FoundedTurn = Turn;
            Settlers--;
            return new LoopOutcome(true, LoopAction.None, 0,
                "City " + city.CityNumber.ToString(CultureInfo.InvariantCulture) + " founded on " + yield.Hex + ", gathering " +
                yield.PerTurn.ToString(CultureInfo.InvariantCulture) + " a turn");
        }

        /// A city's other choice for its turn: spend SettlerCost stock on a settler, who joins the unit. One action a turn, like Invest
        /// (the city's Grow): a turn spent on a settler is a turn not spent growing.
        public LoopOutcome MakeSettler(LoopSite city)
        {
            var gate = Gate(city, LoopAction.Settler);
            if (!gate.Ok) return gate;
            if (!city.IsCity) return new LoopOutcome(false, LoopAction.Settler, 0, "only a city makes settlers");
            if (city.Stock < SettlerCost)
                return new LoopOutcome(false, LoopAction.Settler, 0,
                    "needs " + SettlerCost.ToString(CultureInfo.InvariantCulture) + ", has " + city.Stock.ToString(CultureInfo.InvariantCulture));
            city.Stock -= SettlerCost;
            city.SettlerCount++;
            Settlers++;
            SettlersMade++;
            Take(city, LoopAction.Settler);
            return new LoopOutcome(true, LoopAction.Settler, SettlerCost, "a settler joins the unit");
        }

        /// PROVISIONAL cost curve: level L -> L+1 costs InvestCostUnit * L.
        public long InvestCost(int fromLevel) => checked(InvestCostUnit * Math.Max(1, fromLevel));

        /// Total banked across every site. The slice's "score", provisional.
        public long TotalBanked()
        {
            long t = 0;
            for (int i = 0; i < _sites.Count; i++) t = checked(t + _sites[i].Banked);
            return t;
        }

        /// One line that captures everything the loop owns, for turn-by-turn records and replay comparison.
        public string StateKey()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("turn ").Append(Turn.ToString(CultureInfo.InvariantCulture))
              .Append(" advanced ").Append(TurnsAdvanced.ToString(CultureInfo.InvariantCulture))
              .Append(" seconds ").Append(AccruedSeconds.ToString(CultureInfo.InvariantCulture))
              .Append(" produced ").Append(TotalProduced.ToString(CultureInfo.InvariantCulture))
              .Append(" banked ").Append(TotalBanked().ToString(CultureInfo.InvariantCulture))
              .Append(" sites ").Append(_sites.Count.ToString(CultureInfo.InvariantCulture));
            if (Settlers != 0 || CitiesFounded != 0 || SettlersMade != 0) // the first-city slice only: slice 1's keys are unchanged
                sb.Append(" settlers ").Append(Settlers.ToString(CultureInfo.InvariantCulture))
                  .Append(" cities ").Append(CitiesFounded.ToString(CultureInfo.InvariantCulture))
                  .Append(" settlers made ").Append(SettlersMade.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < _sites.Count; i++) sb.Append(" | ").Append(_sites[i].ToString());
            return sb.ToString();
        }

        private LoopOutcome Gate(LoopSite site, LoopAction want)
        {
            if (site == null) return new LoopOutcome(false, want, 0, "no site");
            if (!_byCell.TryGetValue(site.Cell, out var mine) || !ReferenceEquals(mine, site))
                return new LoopOutcome(false, want, 0, "that site is not in this loop");
            if (site.LastActionTurn == Turn)
                return new LoopOutcome(false, want, 0,
                    "one action a turn: already " + site.LastAction.ToString().ToLowerInvariant() + " this turn");
            return new LoopOutcome(true, want, 0, "");
        }

        private void Take(LoopSite site, LoopAction action)
        {
            site.LastActionTurn = Turn;
            site.LastAction = action;
        }
    }
}
