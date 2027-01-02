#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>The knobs of the bot. Set one by name with Set, as deck files and `--policy` do.</summary>
    public sealed class Policy
    {
        /// <summary>hold: Curses only to destroy a Dofus this turn. spare: when nothing better uses the AP. asap: first, every turn.</summary>
        public string CursePolicy = "spare";
        /// <summary>1 to 5: how many enemy Dofus rows, the most damaged first, count in full; the others count 45%.</summary>
        public int FocusRows = 2;
        /// <summary>Cards with a Combo hint. none: like any other. partial: never alone, but as soon as two pieces can be
        /// played this turn. full: only when a whole combo can be.</summary>
        public string ComboPatience = "partial";
        /// <summary>The round from which combo pieces may be played alone anyway.</summary>
        public int ComboDeadline = 13;
        /// <summary>The bot wants fewer cards than this after its turn.</summary>
        public int HandCap = 8;
        /// <summary>The weight of damage to enemy Dofus against board and defence. 1.5 races, 0.7 defends.</summary>
        public double Aggression = 1.0;
        /// <summary>smart: when a play gains more than the AP it costs. asap: every turn. never.</summary>
        public string ReservePolicy = "smart";
        /// <summary>How many cells per minion card, and targets per card, the look-ahead tries.</summary>
        public int MaxCells = 5, MaxTargets = 8;
        /// <summary>Look-ahead repetitions for cards whose hint says Random.</summary>
        public int Samples = 3;
        /// <summary>Starting cards that cost more are replaced.</summary>
        public int MulliganMaxCost = 4;
        /// <summary>none, or the deck whose own starting hand it wants (StartingHand).</summary>
        public string StartingHand = "none";
        /// <summary>A play must gain at least this.</summary>
        public double MinGain = 0.3;
        /// <summary>For how many of its best plays the bot also looks at the best card to play right after. 0: about 3 times faster.</summary>
        public int Depth2 = 3;
        /// <summary>How many playouts to spend on a decision (Planner). 0: only the look-ahead above.</summary>
        public int Think = 0;
        /// <summary>Planner: how many sequences of plays go on at each step, and how many are played forward.</summary>
        public int Beam = 6, Lines = 12;
        /// <summary>Planner: how many turns, of both players, a playout goes on.</summary>
        public int Horizon = 4;
        /// <summary>Planner: how fast a better position becomes a sure win; higher is slower.</summary>
        public double Scale = 18;
        /// <summary>Planner: who judges the end of a playout. formula: Evaluate. network: Net.</summary>
        public string JudgedBy = "formula";
        /// <summary>Planner: so many lines first get a quick look, only at where they leave the match, in WideWorlds guesses
        /// of what is hidden; the best Lines of them are played forward. 0: no first look.</summary>
        public int Wide = 0, WideWorlds = 6;
        /// <summary>Planner: in the turns of a playout, the network chooses among so many plays that the formula proposes. 0: the formula alone.</summary>
        public int Reply = 0;
        /// <summary>Planner: while it searches a turn, the network may add so many ways to play each card that the formula passes over.</summary>
        public int Ideas = 0;
        /// <summary>Planner: how much less a win is worth for each turn it takes: the reply it expects may be too kind.</summary>
        public double Sooner = 0.0;
        /// <summary>Planner, network: the style. Where a playout ends, this much is added to the chance to win for each life it took from
        /// the enemy Dofus (Push), took off for each its own lost (Guard), added for each card still in hand (Hoard). It counts in full
        /// in an even match and not at all in a decided one. 0.02 shows and costs next to nothing; negative turns it around.</summary>
        public double Push = 0, Guard = 0, Hoard = 0;

        static readonly Dictionary<string, string[]> choices = new Dictionary<string, string[]>
        {
            ["curse_policy"] = new[] { "hold", "spare", "asap" }, ["combo_patience"] = new[] { "none", "partial", "full" },
            ["reserve_policy"] = new[] { "smart", "asap", "never" }, ["judged_by"] = new[] { "formula", "network" },
        };

        public static IEnumerable<string> Knobs => typeof(Policy).GetFields().Where(f => !f.IsStatic).Select(f => Snake(f.Name));
        static string Snake(string s) => string.Concat(s.Select((c, i) => char.IsUpper(c) ? (i > 0 ? "_" : "") + char.ToLowerInvariant(c) : c.ToString()));

        /// <summary>For example Set("curse_policy", "asap"). Throws ArgumentException on an unknown knob or value.</summary>
        public Policy Set(string knob, string value)
        {
            var f = typeof(Policy).GetFields().FirstOrDefault(x => !x.IsStatic && Snake(x.Name) == knob);
            if (f == null) throw new ArgumentException($"unknown policy knob \"{knob}\" (known: {string.Join(", ", Knobs)})");
            if (choices.TryGetValue(knob, out var ok) && !ok.Contains(value)) throw new ArgumentException($"{knob} must be one of: {string.Join(", ", ok)}");
            if (knob == "starting_hand" && value != "none" && !Sim.StartingHand.Known.ContainsKey(value))
                throw new ArgumentException($"{knob} must be one of: none, {string.Join(", ", Sim.StartingHand.Known.Keys)}");
            try { f.SetValue(this, Convert.ChangeType(value, f.FieldType, System.Globalization.CultureInfo.InvariantCulture)); }
            catch (FormatException) { throw new ArgumentException($"{knob} must be a number, not \"{value}\""); }
            return this;
        }

        public Policy Clone() => (Policy)MemberwiseClone();
        public override string ToString() => string.Join(" ", typeof(Policy).GetFields().Where(f => !f.IsStatic)
            .Select(f => Snake(f.Name) + "=" + Convert.ToString(f.GetValue(this), System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// A heuristic player for any deck. For every card it could play it copies the game, plays the card
    /// on the copy, lets its minions and then the enemy's walk, and scores the position (Evaluate). It
    /// plays the card with the best gain over playing nothing, until nothing gains. The copy has
    /// reshuffled decks and its own dice, so the bot never reads the future; a card's effect needs no
    /// explanation, only what pays off later than the next walk needs a Hint.
    /// </summary>
    public class Bot : IPlayer
    {
        protected const double WIN = 1e6;
        const int ROWS = Game.ROWS;

        /// <summary>A play the bot scored. Gain is over playing nothing.</summary>
        public sealed class Scored
        {
            public double Gain, Total;
            public GameAction Action;
            public bool NeedsReserve;
            public int[] Choices;
            public Card Card;
            public int Cost, ApAfter;
            internal bool Tried;
        }

        public readonly Policy Policy;
        /// <summary>Called with every play scored for a decision, the best first.</summary>
        public Action<Game, List<Scored>> OnDecision;
        /// <summary>In a match it only imagines: the network chooses among so many of its best plays.</summary>
        internal int NetPick;
        List<string> plan = new List<string>();                      // the cards of a combo under way
        protected (bool Destroyed, bool Revealed)[] known;                      // the enemy Dofus of the real game during a decision

        public Bot(Policy policy = null) { Policy = policy ?? new Policy(); }

        // ---- evaluation ----------------------------------------------------------------------

        /// <summary>The n enemy Dofus rows to hit: most damaged, then known real, then an open lane.</summary>
        static List<int> FocusRows(Game g, int p, int n)
        {
            var en = g.Dofus[1 - p];
            int open = 0;                                        // a bit for each row
            foreach (var m in g.Minions) if (m.Owner == p && m.Mp > 0 && g.FirstEnemyAhead(m).Minion == null) open |= 1 << m.Row;
            int Key(int r) => en[r].Life * 8 + (en[r].Revealed ? en[r].Real ? 0 : 6 : 4) + ((open >> r & 1) != 0 ? 0 : 1);
            var rows = new List<int>(ROWS);
            for (int r = 0; r < ROWS; r++)
            {
                if (en[r].Destroyed) continue;
                int at = rows.Count, key = Key(r);
                while (at > 0 && Key(rows[at - 1]) > key) at--;
                rows.Insert(at, r);
            }
            n = Math.Max(1, n);
            if (rows.Count > n) rows.RemoveRange(n, rows.Count - n);
            return rows;
        }

        static double HandValue(CardDef d) =>
            d.Hint.Junk ? -0.8 : d.IsCurse ? 0.5 : 1.2 + 0.25 * Math.Min(d.Cost, 8) + d.Hint.HandValue;

        public static (bool Destroyed, bool Revealed)[] Knowledge(Game g, int p, (bool, bool)[] into = null)
        {
            var known = into ?? new (bool, bool)[ROWS];
            for (int r = 0; r < ROWS; r++) known[r] = (g.Dofus[1 - p][r].Destroyed, g.Dofus[1 - p][r].Revealed);
            return known;
        }

        /// <summary>One point of log-odds in the points of Evaluate, which the hints of the cards are written in.</summary>
        const double POINTS = 18.0;
        [ThreadStatic] static double[] features;

        /// <summary>
        /// How good the position is for p; higher is better. Uses only what p may know. `known`: the
        /// enemy Dofus of the real game when `g` is a look-ahead copy. A hidden Dofus destroyed on the copy
        /// counts by its odds of being real.
        /// </summary>
        public static double Evaluate(Game g, int p, Policy policy, (bool Destroyed, bool Revealed)[] known = null)
        {
            int o = 1 - p;
            var en = g.Dofus[o];
            known ??= Knowledge(g, p);
            // A lost match still tells one board from another. When every play loses, the bot then plays on like a
            // person would, and does not pick any play at all, such as one that helps the enemy.
            if (g.Winner == o) return -WIN + Weigh(g, p, policy, known);
            if (g.Winner == Game.DRAW) return 0.0;
            // A hidden Dofus destroyed on a look-ahead copy counts by its odds of being real.
            int knownReal = 0, hidden = 0, sure = 0, maybe = 0;
            for (int r = 0; r < ROWS; r++)
            {
                bool open = known[r].Revealed || known[r].Destroyed;
                if (open && en[r].Real) knownReal++;
                if (!open) hidden++;
                if (en[r].Destroyed && open && en[r].Real) sure++;
                if (en[r].Destroyed && !open) maybe++;
            }
            if (sure >= 2) return WIN;
            double win = 0.0;
            if (maybe > 0)
            {
                double each = Math.Min(1.0, Math.Max(0.0, (3 - knownReal) / (double)hidden));
                if (sure == 1) win = 1.0 - Math.Pow(1.0 - each, maybe);
                else if (maybe >= 2) win = Math.Min(1.0, each * Math.Min(1.0, Math.Max(0.0, (2 - knownReal) / (double)(hidden - 1))) * (maybe >= 3 ? 2.0 : 1.0));
                if (win >= 1.0) return WIN;
            }
            double points = Weigh(g, p, policy, known);
            if (win == 0) return points;
            double q = win + (1 - win) / (1 + Math.Exp(-points / POINTS));
            return POINTS * Math.Log(q / (1 - q));
        }

        /// <summary>The position by its features alone, whoever won.</summary>
        static double Weigh(Game g, int p, Policy policy, (bool Destroyed, bool Revealed)[] known)
        {
            var f = features ??= new double[Judge.Count];
            Judge.Read(g, p, known, f);
            double v = 0.0;
            for (int i = 0; i < f.Length; i++) if (f[i] != 0) v += f[i] * JudgeWeights.Of[i] * (Judge.Attacking[i] ? policy.Aggression : 1.0);
            return POINTS * v;
        }

        // ---- playing -------------------------------------------------------------------------

        public virtual List<int> Mulligan(Game g, int p)
        {
            var toss = new List<int>();
            var hand = g.Players[p].Hand;
            StartingHand.Known.TryGetValue(Policy.StartingHand, out var wanted);
            for (int i = 0; i < hand.Count; i++)
            {
                if (wanted?.Replaces(hand, i) is bool goes) { if (goes) toss.Add(i); continue; }
                var d = hand[i].Def;
                if (d.Hint.Mulligan != "keep" && (d.Hint.Mulligan == "toss" || d.Cost > Policy.MulliganMaxCost || d.Hint.Junk)) toss.Add(i);
            }
            return toss;
        }

        /// <summary>A whole turn in a match that the bot only imagines, where nothing needs hiding. Runner.TakeTurn plays a real one.</summary>
        internal void Imagined(Game g, int p)
        {
            NewTurn();
            for (int guard = 0; g.Phase == "play" && g.Active == p && guard < 40; guard++)
            {
                var pick = Decide(g, p);
                if (pick == null) break;
                try
                {
                    if (pick.UseReserve) g.Act(GameAction.Reserve);
                    g.Act(pick.Action, pick.Choices);
                }
                catch (IllegalPlayException) { break; }          // as Runner: a play that is refused ends the turn
            }
            if (g.Phase == "play" && g.Active == p) g.Act(GameAction.End);
        }

        public virtual void NewTurn() => plan.Clear();

        static void PlayOut(Game sim, int p)
        {
            bool ended = sim.Active != p;                 // the card ended the turn itself ("Your turn ends")
            if (sim.Phase == "play") sim.EndTurn(false);
            if (!ended && sim.Phase == "play") sim.SimulateWalk(1 - p);
        }

        protected static ulong SeedFor(Game g, int p, int k) => g.Seed * 1000003UL + (ulong)(g.TurnId * 9176L + k * 31 + g.Players[p].Hand.Count);

        protected double? ScoreState(Game g, int p, bool reserve, GameAction? action, int[] choices, int samples)
        {
            double total = 0.0;
            for (int k = 0; k < samples; k++)
            {
                var sim = g.Borrow(SeedFor(g, p, k));
                try
                {
                    if (reserve) sim.Act(GameAction.Reserve);
                    if (action != null) { sim.Known(); sim.Act(action.Value, choices); }
                }
                catch (IllegalPlayException) { sim.Return(); return null; }
                PlayOut(sim, p);
                total += Evaluate(sim, p, Policy, known);
                sim.Return();
            }
            return total / samples;
        }

        protected List<Scored> Score(Game g, int p, List<(GameAction Action, bool NeedsReserve)> plays, double nothing)
        {
            var pl = g.Players[p];
            var scored = new List<Scored>();
            foreach (var (action, need) in plays)
            {
                var card = g.CardOf(p, action);
                var hint = card.Def.Hint;
                for (int ch = 0; ch < Math.Max(1, hint.Choices); ch++)
                {
                    var choices = hint.Choices > 1 ? new[] { ch } : null;
                    double? s = ScoreState(g, p, need, action, choices, hint.Random ? Policy.Samples : 1);
                    if (s == null) continue;
                    int cost = g.CostOf(p, card);
                    scored.Add(new Scored
                    {
                        Gain = s.Value - nothing + HintAdjust(g, p, action, card), Action = action, NeedsReserve = need, Choices = choices,
                        Card = card, Cost = cost, ApAfter = pl.Ap + (need ? pl.Reserve : 0) - cost,
                    });
                    if (s >= WIN / 2) return scored;
                }
            }
            return scored;
        }

        static Scored Best(List<Scored> scored)
        {
            Scored best = null;
            foreach (var s in scored) if (best == null || s.Gain > best.Gain) best = s;
            return best;
        }

        /// <summary>The network's opinion of the match once p played this, or nothing, and ended the turn. Sees everything: only for imagined matches.</summary>
        protected static double After(Game g, int p, Scored play)
        {
            var sim = g.Borrow(SeedFor(g, p, 77));
            try
            {
                if (play != null)
                {
                    if (play.NeedsReserve) sim.Act(GameAction.Reserve);
                    sim.Known();
                    sim.Act(play.Action, play.Choices);
                }
                if (sim.Phase == "play" && sim.Active == p) sim.Act(GameAction.End);
            }
            catch (IllegalPlayException) { sim.Return(); return double.NegativeInfinity; }
            double z = sim.Phase != "play" ? sim.Winner == p ? 100 : sim.Winner == Game.DRAW ? 0 : -100 : Net.BuiltIn.LogOdds(sim, sim.Active) * (sim.Active == p ? 1 : -1);
            sim.Return();
            return z;
        }

        protected static Pick AsPick(Scored s) => new Pick { UseReserve = s.NeedsReserve, Action = s.Action, Choices = s.Choices };

        public Pick Decide(Game g, int p) =>
            Policy.ReservePolicy == "asap" && g.Players[p].Reserve > 0 ? new Pick { Action = GameAction.Reserve } : Choose(g, p);

        protected virtual Pick Choose(Game g, int p)
        {
            var pl = g.Players[p];
            known = Knowledge(g, p, known);
            if (plan.Count > 0)                                   // a combo is under way: next piece, whatever it scores
            {
                string name = plan[0];
                plan.RemoveAt(0);
                var step = BestWayToPlay(g, p, name);
                if (step != null) return step;
                plan.Clear();
            }
            var finish = CurseFinish(g, p);
            if (finish != null) return finish;
            double nothing = ScoreState(g, p, false, null, null, 1).Value;
            var scored = Score(g, p, Candidates(g, p), nothing);
            foreach (var s in scored) if (s.Gain >= WIN / 2) return AsPick(s);
            if (NetPick > 0)
            {
                Scored top = null;
                double best0 = After(g, p, null);
                for (int k = 0; k < NetPick && k < scored.Count; k++)
                {
                    Scored s = null;                              // the next best by gain
                    foreach (var x in scored) if (!x.Tried && (s == null || x.Gain > s.Gain)) s = x;
                    s.Tried = true;
                    double z = After(g, p, s);
                    if (z > best0) { best0 = z; top = s; }
                }
                return top == null ? null : AsPick(top);
            }
            // a play that leaves AP for another good card is worth more than its own gain
            var bestByCard = new List<Scored>();
            foreach (var s in scored)
            {
                int i = bestByCard.FindIndex(x => x.Card.Uid == s.Card.Uid);
                if (i < 0) bestByCard.Add(s);
                else if (s.Gain > bestByCard[i].Gain) bestByCard[i] = s;
            }
            foreach (var s in scored)
            {
                double follow = 0.0;
                int spare = !s.NeedsReserve && Policy.ReservePolicy == "smart" ? pl.Reserve : 0;
                foreach (var t in bestByCard)
                {
                    if (t.Card.Uid == s.Card.Uid || t.Gain <= 0) continue;
                    if (t.Cost <= s.ApAfter) follow = Math.Max(follow, t.Gain);
                    else if (t.Cost <= s.ApAfter + spare) follow = Math.Max(follow, t.Gain - (t.NeedsReserve ? 0 : spare));
                }
                s.Total = s.Gain + 0.8 * follow;
            }
            var ranked = scored;
            if (Policy.Depth2 > 0 && scored.Count > 1)
            {
                // the best few plays, one per card: what is the best card to play right after?
                ranked = scored.OrderByDescending(s => s.Total).ToList();
                var seen = new HashSet<int>();
                foreach (var s in ranked)
                {
                    if (!seen.Add(s.Card.Uid)) continue;
                    if (seen.Count > Policy.Depth2) break;
                    double? next = FollowUp(g, p, s);
                    if (next != null) s.Total = s.Gain + Math.Max(0.0, next.Value);
                }
            }
            Scored best = null;
            foreach (var s in ranked) if (best == null || s.Total > best.Total) best = s;
            OnDecision?.Invoke(g, scored.OrderByDescending(s => s.Total).ToList());
            double total = best?.Total ?? 0.0;
            if (best != null && best.Gain < Policy.MinGain)
            {
                best = Best(scored);
                total = best.Gain;
                if (best.Gain < Policy.MinGain) best = null;
            }
            var combo = BestCombo(g, p, nothing);
            if (combo.Played != null && combo.Gain >= Policy.MinGain && (best == null || combo.Gain > total))
            {
                plan = combo.Played;
                return Choose(g, p);
            }
            return best == null ? null : AsPick(best);
        }

        /// <summary>The Curses in hand can destroy, this turn, the Dofus that wins the match: play them on it.
        /// It must be known real, or real with odds of 1 in 2 or better.</summary>
        Pick CurseFinish(Game g, int p)
        {
            var pl = g.Players[p];
            int o = 1 - p;
            var en = g.Dofus[o];
            int lost = 0;
            foreach (var d in en) if (d.Destroyed && d.Real) lost++;
            if (lost != 1 || g.DofusInvulnerable[o] >= g.TurnId) return null;
            List<int> curses = null;
            for (int i = 0; i < pl.Hand.Count; i++) if (pl.Hand[i].Def.IsCurse) (curses ??= new List<int>()).Add(i);
            if (curses == null) return null;
            int cost = g.CostOf(p, pl.Hand[curses[0]]), budget = pl.Ap + pl.Reserve;
            int shots = cost == 0 ? curses.Count : Math.Min(curses.Count, budget / cost);
            int hidden = en.Count(d => !d.Destroyed && !d.Revealed);
            double oddsHidden = hidden > 0 ? Math.Min(1.0, Math.Max(0.0, (3 - en.Count(d => d.Real && (d.Revealed || d.Destroyed))) / (double)hidden)) : 0.0;
            int row = -1;
            double bestOdds = 0;
            for (int r = 0; r < ROWS; r++)
            {
                if (en[r].Destroyed || en[r].Life > shots) continue;
                double odds = en[r].Revealed ? (en[r].Real ? 1.0 : 0.0) : oddsHidden;
                if (odds < 0.5) continue;
                if (row < 0 || odds > bestOdds || odds == bestOdds && en[r].Life < en[row].Life) { row = r; bestOdds = odds; }
            }
            if (row < 0) return null;
            var action = GameAction.Play(curses[0], default, Target.Dofus(o, row));
            if (!(pl.Ap < cost && cost <= budget) && !g.LegalActions().Contains(action)) return null;
            return new Pick { UseReserve = pl.Ap < cost, Action = action };
        }

        /// <summary>The gain of the best single play after s.</summary>
        double? FollowUp(Game g, int p, Scored s)
        {
            var sim = g.Borrow(SeedFor(g, p, 11));
            try
            {
                if (s.NeedsReserve) sim.Act(GameAction.Reserve);
                sim.Act(s.Action, s.Choices);
            }
            catch (IllegalPlayException) { sim.Return(); return null; }
            if (sim.Phase != "play" || sim.Active != p) { sim.Return(); return 0.0; }
            double nothing = ScoreState(sim, p, false, null, null, 1).Value;
            double gain = Best(Score(sim, p, Candidates(sim, p), nothing))?.Gain ?? 0.0;
            sim.Return();
            return gain;
        }

        // ---- combos --------------------------------------------------------------------------

        /// <summary>The best way to play the card `name` now, even at a loss.</summary>
        Pick BestWayToPlay(Game g, int p, string name)
        {
            var plays = Candidates(g, p, name);
            if (plays.Count == 0) return null;
            var best = Best(Score(g, p, plays, ScoreState(g, p, false, null, null, 1).Value));
            return best == null ? null : AsPick(best);
        }

        bool Late(Game g, int p) => g.Round >= Policy.ComboDeadline || g.Players[p].Hand.Count > Policy.HandCap;

        (double Gain, List<string> Played) BestCombo(Game g, int p, double nothing)
        {
            (double Gain, List<string> Played) best = (0, null);
            bool any = false;
            foreach (var card in g.Players[p].Hand) any |= card.Def.Hint.Combo != null || card.Def.Hint.Sequences != null;
            if (!any) return best;
            var seen = new HashSet<string>();
            foreach (var card in g.Players[p].Hand)
                foreach (var combo in (card.Def.Hint.Combo ?? new string[0][]).Concat(card.Def.Hint.Sequences ?? new string[0][]))
                {
                    if (!seen.Add(string.Join("|", combo))) continue;
                    var sim = g.Clone(SeedFor(g, p, 7));
                    var played = new List<string>();
                    bool complete = true;
                    double hold = 0.0;
                    foreach (var name in combo)
                    {
                        if (!sim.Players[p].Hand.Any(h => h.Name == name))
                        {
                            // a piece on the board counts as done only before the first piece played
                            if (played.Count > 0 || !sim.Allies(p).Any(m => m.Card == name)) complete = false;
                            continue;
                        }
                        var d = Registry.Get(name);
                        var step = EnoughMinions(sim, p, d) ? BestWayToPlay(sim, p, name) : null;
                        if (step == null) { complete = false; continue; }
                        try
                        {
                            if (step.UseReserve) sim.Act(GameAction.Reserve);
                            sim.Act(step.Action, step.Choices);
                        }
                        catch (IllegalPlayException) { complete = false; continue; }
                        played.Add(name);
                        // the Hold of a card that waits for its combo is the price of playing it ALONE
                        hold += (d.Hint.Combo != null ? 0.0 : d.Hint.Hold) - (50 - d.Hint.Order) * 0.03;
                        if (sim.Phase != "play") break;
                    }
                    if (played.Count < 2 || Policy.ComboPatience == "full" && !complete && !Late(g, p)) continue;
                    PlayOut(sim, p);
                    double gain = Evaluate(sim, p, Policy, known) - nothing - hold;
                    if (best.Played == null || gain > best.Gain) best = (gain, played);
                }
            return best;
        }

        // ---- candidates ----------------------------------------------------------------------

        /// <summary>The plays worth a look-ahead. only: every way to play that card, whatever the rules that
        /// hold cards back.</summary>
        protected List<(GameAction, bool)> Candidates(Game g, int p, string only = null)
        {
            var pl = g.Players[p];
            var at0 = desk ??= new Desk();
            var plays = at0.Plays;
            plays.Clear();
            var focus = FocusRows(g, p, Policy.FocusRows);
            var legal = at0.Legal;
            legal.Clear();
            g.LegalActions(Policy.ReservePolicy == "smart" && pl.Reserve > 0, legal);
            var cells = at0.Cells;
            var acts = at0.Few;
            for (int from = 0, to; from < legal.Count && legal[from].Kind == ActionKind.Play; from = to)    // the plays come first, card by card
            {
                for (to = from + 1; to < legal.Count && legal[to].Kind == ActionKind.Play && legal[to].Hand == legal[from].Hand;) to++;
                var card = g.CardOf(p, legal[from]);
                var d = card.Def;
                if (only != null ? card.Name != only : !Allowed(g, p, card)) continue;
                bool need = g.CostOf(p, card) > pl.Ap;
                if (!d.IsMinion)
                {
                    acts.Clear();
                    for (int i = from; i < to; i++) acts.Add(legal[i]);
                    if (only == null && d.Hint.Pointless is Func<Game, int, GameAction, bool> pointless && pl.Hand.Count < Policy.HandCap)
                        for (int i = acts.Count - 1; i >= 0; i--) if (pointless(g, p, acts[i])) acts.RemoveAt(i);
                    foreach (var a in TopTargets(g, p, d, acts, Policy.MaxTargets + 4)) plays.Add((a, need));
                    continue;
                }
                cells.Clear();                                    // the best first
                for (int i = from; i < to; i++)
                {
                    var c = legal[i].Cell;
                    bool had = false;
                    foreach (var x in cells) had |= x.Cell.Equals(c);
                    if (had) continue;
                    double prior = CellPrior(g, p, d, c, focus);
                    int at = cells.Count;
                    while (at > 0 && cells[at - 1].Prior < prior) at--;
                    cells.Insert(at, (c, prior));
                }
                var chosen = at0.Chosen;
                chosen.Clear();
                foreach (var (c, _) in cells)                     // one cell per row first
                {
                    bool had = false;
                    foreach (var x in chosen) had |= x.Row == c.Row;
                    if (chosen.Count < Policy.MaxCells && !had) chosen.Add(c);
                }
                foreach (var (c, _) in cells)
                    if (chosen.Count < Policy.MaxCells && !chosen.Contains(c)) chosen.Add(c);
                foreach (var c in chosen)
                {
                    acts.Clear();
                    for (int i = from; i < to; i++) if (legal[i].Cell.Equals(c)) acts.Add(legal[i]);
                    foreach (var a in TopTargets(g, p, d, acts, Policy.MaxTargets)) plays.Add((a, need));
                }
            }
            return plays;
        }

        /// <summary>The lists of Candidates, used again every time: what it returns is good until the next call.</summary>
        sealed class Desk
        {
            public readonly List<(GameAction, bool)> Plays = new List<(GameAction, bool)>(64);
            public readonly List<GameAction> Legal = new List<GameAction>(128), Few = new List<GameAction>(64);
            public readonly List<(Cell Cell, double Prior)> Cells = new List<(Cell, double)>(32);
            public readonly List<Cell> Chosen = new List<Cell>(8);
        }
        [ThreadStatic] static Desk desk;

        static Aim Resolve(Game g, Target t) => t.Kind == 'm' ? new Aim(g.MinionByUid(t.A)) : new Aim(t);

        static List<GameAction> TopTargets(Game g, int p, CardDef d, List<GameAction> acts, int limit)
        {
            if (acts.Count <= limit) return acts;
            var value = d.Hint.TargetValue;
            if (value == null && d.Puts) return SpreadCells(g, p, d, acts, limit);
            double Prior(GameAction a)
            {
                var t = Resolve(g, a.Target);
                double s = value == null ? 0.0 : value(g, p, t);
                if (t.Minion != null) s += g.AttackOf(t.Minion) + 0.5 * (t.Minion.Life + t.Minion.Armor) + (t.Minion.Owner != p ? 0.2 : 0.0);
                else if (t.Target.Kind == 'd') s += 5 - g.Dofus[t.Target.A][t.Target.B].Life;
                return s;
            }
            var best = new List<GameAction>(limit + 1);           // the first `limit`, the highest first
            var priors = new List<double>(limit + 1);
            foreach (var a in acts)
            {
                double prior = Prior(a);
                int at = best.Count;
                while (at > 0 && priors[at - 1] < prior) at--;
                if (at >= limit) continue;
                best.Insert(at, a);
                priors.Insert(at, prior);
                if (best.Count > limit) { best.RemoveAt(limit); priors.RemoveAt(limit); }
            }
            return best;
        }

        /// <summary>Of the many cells a card may point at, some of every sort: what matters is who will walk over them. First
        /// those that an own minion crosses on its next walk (the nearest to it, and the card's own minion before the others),
        /// then those nobody crosses, those an enemy crosses, and the rest; of each sort one in every row, then more.</summary>
        static List<GameAction> SpreadCells(Game g, int p, CardDef d, List<GameAction> acts, int limit)
        {
            int home = Game.DofusCol(p), dir = p == 0 ? 1 : -1;
            (int Sort, int Far) Of(GameAction a)
            {
                int col = a.Target.A, row = a.Target.B, own = 99, enemy = 99, ownLater = 99;
                if (d.IsMinion && a.Cell.Row == row && (col - a.Cell.Col) * dir is int to && to > 0) { if (to <= d.Mp) return (0, to); ownLater = to; }
                foreach (var m in g.Minions)
                {
                    if (m.Row != row) continue;
                    int step = (col - m.Col) * (m.Owner == p ? dir : -dir), mp = g.MpOf(m);
                    if (step <= 0 || mp == 0) continue;
                    if (m.Owner != p) { if (step <= mp) enemy = Math.Min(enemy, step); }
                    else if (step <= mp) own = Math.Min(own, step);
                    else ownLater = Math.Min(ownLater, step);
                }
                return own < 99 ? (1, own) : ownLater < 99 ? (4, ownLater) : enemy < 99 ? (3, enemy) : (2, Math.Abs(col - home));
            }
            return acts.Select(a => (Act: a, Of: Of(a))).GroupBy(x => (x.Of.Sort, x.Act.Target.B))
                .SelectMany(s => s.OrderBy(x => x.Of.Far).Select((x, i) => (x.Act, x.Of.Sort, Nth: i)))
                .OrderBy(x => x.Nth).ThenBy(x => x.Sort).Take(limit).Select(x => x.Act).ToList();
        }

        /// <summary>A cheap guess of how good a cell is for a new minion: it only ranks the cells.</summary>
        static double CellPrior(Game g, int p, CardDef d, Cell cell, List<int> focus)
        {
            int c = cell.Col, r = cell.Row, o = 1 - p, home = Game.DofusCol(p);
            double s = 0.0;
            if (c == Game.SummonCol(p) && g.Prisms[p][r]) s += Game.PRISM_ROWS[r] == "AP" ? 2.0 : Game.PRISM_ROWS[r] == "Deck" ? 2.2 : 1.6;
            Dofus my = g.Dofus[p][r], en = g.Dofus[o][r];
            bool wall = d.Mp == 0;
            // the nearest enemy minion this cell would stand in front of
            Minion front = null;
            int mine = 0;
            foreach (var m in g.Minions)
            {
                if (m.Row != r) continue;
                if (m.Owner == p) mine++;
                else if (Math.Abs(m.Col - home) > Math.Abs(c - home) && (front == null || Math.Abs(m.Col - home) < Math.Abs(front.Col - home))) front = m;
            }
            if (front != null)
            {
                bool blocked = false;
                foreach (var m in g.Minions) blocked |= m.Row == r && m.Owner == p && Math.Abs(m.Col - home) < Math.Abs(front.Col - home);
                int fa = g.AttackOf(front), fl = front.Life + front.Armor;
                if (!blocked && !my.Destroyed) s += Math.Min(fa * (my.Real ? 1.5 : 0.7), 8.0) * (wall ? 1.0 : 0.8);
                if (d.Life > fa) s += 1.0;
                if (d.Attack >= fl) s += 1.0;
                if (fa >= d.Life && d.Attack < fl) s -= 1.5;      // it would die for nothing
            }
            else if (en.Destroyed) s -= 3.0;
            else if (!wall) s += d.Attack * 0.5 * (focus.Contains(r) ? 1.6 : 1.0) + (5 - en.Life) * 0.3;
            else s -= 1.0;
            s -= 0.6 * mine;
            int forward = Math.Abs(c - Game.SummonCol(p));
            return s + (wall ? forward == 2 ? 0.8 : forward == 1 ? 0.4 : forward == 3 ? 0.0 : -0.2 : 0.3 * forward);
        }

        // ---- hints ---------------------------------------------------------------------------

        static bool EnoughMinions(Game g, int p, CardDef d) =>
            (d.Hint.NeedsAllies == 0 || Count(g, p) >= d.Hint.NeedsAllies) && (d.Hint.NeedsEnemies == 0 || Count(g, 1 - p) >= d.Hint.NeedsEnemies)
            && !(d.Hint.NeedsRoom && g.Players[1 - p].Hand.Count >= Game.HAND_LIMIT);

        static int Count(Game g, int p) { int n = 0; foreach (var m in g.Minions) if (m.Owner == p) n++; return n; }

        /// <summary>May this card be played alone now?</summary>
        bool Allowed(Game g, int p, Card card)
        {
            var d = card.Def;
            if (!EnoughMinions(g, p, d)) return false;
            if (d.IsCurse && Policy.CursePolicy == "hold" && !CurseLethal(g, p, card)) return g.Players[p].Hand.Count >= 10;
            if (d.Hint.Combo == null || Policy.ComboPatience == "none" || Late(g, p)) return true;
            // only as the LAST piece of a combo whose earlier pieces are on the board
            var there = new HashSet<string>(g.Allies(p).Select(m => m.Card));
            return d.Hint.Combo.Any(c => c.Length > 0 && c[c.Length - 1] == card.Name && c.Take(c.Length - 1).All(there.Contains));
        }

        static bool CurseLethal(Game g, int p, Card card)
        {
            var pl = g.Players[p];
            int shots = Math.Min(pl.Hand.Count(c => c.Def.IsCurse), (pl.Ap + pl.Reserve) / Math.Max(1, g.CostOf(p, card)));
            return g.Dofus[1 - p].Any(d => !d.Destroyed && d.Life <= shots);
        }

        double HintAdjust(Game g, int p, GameAction action, Card card)
        {
            var d = card.Def;
            var hint = d.Hint;
            bool curse = d.IsCurse;
            double adj = (50 - hint.Order) * 0.03;
            if (Policy.ComboPatience != "none") adj -= hint.Hold;
            if (curse && Policy.CursePolicy == "asap") adj += 6.0;
            else if (curse && CurseLethal(g, p, card)) adj += 5.0;
            if (!d.IsMinion && !curse && action.Target.Kind == 'm')
            {
                var t = g.MinionByUid(action.Target.A);
                if (t != null && t.Owner != p)
                {
                    // a costly spell on a small minion is a waste
                    double worth = g.AttackOf(t) + 0.5 * (t.Life + t.Armor) + (g.MpOf(t) > 3 ? 1.0 : 0.0);
                    adj -= 0.7 * Math.Max(0.0, g.CostOf(p, card) - worth / 1.4);
                }
            }
            if (hint.Value != null) adj += hint.Value(g, p, action);
            if (hint.TargetValue != null) adj += hint.TargetValue(g, p, Resolve(g, action.Target));
            return adj;
        }
    }
}
