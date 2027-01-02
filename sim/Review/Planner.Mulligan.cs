#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using KrosPlus.Sim.Review;

namespace KrosPlus.Sim
{
    // The match review of the mulligan: every way to replace the three cards, in the same imagined matches.
    public sealed partial class Planner
    {
        // Matches: for all choices, more for those that may be the best, and for the second look at first, each time more and at most. And the turns
        // played on in the two looks.
        const int ALL = 24, BEST = 72, SECOND = 64, UPTO = 256, OPENING = 4, LATER = 8;

        // More is asked for a mark than in a turn: eleven choices marked at 6 points, each played 600 times to the end, cost 4.6 on average where
        // this look said 7.5. Those of 8 and more cost 6.
        const double POOR = 0.08, BAD = 0.14;

        /// <summary>A match as it may begin: the cards dealt to p, the rest of the own deck in an order of chance, and an enemy with a deck that
        /// one of their god may play, who replaces as the bot does. swap: the places of the cards that p replaces. got: what comes for them, and then
        /// the additional card of the second player; null: chance decides.</summary>
        Game Dealt(Recording.Opening o, int p, ulong seed, IReadOnlyList<int> swap, IReadOnlyList<string> got = null)
        {
            var theirs = GuessDeck(new Rng(seed), o.Gods[1 - p], new List<string>());
            var g = p == 0 ? new Game(o.Deck, theirs, seed) : new Game(theirs, o.Deck, seed);
            (g.Log, g.Stats, g.Gods) = (null, null, (string[])o.Gods.Clone());
            var (hand, deck) = (g.Players[p].Hand, g.Players[p].Deck);
            for (int i = 0; i < o.Hand.Count; i++)
            {
                if (hand[i].Name == o.Hand[i]) continue;
                int later = hand.FindIndex(i + 1, c => c.Name == o.Hand[i]), at = later >= 0 ? -1 : deck.FindIndex(c => c.Name == o.Hand[i]);
                if (later >= 0) (hand[i], hand[later]) = (hand[later], hand[i]);
                else if (at >= 0) (hand[i], deck[at]) = (deck[at], hand[i]);
            }
            // The next cards of the deck, its last ones. What goes back into it goes below the additional card.
            void Next(int from, int count)
            {
                for (int i = 0; got != null && i < count && from + i < got.Count; i++)
                {
                    int to = deck.Count - 1 - i, at = to < 0 ? -1 : deck.FindLastIndex(to, c => c.Name == got[from + i]);
                    if (at >= 0) (deck[to], deck[at]) = (deck[at], deck[to]);
                }
            }
            g.Mulligan(1 - p, Mulligan(g, 1 - p));
            Next(0, swap.Count);
            g.Mulligan(p, swap);
            Next(swap.Count, p);
            g.Start();
            return g;
        }

        double Opened(Game g, int p, int turns, double[] seen = null)
        {
            var bots = new Bot[] { new Planner(second) { Book = Book }, new Planner(second) { Book = Book } };
            for (int t = 0; g.Phase == "play" && t < turns; t++)
            {
                if (Stop()) throw new OperationCanceledException();
                TurnOf(g, bots[g.Active]);
            }
            if (seen != null) Count(g, p, seen);
            return Value(g, p);
        }

        // ---- why: what the two choices lead to, counted after four turns each --------------------

        // How much of each matters about as much as the others, which way is good for the player, and how it is said.
        static readonly (double Unit, int Better, string Text)[] leads =
        {
            (1.5, 1, "{0} more life taken from the enemy Dofus"), (1.5, -1, "{0} less life lost from your Dofus"),
            (0.8, 1, "{0} more minions on your side"), (2.5, 1, "{0} more attack on your side"),
            (0.8, -1, "{0} fewer enemy minions"), (2.5, -1, "{0} less enemy attack"), (1.0, 1, "{0} more cards in your hand"),
        };

        static void Count(Game g, int p, double[] to)
        {
            (to[0], to[1], to[6]) = (Lost(g, 1 - p), Lost(g, p), g.Players[p].Hand.Count);
            foreach (var m in g.Minions) { to[m.Owner == p ? 2 : 4]++; to[m.Owner == p ? 3 : 5] += Math.Max(0, g.AttackOf(m)); }
        }

