#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using KrosPlus.Sim.Review;

namespace KrosPlus.Sim
{
    // The match review: how good was what a player did, against the best ideas of the bot, with only what they could know then?
    public sealed partial class Planner
    {
        /// <summary>A play of the recording. Uid -1: a Seed.</summary>
        public sealed class Did { public int Uid; public bool Reserve; public GameAction Action; public int[] Choices; public ToldPlay Told; }

        public sealed class Verdict
        {
            /// <summary>The best line of each idea, the best first, and what was done.</summary>
            public List<Option> Options;
            public Option Best, Yours;
            /// <summary>Best minus yours, its standard error (0 to 1).</summary>
            public double Loss, Error;
            public string Mark = "";
            /// <summary>The second look: Checked is true when one was needed. Gap: what is praised or preferred minus the other.</summary>
            public bool Checked;
            public double Gap, GapError;
            public string Why = "";
        }

        bool finish;                                     // the turn goes on after the line: the quick bot ends it
        /// <summary>Asked now and then; true ends the review with an OperationCanceledException.</summary>
        public Func<bool> Stop = () => false;
        /// <summary>Runs a job for every number from 0 to n - 1, perhaps on several threads, and returns when all are done.</summary>
        public Action<int, Action<int>> Share = (n, job) => { for (int i = 0; i < n; i++) job(i); };

        /// <summary>The bot of the second look: it thinks a little about every turn. Over 192 decisions of ranked matches, three turns of it
        /// agree with 128 matches played to the end by a stronger bot at 0.94 (correlation), the quick bots' playouts to the end at 0.81.</summary>
        static readonly Policy second = Second();
        static Policy Second()
        {
            var policy = Strong(new Policy());
            (policy.Think, policy.Beam, policy.Lines, policy.Horizon) = (4, 4, 2, 0);
            (policy.Wide, policy.WideWorlds, policy.Ideas) = (16, 2, 0);
            return policy;
        }

        static void TurnOf(Game g, Bot bot)
        {
            int p = g.Active, turn = g.TurnId;
            Runner.TakeTurn(g, bot);
            if (g.Phase == "play" && g.Active == p && g.TurnId == turn) g.Act(GameAction.End);       // it tried what the rules forbid
        }

        void PlayRecorded(Game g, int p, List<Did> plays)
        {
            foreach (var d in plays)
            {
                if (g.Phase != "play" || g.Active != p) break;
                int at = d.Uid < 0 ? -1 : g.Players[p].Hand.FindIndex(c => c.Uid == d.Uid);
                if (d.Uid >= 0 && at < 0) break;
                try
                {
                    g.TargetOptional = true;
                    if (d.Reserve && g.Players[p].Reserve > 0) g.Act(GameAction.Reserve);
                    if (d.Action.Kind == ActionKind.Play) g.Act(d.Uid < 0 ? d.Action : GameAction.Play(at, d.Action.Cell, d.Action.Target, d.Action.Reveal), d.Choices);
                }
                catch (IllegalPlayException) { break; }          // luck went another way than in the match
                finally { g.TargetOptional = false; }
            }
        }

        /// <summary>One guess of all that p could not know, the order of the own deck included.</summary>
        Game World(Game real, int p, int k)
        {
            var g = Imagine(real, p, SeedFor(real, p, k));
            var deck = g.Players[p].Deck;
            var order = deck.OrderBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Uid).ToList();
            g.Rng.Shuffle(order);
            for (int i = 0; i < order.Count; i++) deck[i] = order[i];
            return g;
        }

        // Points of a chance to win. LOOK: what the first look must see for a second one. ERRORS: how many standard errors make a difference clear.
        public const double MISTAKE = 0.06, BLUNDER = 0.10, ALONE = 0.10, SAME = 0.02, ERRORS = 2.5;
        const double LOOK = 0.04, CLEAR = 1.5;
        // The second look: turns after the play, worlds at first, each time more, and at most.
        const int TURNS = 3, LEAST = 48, MORE = 32, MOST = 112;

