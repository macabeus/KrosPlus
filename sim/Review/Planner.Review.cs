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
        public sealed class Did { public int Uid; public string Card; public bool Reserve; public GameAction Action; public int[] Choices; public Cell Pointed; public ToldPlay Told; }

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
            // as Runner.TakeTurn, on views that are given back
            bool Mine() => g.Phase == "play" && g.Active == p;
            if (Mine()) bot.NewTurn();
            for (int n = 0; n < Runner.PLAYS && Mine(); n++)
            {
                var view = g.SeenBy(p, false, lent: true);
                var pick = bot.Decide(view, p);
                view.Return();
                if (pick == null) break;
                try
                {
                    if (pick.UseReserve) g.Act(GameAction.Reserve);
                    g.Act(pick.Action, pick.Choices);
                }
                catch (IllegalPlayException) { break; }
            }
            if (Mine()) g.Act(GameAction.End);
            if (g.Phase == "play" && g.Active == p && g.TurnId == turn) g.Act(GameAction.End);       // it tried what the rules forbid
        }

        /// <summary>Plays them again, in a match that may hold other cards; how many were possible.</summary>
        int PlayRecorded(Game g, int p, List<Did> plays)
        {
            int done = 0;
            foreach (var d in plays)
            {
                if (g.Phase != "play" || g.Active != p) break;
                int at = d.Uid < 0 ? -1 : g.Players[p].Hand.FindIndex(c => c.Uid == d.Uid);
                // A card made this turn and a minion summoned in it have other numbers here than in the match.
                if (d.Uid >= 0 && at < 0) at = g.Players[p].Hand.FindLastIndex(c => c.Name == d.Card);
                var target = d.Action.Target;
                if (target.Kind == 'm' && g.MinionAt(d.Told.AtX, d.Told.AtY) is Minion there && there.Uid != target.A && Registry.Plain(there.Card).Replace(" Token", "") == d.Told.On && there.Owner == p == d.Told.OnMine) target = there;
                if (d.Uid >= 0 && at < 0) break;
                try
                {
                    g.TargetOptional = true;
                    if (d.Reserve && g.Players[p].Reserve > 0) g.Act(GameAction.Reserve);
                    g.Pointed = d.Pointed;
                    if (d.Action.Kind == ActionKind.Play) g.Act(d.Uid < 0 ? d.Action : GameAction.Play(at, d.Action.Cell, target, d.Action.Reveal), d.Choices);
                    done++;
                }
                catch (IllegalPlayException) { break; }          // luck went another way than in the match
                finally { g.TargetOptional = false; g.Pointed = default; }
            }
            return done;
        }

        /// <summary>One guess of all that p could not know, the order of the own deck included.</summary>
        Game World(Game real, int p, int k) => World(real, p, SeedFor(real, p, k));

        Game World(Game real, int p, ulong seed)
        {
            var g = Imagine(real, p, seed);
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

        /// <summary>did: the plays to judge. last: the turn ended after them; if not, rest is what the player went on with.</summary>
        public Verdict Review(Game real, int p, List<Did> did, bool last, List<Did> rest = null)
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

            // How the turn could go on after a line: the same line with each of the best plans from there.
            List<Line> Plans(Line first)
            {
                var after = view.Clone(SeedFor(view, p, 500));
                if (first.Played != null) PlayRecorded(after, p, first.Played);
                foreach (var pick in first.Picks) if (after.Phase == "play" && after.Active == p && !Made(after, p, pick)) break;
                if (after.Phase != "play" || after.Active != p) return new List<Line>();
                var on = Search(after, p).Where(l => l.Picks.Count > 0).Select(l => new Line { Key = "", Played = first.Played, Picks = first.Picks.Concat(l.Picks).ToList() }).ToList();
                horizon = 0; Play(on, 6000, 4);
                on = on.OrderByDescending(l => l.Mean).Take(6).ToList(); Forget(on);
                horizon = Policy.Horizon;
                return on;
            }
            Line BestPlan(List<Line> plans)
            {
                Forget(plans);
                Play(plans, 7000, 24);
                var plan = plans.OrderByDescending(l => l.Mean).First();
                Forget(plans);
                return plan;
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
            if (!last && did.Count > 0)
            {
                // The turn goes on, and the bot's lines have a plan for all of it. So what was done gets the best plan from there too: a line that begins
                // with the same plays is no better idea, it is such a plan; others are searched on the board after them; and what the player went on with.
                string Begin(List<ToldPlay> plays) => string.Join("|", plays.Take(did.Count).Select(m => m.Key));
                var same = left.Where(l => told[l].Count > did.Count && Begin(told[l]) == Begin(told[yours])).ToList();
                left.RemoveAll(same.Contains);
                var plans = same.Take(2).ToList();
                plans.AddRange(Plans(yours));
                if (rest?.Count > 0) plans.Add(new Line { Key = "", Played = did.Concat(rest).ToList() });
                plans.Add(yours);
                var plan = BestPlan(plans);
                if (plan != yours) { told[plan] = told[yours]; yours = plan; }
            }
            var few = left.Take(2).ToList();
            foreach (var idea in left.GroupBy(Cards)) if (few.Count < 5 && !few.Contains(idea.First())) few.Add(idea.First());
            // Done exactly as the bot would: one line, not two.
            var twin = few.FirstOrDefault(l => Exact(l) == Exact(yours));
            few.RemoveAll(l => Exact(l) == Exact(yours));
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
            if (finish && good == yours)
            {
                // What was done has the best plan for the rest of the turn. Praise it only against another idea that has one too.
                var plan = BestPlan(Plans(bad).Append(bad).ToList());
                if (plan != bad) { told[plan] = told[bad]; bad = plan; }
            }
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

        /// <summary>Makes a play; false: it was not possible, as luck went another way than in the search.</summary>
        static bool Made(Game g, int p, Pick pick)
        {
            try
            {
                if (pick.UseReserve && g.Players[p].Reserve > 0) g.Act(GameAction.Reserve);
                g.Act(pick.Action, pick.Choices);
                return true;
            }
            catch (IllegalPlayException) { return false; }
        }

        /// <summary>A line as moves, with the board as it is by then.</summary>
        List<ToldPlay> Tell(Game view, int p, Line line)
        {
            var moves = new List<ToldPlay>();
            var g = view;
            for (int i = 0; i < line.Picks.Count && g != null && g.Phase == "play" && g.Active == p; i++)
            {
                var pick = line.Picks[i];
                var move = ToldPlay.Of(g, p, pick.Action, pick.UseReserve);
                moves.Add(move);
                var next = After(g, p, pick, SeedFor(view, p, 500 + i), true);
                if (next != null) move.And(g, p, next.Second);
                g = next;
            }
            return moves;
        }

        // ---- luck --------------------------------------------------------------------------------

        // Worlds for a draw or for dice, in how many the far look is taken first and when in doubt, other cards than the drawn one
        // in each of them, and the turns played on for the near and the far look. Measured on 141 draws and plays of ranked matches with 72 worlds
        // each: one in a hundred has a far look that really says something else, and the far look swings 1.5 times as much. So it is only asked for a hint.
        const int WORLDS = 20, FIRST = 6, AGAIN = 32, OTHERS = 2, NEAR = 4, FAR = 8;
        const double DOUBT = 2, SURE = 3, MATTERS = 0.10;  // standard errors; points

        static double Value(Game g, int p) => g.Phase != "play" ? g.Winner == p ? 1 : g.Winner == Game.DRAW ? 0.5 : 0
            : 1.0 / (1.0 + Math.Exp(Net.BuiltIn.LogOdds(g, g.Active) * (g.Active == p ? -1 : 1)));

        /// <summary>The chance to win when the bots of the second look play a few turns from here, and some more. The network alone sees no
        /// plan: a card that wins by an empty deck is only a dear minion to it.</summary>
        (double Near, double Far) PlayOn(Game from, int p, int k, bool far)
        {
            if (from.Phase != "play") { double v = Value(from, p); return (v, v); }          // (no copy: threads may share it)
            var g = from.Borrow((ulong)k + 1);
            var bots = new Bot[] { new Planner(second) { Book = Book }, new Planner(second) { Book = Book } };
            double Go(int turns)
            {
                for (int t = 0; g.Phase == "play" && t < turns; t++)
                {
                    if (Stop()) throw new OperationCanceledException();
                    TurnOf(g, bots[g.Active]);
                }
                return Value(g, p);
            }
            double near = Go(NEAR);
            var looks = (near, far ? Go(FAR - NEAR) : near);
            g.Return();
            return looks;
        }

        /// <summary>The luck over many worlds. For most the near look is best, as the far one swings more; but a plan may pay off only later.
        /// So when the far look seems to say something else, new worlds are asked, and it counts only if it clearly still does.</summary>
        double Luck(Func<int, bool, (double Near, double Far)> one)
        {
            var each = new (double Near, double Far)[WORLDS];
            Share(WORLDS, k => each[k] = one(k, k < FIRST));
            double near = each.Average(x => x.Near);
            var hint = each.Take(FIRST).ToList();
            if (Math.Abs(hint.Average(x => x.Far - x.Near)) < MATTERS || !Differs(hint, DOUBT)) return near;
            each = new (double Near, double Far)[AGAIN];
            Share(AGAIN, k => each[k] = one(1000 + k, true));
            return Differs(each, SURE) ? each.Average(x => x.Far) : each.Average(x => x.Near);
        }

        // Is the far look another one than the near one, by more than so many standard errors?
        static bool Differs(IEnumerable<(double Near, double Far)> each, double errors)
        {
            var more = each.Select(x => x.Far - x.Near).ToList();
            double mean = more.Average();
            return Math.Abs(mean) > errors * Math.Sqrt(more.Sum(x => (x - mean) * (x - mean)) / (more.Count - 1.0) / more.Count);
        }

        /// <summary>What the card drawn as the turn started is worth, against the average of all that could have come.</summary>
        public double DrawLuck(Game start, int p, int uid)
        {
            var one = DrawWorlds(start, p, uid);
            return one == null ? 0 : Luck(one);
        }

        Func<int, bool, (double, double)> DrawWorlds(Game start, int p, int uid)
        {
            int at = start.Players[p].Hand.FindIndex(c => c.Uid == uid);
            if (at < 0 || start.Players[p].Deck.Count == 0) return null;
            string card = start.Players[p].Hand[at].Name;
            // All that could have come, in turn, so that the sample is as even as it can be.
            var could = start.Players[p].Deck.Select(c => c.Name).Append(card).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Rng.Light(SeedFor(start, p, 7000)).Shuffle(could);
            return (k, far) =>
            {
                var world = World(start, p, 7000 + k);
                var real = PlayOn(world, p, k, far);
                var others = (Near: 0.0, Far: 0.0);
                for (int i = 0; i < OTHERS; i++)
                {
                    string other = could[(k * OTHERS + i) % could.Count];
                    if (other == card) { Add(real); continue; }
                    var g = world.Borrow(5);
                    var (hand, deck) = (g.Players[p].Hand, g.Players[p].Deck);
                    int d = deck.FindIndex(c => c.Name == other);
                    (hand[at], deck[d]) = (deck[d], hand[at]);
                    Add(PlayOn(g, p, k, far));
                    g.Return();
                }
                return (real.Near - others.Near, real.Far - others.Far);
                void Add((double Near, double Far) x) => others = (others.Near + x.Near / OTHERS, others.Far + x.Far / OTHERS);
            };
        }

        /// <summary>What the dice and the cards of one recorded play are worth, against what the same play brings on average.</summary>
        public double PlayLuck(Recording.Noted n, int p) => n.Act == null || n.After == null ? 0 : Luck((k, far) => PlayWorld(n, p, k, far));

        (double, double) PlayWorld(Recording.Noted n, int p, int k, bool far)
        {
            // the same guess of what is hidden on both sides
            ulong seed = SeedFor(n.Before, p, 8000 + k);
            var g = World(n.Before, p, seed);
            g.LoadedChoices = n.Choices;
            try { n.Act(g); } catch (IllegalPlayException) { return (0, 0); }
            g.LoadedChoices = null;
            return Apart(PlayOn(n.After.Phase == "play" ? World(n.After, p, seed) : n.After, p, k, far), PlayOn(g, p, k, far));
        }

        /// <summary>What the dice thrown as a turn ended are worth: the same end of turn with them, against with any others. The
        /// card that the next player draws is as unknown in both, so it does not count here.</summary>
        public double EndLuck(Recording.Noted n, int p) => Luck((k, far) => EndWorld(n, p, k, far));

        static (double, double) Apart((double Near, double Far) a, (double Near, double Far) b) => (a.Near - b.Near, a.Far - b.Far);

        (double, double) EndWorld(Recording.Noted n, int p, int k, bool far)
        {
            Game With(bool real)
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
                return g;
            }
            return Apart(PlayOn(With(true), p, k, far), PlayOn(With(false), p, k, far));
        }
    }
}