        static string Leads(List<double[]> good, List<double[]> bad)
        {
            var clear = new List<(double Weight, string Text)>();
            for (int i = 0; i < leads.Length; i++)
            {
                var d = good.Zip(bad, (a, b) => a[i] - b[i]).ToList();
                double mean = d.Average(), error = Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (d.Count - 1.0) / d.Count), size = mean * leads[i].Better / leads[i].Unit;
                if (size >= 0.15 && Math.Abs(mean) > 3 * error) clear.Add((size, string.Format(leads[i].Text, Math.Abs(mean).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))));
            }
            return string.Join(" and ", clear.OrderByDescending(c => c.Weight).Take(2).Select(c => c.Text));
        }

        /// <summary>The choices: each set of cards to replace once, and what was done among them. By the places of the cards.</summary>
        internal static List<int[]> Swaps(Recording.Opening o)
        {
            string Names(IEnumerable<int> swap) => string.Join("|", swap.Select(i => o.Hand[i]).OrderBy(n => n, StringComparer.Ordinal));
            var all = new List<int[]> { o.Swapped.ToArray() };
            for (int bits = 0; bits < 1 << o.Hand.Count; bits++)
            {
                var swap = Enumerable.Range(0, o.Hand.Count).Where(i => (bits >> i & 1) == 1).ToArray();
                if (all.All(s => Names(s) != Names(swap))) all.Add(swap);
            }
            return all;
        }

        /// <summary>The mulligan of player p as a moment of the review.</summary>
        internal Moment Review(Recording.Opening o, int p)
        {
            var swaps = Swaps(o);
            const int yours = 0;
            var results = swaps.Select(_ => new List<double>()).ToArray();
            ulong seed = SeedOf(o, p);
            void Play(List<int> choices, int from, int count, int turns = OPENING, List<double[]>[] watch = null)
            {
                int n = choices.Count;
                var ends = new double[n * count];
                var seen = watch == null ? null : Enumerable.Range(0, n * count).Select(_ => new double[leads.Length]).ToArray();
                Share(n * count, i => ends[i] = Opened(Dealt(o, p, seed + (ulong)(from + i / n) * 7919, swaps[choices[i % n]]), p, turns, seen?[i]));
                for (int i = 0; i < ends.Length; i++) { results[choices[i % n]].Add(ends[i]); watch?[i % n].Add(seen[i]); }
            }
            double Mean(int c) => results[c].Average();
            double Error(int a, int b)
            {
                var d = results[a].Zip(results[b], (x, y) => x - y).ToList();
                double m = d.Average();
                return Math.Sqrt(d.Sum(x => (x - m) * (x - m)) / (d.Count - 1.0) / d.Count);
            }

            var every = Enumerable.Range(0, swaps.Count).ToList();
            Play(every, 0, ALL);
            var few = every.Where(c => c != yours).OrderByDescending(Mean).Take(3).Append(yours).ToList();
            Play(few, ALL, BEST);

            var v = new Moment { Seq = o.Seq, End = o.End, Part = 1, Parts = 1 };
            // The choices that were left early saw other matches than the rest: their distance to what was done counts.
            double Win(int c) => Mean(yours) + results[c].Zip(results[yours], (x, y) => x - y).Average();
            double most = few.Max(Mean);
            var options = swaps.Select((s, c) => new Option
            {
                Swap = true, Yours = c == yours, Win = few.Contains(c) ? Mean(c) : Math.Min(most, Win(c)), Plays = s.Select(i => new ToldPlay { Card = Registry.Plain(o.Hand[i]), Id = Registry.IdOf(o.Hand[i]), X = i }).ToList(),
            }).ToList();
            int best = few.Where(c => c != yours).OrderByDescending(Mean).First();
            double loss = Mean(best) - Mean(yours);
            v.Error = loss > 0 ? Error(best, yours) : 0;
            int good = loss > 0 ? best : yours, bad = loss > 0 ? yours : best;
            double least = loss > 0 ? POOR : ALONE;
            if (Math.Abs(loss) >= (loss > 0 ? LOOK : ALONE - 0.02))
            {
                // In new matches: the best of several looks better than it is.
                results[good].Clear(); results[bad].Clear();
                var facts = new[] { new List<double[]>(), new List<double[]>() };
                for (int done = 0; done < UPTO; done += SECOND)
                {
                    Play(new List<int> { good, bad }, 40000 + done, SECOND, LATER, facts);
                    if (Math.Abs(Mean(good) - Mean(bad) - least) > CLEAR * Error(good, bad)) break;
                }
                (v.Checked, v.Gap, v.GapError, v.Error) = (true, Mean(good) - Mean(bad), Error(good, bad), Error(good, bad));
                v.Mark = v.Gap < least || v.Gap <= ERRORS * v.GapError ? "=" : good == yours ? "!" : v.Gap >= BAD ? "??" : "?";
                if (v.Mark != "=")
                {
                    string why = Leads(facts[0], facts[1]);
                    v.Why = why == "" ? "No single thing stands out in the first four turns: many small ones add up."
                        : "On average, after four turns each, " + (good == yours ? "your choice" : "the better choice") + " has " + why + ".";
                }
                double shift = (Mean(good) - options[good].Win + Mean(bad) - options[bad].Win) / 2, top = Math.Max(Mean(good), Mean(bad));
                for (int c = 0; c < options.Count; c++) options[c].Win = c == good || c == bad ? Mean(c) : Math.Max(0, Math.Min(top, options[c].Win + shift));
            }
            v.Yours = options[yours].Win;
            v.Best = options.Max(x => x.Win);
            v.Options = options.OrderByDescending(x => x.Win).ToList();

            // The luck of the cards that came, the additional one of the second player too: with them, against with any.
            if (o.Drawn.Count > 0)
            {
                v.Drawn = string.Join(" and ", o.Drawn.Select(Registry.Plain));
                var more = new double[BEST];
                Share(BEST, k =>
                {
                    ulong world = seed + (ulong)(80000 + k) * 7919;
                    more[k] = Opened(Dealt(o, p, world, swaps[yours], o.Drawn), p, OPENING) - Opened(Dealt(o, p, world, swaps[yours]), p, OPENING);
                });
                v.DrawLuck = more.Average();
            }
            return v;
        }

        // The same mulligan gets the same imagined matches.
        static ulong SeedOf(Recording.Opening o, int p)
        {
            ulong h = 14695981039346656037 + (ulong)p;
            foreach (char c in string.Join("|", o.Hand) + o.Gods[1 - p]) h = (h ^ c) * 1099511628211;
            return h;
        }
    }
}