        public Verdict Review(Game real, int p, List<Did> did, bool last)
        {
            finish = !last;
            var view = World(real, p, 101);
            var yours = new Line { Key = "", Played = did };
            var results = new Dictionary<Line, List<double>>();
            // Every imagined match has a seed of its own and the results are added in a fixed order: the threads change nothing.
            void Play(List<Line> lines, int from, int count, Func<Line, Facts.Seen> watch = null, bool careful = false)
            {
                int n = lines.Count;
                var ends = new double[n * count];
                var worlds = Worlds(count, k => World(real, p, 1000 + from + k));
                var seen = watch == null ? null : Enumerable.Range(0, n * count).Select(i => watch(lines[i % n])).ToArray();
                Share(n * count, i =>
                {
                    if (Stop()) throw new OperationCanceledException();
                    var g = worlds[i / n].Value.Twin();
                    ends[i] = Playout(g, p, lines[i % n], seen?[i], careful);
                    g.Return();
                    seen?[i].End(ends[i]);
                });
                for (int i = 0; i < ends.Length; i++)
                {
                    var l = lines[i % n];
                    if (!results.TryGetValue(l, out var all)) results[l] = all = new List<double>();
                    all.Add(ends[i]);
                    l.Sum += ends[i]; l.N++;
                }
            }
            void Forget(List<Line> lines) { foreach (var l in lines) { l.Sum = 0; l.N = 0; results.Remove(l); } }
            double Error(Line a, Line b)
            {
                var d = results[a].Zip(results[b], (x, y) => x - y).ToList();
                double m = d.Average();
                return Math.Sqrt(d.Sum(x => (x - m) * (x - m)) / (d.Count - 1.0) / d.Count);
            }

            // The search, as in a match.
            var left = Search(view, p);
            horizon = 0; Play(left, 5000, 4);
            left = left.OrderByDescending(l => l.Mean).Take(24).ToList(); Forget(left);
            horizon = Policy.Horizon;
            Play(left, 0, 6); left = left.OrderByDescending(l => l.Mean).Take(10).ToList();
            Play(left, 6, 14); left = left.OrderByDescending(l => l.Mean).ToList();

            // The two best, and the best of some other ideas: lines that play other cards.
            var told = left.ToDictionary(l => l, l => Tell(view, p, l));
            told[yours] = did.Select(d => d.Told).ToList();
            string Cards(Line l) => string.Join("|", told[l].Select(m => m.Card).OrderBy(x => x, StringComparer.Ordinal));
            string Exact(Line l) => string.Join("|", told[l].Select(m => m.Key).OrderBy(x => x, StringComparer.Ordinal));
            var few = left.Take(2).ToList();
            foreach (var idea in left.GroupBy(Cards)) if (few.Count < 5 && !few.Contains(idea.First())) few.Add(idea.First());
            // Done exactly as the bot would: one line, not two.
            var twin = few.FirstOrDefault(l => Exact(l) == Exact(yours));
            if (twin != null) few.Remove(twin);
            Forget(few);

            // All of them in the same fresh worlds, so that luck is alike for all.
            var final = few.Concat(new[] { yours }).ToList();
            Play(final, 20000, 48);
            Line Top() => few.OrderByDescending(l => l.Mean).FirstOrDefault() ?? yours;
            var best = Top();
            // A play is alone when no other idea comes near. To pass is no idea.
            Line Other() => few.Where(l => told[l].Count > 0 && Cards(l) != Cards(yours)).OrderByDescending(l => l.Mean).FirstOrDefault();
            double gap = best.Mean - yours.Mean, doubt = best == yours ? 0 : 2 * Error(best, yours);
            if (Math.Abs(gap) + doubt >= MISTAKE || Other() is Line o && yours.Mean - o.Mean >= ALONE - 0.03) { Play(final, 20048, 48); best = Top(); }

            var v = new Verdict();
            var kept = final.GroupBy(Cards).Select(x => x.OrderByDescending(l => l.Mean).First()).ToList();
            if (!kept.Contains(yours)) kept.Add(yours);
            v.Options = kept.OrderByDescending(l => l.Mean).Select(l => new Option { Plays = told[l], Win = l.Mean, Yours = l == yours }).ToList();
            v.Yours = v.Options.First(x => x.Yours);
            if (best.Mean < yours.Mean && twin != null) best = yours;            // the bot's own idea, and the best one
            v.Best = best == yours ? v.Yours : v.Options.FirstOrDefault(x => x.Plays == told[best]) ?? v.Options[0];
            v.Loss = best.Mean - yours.Mean;
            v.Error = best == yours ? 0 : Error(best, yours);

            // What may deserve a mark gets the second look: better bots, in new worlds, until the answer is clear.
            Line good, bad;
            var other = Other();
            if (v.Loss >= LOOK) (good, bad) = (best, yours);
            else if (-v.Loss >= LOOK) (good, bad) = (yours, best);
            else if (v.Loss <= SAME && did.Count > 0 && other != null && yours.Mean - other.Mean >= ALONE) (good, bad) = (yours, other);
            else return v;
            bool alone = good == yours && bad != best;
            double least = alone ? ALONE : MISTAKE;
            var facts = new Facts(p);
            var two = new List<Line> { good, bad };
            Forget(two);
            horizon = TURNS;
            try
            {
                for (int done = 0; done < MOST;)
                {
                    int more = done == 0 ? LEAST : MORE;
                    Play(two, 40000 + done, more, l => facts.Start(l == good), careful: true);
                    done += more;
                    if (Math.Abs(good.Mean - bad.Mean - least) > CLEAR * Error(good, bad)) break;
                }
            }
            finally { horizon = Policy.Horizon; }
            v.Checked = true;
            v.Gap = good.Mean - bad.Mean;
            v.GapError = Error(good, bad);
            v.Mark = v.Gap < least || v.Gap <= ERRORS * v.GapError ? "=" : good != yours ? v.Gap >= BLUNDER ? "??" : "?" : alone ? "!" : "!!";
            if (v.Mark != "=") v.Why = facts.Why(good != yours ? "The better play" : "Your play", good != yours ? "yours" : "the other");

            // The second look knows better: its chances replace the first ones, and the ideas it did not see move along.
            var foe = good == yours ? bad : good;
            var its = v.Options.FirstOrDefault(x => x.Plays == told[foe]);
            double shift = ((yours.Mean - v.Yours.Win) + (its == null ? 0 : foe.Mean - its.Win)) / (its == null ? 1 : 2);
            foreach (var x in v.Options) x.Win = x == v.Yours ? yours.Mean : x == its ? foe.Mean : Math.Max(0, Math.Min(foe.Mean, x.Win + shift));
            v.Options = v.Options.OrderByDescending(o => o.Win).ToList();
            v.Loss = foe.Mean - yours.Mean;
            v.Error = v.GapError;
            return v;
        }

        /// <summary>A line as moves, with the board as it is by then.</summary>
        List<ToldPlay> Tell(Game view, int p, Line line)
        {
            var moves = new List<ToldPlay>();
            var g = view;
            for (int i = 0; i < line.Picks.Count && g != null && g.Phase == "play" && g.Active == p; i++)
            {
                var pick = line.Picks[i];
                moves.Add(ToldPlay.Of(g, p, pick.Action, pick.UseReserve));
                g = After(g, p, pick, SeedFor(view, p, 500 + i), true);
            }
            return moves;
        }

        // ---- luck --------------------------------------------------------------------------------

        const int WORLDS = 24;

        static double Value(Game g, int p) => g.Phase != "play" ? g.Winner == p ? 1 : g.Winner == Game.DRAW ? 0.5 : 0
            : 1.0 / (1.0 + Math.Exp(Net.BuiltIn.LogOdds(g, g.Active) * (g.Active == p ? -1 : 1)));

        /// <summary>What the card drawn as the turn started is worth, against the average of all that could have come: by the network, over guesses of what is hidden.</summary>
        public double DrawLuck(Game start, int p, int uid)
        {
            int at = start.Players[p].Hand.FindIndex(c => c.Uid == uid);
            if (at < 0 || start.Players[p].Deck.Count == 0) return 0;
            string card = start.Players[p].Hand[at].Name;
            var could = start.Players[p].Deck.Select(c => c.Name).Concat(new[] { card }).GroupBy(x => x).ToList();
            double real = 0, average = 0, total = could.Sum(x => x.Count());
            for (int k = 0; k < WORLDS; k++)
            {
                var world = World(start, p, 7000 + k);
                foreach (var x in could)
                {
                    var g = world.Clone(5);
                    var (hand, deck) = (g.Players[p].Hand, g.Players[p].Deck);
                    if (x.Key != card) { int d = deck.FindIndex(c => c.Name == x.Key); (hand[at], deck[d]) = (deck[d], hand[at]); }
                    double v = Value(g, p) / WORLDS;
                    if (x.Key == card) real += v;
                    average += v * x.Count() / total;
                }
            }
            return real - average;
        }

        /// <summary>What the dice and the cards of one recorded play are worth, against what the same play brings on average.</summary>
        public double PlayLuck(Recording.Noted n, int p)
        {
            if (n.Act == null || n.After == null) return 0;
            double real = 0, average = 0;
            int done = 0;
            for (int k = 0; k < 2 * WORLDS; k++)
            {
                var g = World(n.Before, p, 8000 + k);
                g.LoadedChoices = n.Choices;
                try { n.Act(g); } catch (IllegalPlayException) { continue; }
                g.LoadedChoices = null;
                average += Value(g, p);
                real += n.After.Phase == "play" ? Value(World(n.After, p, 8000 + k), p) : Value(n.After, p);
                done++;
            }
            return done == 0 ? 0 : (real - average) / done;
        }

        /// <summary>What the dice thrown as a turn ended are worth: the same end of turn with them, against with any others. The
        /// card that the next player draws is as unknown in both, so it does not count here.</summary>
        public double EndLuck(Recording.Noted n, int p)
        {
            double luck = 0;
            for (int k = 0; k < 2 * WORLDS; k++)
            {
                double With(bool real)
                {
                    var g = World(n.Before, p, 9000 + k);
                    // a Dofus that the fights showed was what it was in every guess
                    var hidden = g.Dofus[1 - p];
                    foreach (var (row, isReal) in n.Showed)
                    {
                        if (hidden[row].Revealed || hidden[row].Destroyed || hidden[row].Real == isReal) continue;
                        var other = hidden.FirstOrDefault(d => !d.Revealed && !d.Destroyed && d.Real == isReal && !n.Showed.Any(s => hidden[s.Row] == d));
                        if (other != null) (hidden[row].Real, other.Real) = (isReal, !isReal);
                    }
                    if (real) g.LoadedDice = new Queue<int>(n.Thrown);
                    g.LoadedChoices = n.Choices;
                    n.Act(g);
                    g.LoadedDice = null; g.LoadedChoices = null;
                    return Value(g, p);
                }
                luck += With(true) - With(false);
            }
            return luck / (2 * WORLDS);
        }
    }
}
