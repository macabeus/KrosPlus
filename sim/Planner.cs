#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;

namespace KrosPlus.Sim
{
    /// <summary>
    /// A bot that thinks in whole turns. First it searches sequences of plays, judged like Bot judges one card.
    /// Then it plays the best few forward: the opponent's likely reply, its own next turn and so on, each
    /// time with another guess of what is hidden, and takes the one that ends best on average.
    /// Policy.Think is how many such playouts it may spend per decision; 0 leaves the plain Bot.
    /// </summary>
    public sealed partial class Planner : Bot
    {
        sealed class Line
        {
            public Game State;
            public List<Pick> Picks = new List<Pick>();
            public double Extra, Value;                  // what the hints add; the score if the turn ended here
            public string Key, First = "";               // the plays in words; the first of them
            public string[] Sorted = new string[0];      // and all of them, in the order of the alphabet
            public double Sum;
            public int N;
            public List<Did> Played;                     // the plays of a recording, before Picks (Planner.Review.cs)
            public double Mean => N == 0 ? double.NegativeInfinity : Sum / N;
        }

        /// <summary>The decks it knows of, to guess what the opponent holds.</summary>
        public IReadOnlyList<Deck> Book = Deck.BuiltIn;
        /// <summary>Threads for the playouts. The choice does not depend on it.</summary>
        public int Threads = 1;
        /// <summary>About how long a whole turn may take, 0: as long as it wants. With a limit the same match may go differently.</summary>
        public int TurnMs;
        long spent;                                      // on this turn so far
        long limit;                                      // for this decision; 0: none
        int horizon;
        readonly Queue<(string Print, Pick Pick)> rest = new Queue<(string, Pick)>();   // of the turn it decided on
        /// <summary>Called with the lines compared by playouts: their plays, how they look, how they end (0 to 1).</summary>
        public Action<Game, List<(string Plays, double Look, double Result, int Playouts)>> OnPlan;

        /// <summary>Did the last thinking stop because of TurnMs?</summary>
        public bool CutShort { get; private set; }

        public Planner(Policy policy = null) : base(policy) { }

        /// <summary>The player a policy asks for.</summary>
        public static Bot For(Policy policy) => policy.Think > 0 ? new Planner(policy) : new Bot(policy);

        /// <summary>This policy with the thinking of an offline match.</summary>
        public static Policy Strong(Policy policy)
        {
            policy = policy.Clone();
            (policy.Think, policy.Beam, policy.Lines, policy.Horizon) = (128, 12, 24, 2);
            (policy.JudgedBy, policy.Wide, policy.Reply, policy.Ideas, policy.Sooner) = ("network", 100, 3, 2, 0.02);
            return policy;
        }

        /// <summary>The opponent of an offline match: this policy, thinking as long as a person would wait. In the game's
        /// Mono that is about 1.5 seconds for most turns on an M1 Max; more than two threads gain nothing there, they wait for its garbage collector.</summary>
        public static Planner Opponent(Policy policy)
        {
            return new Planner(Strong(policy)) { Threads = Environment.ProcessorCount > 2 ? 2 : 1, TurnMs = 4000 };
        }

        public override void NewTurn()
        {
            base.NewTurn();
            spent = 0;
            rest.Clear();
        }

        protected override Pick Choose(Game real, int p)
        {
            if (Policy.Think <= 0) return base.Choose(real, p);
            if (rest.Count > 0)
            {
                var (print, next) = rest.Dequeue();
                if (print == Print(real)) return next;      // all went as thought: no need to think again
                rest.Clear();
            }
            CutShort = false;
            var clock = Stopwatch.StartNew();
            limit = TurnMs > 0 ? Math.Max(100, (TurnMs - spent) * 3 / 4) : 0;      // a drawn card or a die may make it think again
            try { return Plan(real, p, clock); } finally { spent += clock.ElapsedMilliseconds; }
        }

        Pick Plan(Game real, int p, Stopwatch clock)
        {
            var g = Imagine(real, p, SeedFor(real, p, 101), lent: OnPlan == null);     // from here on nothing hidden is in reach
            try { return Plan(real, g, p, clock); } finally { g.Return(); }
        }

        Pick Plan(Game real, Game g, int p, Stopwatch clock)
        {
            var lines = Search(g, p);
            if (lines.Count == 0) return null;
            var win = lines.FirstOrDefault(l => l.Value >= WIN / 2);
            if (win != null) return win.Picks.FirstOrDefault();
            if (lines.Count == 1) return lines[0].Picks.FirstOrDefault();
            if (Policy.Wide > 0 && lines.Count > Policy.Lines)
            {
                horizon = 0;
                PlayForward(real, p, lines, 5000, Policy.WideWorlds, clock);
                lines = lines.OrderByDescending(l => l.Mean).Take(Policy.Lines).ToList();
                foreach (var l in lines) (l.Sum, l.N) = (0, 0);
            }
            horizon = Policy.Horizon;
            // Everyone gets some playouts, then the better half goes on with twice as many each.
            var left = lines;
            int done = 0, rounds = (int)Math.Ceiling(Math.Log(lines.Count, 2));
            for (int round = 0; round < rounds && left.Count > 1; round++)
            {
                int each = Math.Max(2, Policy.Think / rounds / left.Count);
                PlayForward(real, p, left, done, each, clock);
                done += each;
                left = left.OrderByDescending(l => l.Mean).Take(Math.Max(1, (left.Count + 1) / 2)).ToList();
                if (CutShort = limit > 0 && clock.ElapsedMilliseconds > limit) break;
            }
            OnPlan?.Invoke(real, lines.OrderByDescending(l => l.Mean).Select(l => (Tell(g, l), l.Value, l.Mean, l.N)).ToList());
            var best = left[0];
            // In a lost match all lines end the same, but for noise: then it plays the one that looks best.
            if (best.Mean < LOST) best = lines.Where(l => l.Mean > best.Mean - ALIKE).OrderByDescending(l => l.Value).First();
            CursesFirst(g, p, best);
            Remember(g, p, best);
            return best.Picks.FirstOrDefault();
        }
        /// <summary>A chance to win below this is a lost match, where results this close say nothing. The network's lowest is 0.02.</summary>
        const double LOST = 0.04, ALIKE = 0.005;

        /// <summary>A Curse as early as the line allows: it may show a Dofus, or win at once, and what follows can then be thought over.</summary>
        void CursesFirst(Game g, int p, Line line)
        {
            // The plays by card and target, as their places in the hand change with the order.
            var plays = new List<(Pick Pick, int Card, bool Curse, string On)>();
            var sim = g;
            for (int i = 0; i < line.Picks.Count; i++)
            {
                var a = line.Picks[i].Action;
                if (sim.Phase != "play" || sim.Active != p) return;
                var card = a.IsSeed ? null : sim.Players[p].Hand[a.Hand];
                plays.Add((line.Picks[i], card?.Uid ?? -1, card != null && card.Def.Tags.Contains("curse"), sim.DescribeTarget(a.Target)));
                if ((sim = After(sim, p, line.Picks[i], SeedFor(g, p, 500 + i), i == 0)) == null) return;
            }
            for (int i = 1; i < plays.Count; i++)
                for (int to = 0; plays[i].Curse && to < i; to++)
                {
                    if (plays[to].Curse) continue;
                    var order = plays.ToList();
                    order.RemoveAt(i);
                    order.Insert(to, plays[i]);
                    if (!(InOrder(g, p, order) is List<Pick> picks)) continue;
                    plays = order.Take(picks.Count).Select((x, k) => (picks[k], x.Card, x.Curse, x.On)).ToList();
                    line.Picks = picks;
                    break;
                }
        }

        /// <summary>These plays in this order; null when one of them is not possible then.</summary>
        List<Pick> InOrder(Game g, int p, List<(Pick Pick, int Card, bool Curse, string On)> order)
        {
            var picks = new List<Pick>();
            var sim = g;
            foreach (var (pick, card, _, on) in order)
            {
                if (sim.Phase != "play" && sim.Winner == p) break;         // or it goes on another way, and is thought over
                if (sim.Phase != "play" || sim.Active != p) return null;
                int at = card < 0 ? -1 : sim.Players[p].Hand.FindIndex(c => c.Uid == card);
                if (card >= 0 && at < 0 || sim.DescribeTarget(pick.Action.Target) != on) return null;
                var a = pick.Action;
                bool reserve = pick.UseReserve && (card < 0 || sim.CostOf(p, sim.Players[p].Hand[at]) > sim.Players[p].Ap);       // earlier it may not need it
                picks.Add(new Pick { UseReserve = reserve, Choices = pick.Choices, Action = card < 0 ? a : GameAction.Play(at, a.Cell, a.Target, a.Reveal) });
                if ((sim = After(sim, p, picks[picks.Count - 1], SeedFor(g, p, 500 + picks.Count - 1), picks.Count == 1)) == null) return null;
            }
            return picks;
        }

        /// <summary>The match after this play. first: g is somebody else's; or else it is what the play before left, and is given back.</summary>
        static Game After(Game g, int p, Pick pick, ulong seed, bool first)
        {
            var next = g.Borrow(seed);
            try
            {
                if (pick.UseReserve) next.Act(GameAction.Reserve);
                next.Act(pick.Action, pick.Choices);
                return next;
            }
            catch (IllegalPlayException) { next.Return(); return null; }
            finally { if (!first) g.Return(); }
        }

        /// <summary>The plays after the first one, each with how the match must look by then.</summary>
        void Remember(Game g, int p, Line line)
        {
            rest.Clear();
            var sim = g;
            for (int i = 0; i < line.Picks.Count; i++)
            {
                sim = After(sim, p, line.Picks[i], SeedFor(g, p, 500 + i), i == 0);        // as in Search: with the same draws and dice
                // After the last play it looks again, now that it knows what it drew: there may be AP left for more.
                if (sim == null || sim.Phase != "play" || sim.Active != p || i + 1 == line.Picks.Count) return;
                rest.Enqueue((Print(sim), line.Picks[i + 1]));
            }
        }

        /// <summary>All that the player to move sees and a play can change: a drawn card, a die that fell
        /// another way or a Dofus that was not as guessed shows here.</summary>
        static string Print(Game g)
        {
            var s = new StringBuilder();
            for (int w = 0; w < 2; w++)
            {
                var pl = g.Players[w];
                s.Append(pl.Ap).Append(' ').Append(pl.Reserve).Append(' ').Append(pl.Seeds).Append(' ').Append(pl.Hand.Count).Append(' ').Append(pl.Deck.Count).Append(' ').Append(pl.Discard.Count);
                if (w == g.Active) foreach (var c in pl.Hand) s.Append(',').Append(c.Name).Append(g.CostOf(w, c));
                for (int r = 0; r < Game.ROWS; r++) s.Append(g.Prisms[w][r] ? '+' : '-').Append(g.Dofus[w][r].Life).Append(g.Dofus[w][r].Destroyed ? g.Dofus[w][r].Real ? 'X' : 'x' : g.Dofus[w][r].Revealed ? 'r' : ' ');
            }
            foreach (var m in g.Minions) s.Append('|').Append(m.Uid).Append(m.Card).Append(m.Owner).Append(m.Cell).Append(' ').Append(g.AttackOf(m)).Append(' ').Append(m.Life).Append(' ').Append(m.Armor).Append(' ').Append(g.MpOf(m)).Append(m.Silenced ? 's' : ' ');
            foreach (var o in g.Objects.Items()) s.Append('|').Append(o.Item1).Append(o.Item2.Name).Append(o.Item2.Owner);
            return s.ToString();
        }

        static string Tell(Game g, Line l) => l.Picks.Count == 0 ? "(end the turn)" : l.Key;

        // ---- the turn --------------------------------------------------------------------------

        /// <summary>The most promising ways to play the rest of the turn, playing nothing included.</summary>
        List<Line> Search(Game g, int p)
        {
            known = Knowledge(g, p, known);
            var root = new Line { State = g, Key = "" };
            root.Value = ScoreState(g, p, false, null, null, 1).Value;
            var all = new List<Line> { root };
            var seen = new Dictionary<string, Line>();
            var beam = new List<Line> { root };
            for (int depth = 0; depth < 10 && beam.Count > 0; depth++)
            {
                var next = new List<(Line From, Scored Play, double Value)>();
                var liked = new List<(Line From, Scored Play, double Value)>();     // by the network, not by the formula
                foreach (var l in beam)
                {
                    var s = Score(l.State, p, Candidates(l.State, p), 0.0);
                    // the best ways to play each card, then the best of all
                    var top = Top(s, 3);
                    for (int i = 0; i < top.Count && i < 3 * Policy.Beam; i++) next.Add((l, top[i], top[i].Gain + l.Extra));
                    if (Policy.Ideas > 0) foreach (var c in s.GroupBy(x => x.Card.Uid).Where(c => c.Count() > 3))
                        foreach (var x in c.OrderByDescending(x => x.Gain).Skip(3).Select(x => (X: x, Z: After(l.State, p, x))).OrderByDescending(x => x.Z).Take(Policy.Ideas))
                            liked.Add((l, x.X, x.X.Gain + l.Extra));
                }
                beam = new List<Line>();
                for (int i = 1; i < next.Count; i++)        // the highest first, equal ones as they came
                {
                    var n = next[i];
                    int at = i;
                    for (; at > 0 && next[at - 1].Value < n.Value; at--) next[at] = next[at - 1];
                    next[at] = n;
                }
                int proposed = next.Count, room = Policy.Beam;
                next.AddRange(liked.OrderByDescending(n => n.Value));
                for (int n = 0; n < next.Count; n++)
                {
                    if (n < proposed && beam.Count >= room) n = proposed;           // the formula's places are taken: on to the network's
                    if (n >= next.Count) break;
                    if (n == proposed) room = beam.Count + Policy.Beam / 2;
                    if (beam.Count >= room) break;
                    var (from, play, value) = next[n];
                    var text = (play.NeedsReserve ? "reserve + " : "") + play.Card.Name + (play.Action.Cell.IsNone ? "" : " " + play.Action.Cell)
                               + (play.Action.Target.IsNone ? "" : " on " + from.State.DescribeTarget(play.Action.Target)) + (play.Choices == null ? "" : " choice " + play.Choices[0]);
                    // the same plays in another order are one line: the order that looks best at its end
                    var sorted = new string[from.Sorted.Length + 1];
                    int place = from.Sorted.Length;
                    for (; place > 0 && string.CompareOrdinal(from.Sorted[place - 1], text) > 0; place--) sorted[place] = from.Sorted[place - 1];
                    sorted[place] = text;
                    Array.Copy(from.Sorted, sorted, place);
                    var set = string.Join("; ", sorted);
                    seen.TryGetValue(set, out var twin);
                    if (twin != null && value <= twin.Value + 1e-9) continue;
                    var state = from.State.Borrow(SeedFor(g, p, 500 + depth));
                    try
                    {
                        if (play.NeedsReserve) state.Act(GameAction.Reserve);
                        state.Known();
                        state.Act(play.Action, play.Choices);
                    }
                    catch (IllegalPlayException) { state.Return(); continue; }
                    var line = new Line { State = state, Key = from.Picks.Count == 0 ? text : from.Key + "; " + text, First = from.Picks.Count == 0 ? text : from.First, Sorted = sorted, Value = value, Extra = value - Raw(state, p) };
                    line.Picks.AddRange(from.Picks);
                    line.Picks.Add(AsPick(play));
                    if (twin != null) { all.Remove(twin); beam.Remove(twin); }
                    seen[set] = line;
                    all.Add(line);
                    if (value >= WIN / 2) return all;
                    if (state.Phase == "play" && state.Active == p) beam.Add(line);
                }
            }
            // The best looking lines, but not all with the same first play.
            var ranked = all.OrderByDescending(l => l.Value).ToList();
            var chosen = ranked.GroupBy(l => l.First).SelectMany(x => x.Take(Policy.Wide > 0 ? 100 : 3)).OrderByDescending(l => l.Value).Take(Math.Max(Policy.Wide, Policy.Lines)).ToList();
            if (!chosen.Contains(root)) chosen.Add(root);
            foreach (var l in all) { if (l != root) l.State.Return(); l.State = null; }        // g is the caller's
            return chosen;
        }

        /// <summary>The best few ways to play each card, all together by their gain.</summary>
        static List<Scored> Top(List<Scored> all, int each)
        {
            var top = new List<Scored>();
            for (int i = 0; i < all.Count; i++)
            {
                int uid = all[i].Card.Uid, from = top.Count;
                bool had = false;
                for (int k = 0; k < i && !had; k++) had = all[k].Card.Uid == uid;
                if (had) continue;
                for (int k = i; k < all.Count; k++)
                {
                    if (all[k].Card.Uid != uid) continue;
                    int at = top.Count;
                    while (at > from && top[at - 1].Gain < all[k].Gain) at--;
                    if (at - from >= each) continue;
                    top.Insert(at, all[k]);
                    if (top.Count - from > each) top.RemoveAt(top.Count - 1);
                }
            }
            for (int i = 1; i < top.Count; i++)
            {
                var s = top[i];
                int at = i;
                for (; at > 0 && top[at - 1].Gain < s.Gain; at--) top[at] = top[at - 1];
                top[at] = s;
            }
            return top;
        }

        double Raw(Game state, int p) => state.Phase == "play" && state.Active != p ? Evaluate(state, p, Policy, known) : ScoreState(state, p, false, null, null, 1).Value;

        // ---- the turns after it ----------------------------------------------------------------

        static readonly Policy quick = new Policy { Depth2 = 0, MaxCells = 3, MaxTargets = 4, Samples = 1 };

        /// <summary>Imagined matches, each made when it is first needed; what is compared in one plays on twins of it.</summary>
        static Lazy<Game>[] Worlds(int n, Func<int, Game> make) => Enumerable.Range(0, n).Select(k => new Lazy<Game>(() => make(k))).ToArray();

        void PlayForward(Game real, int p, List<Line> lines, int start, int each, Stopwatch clock)
        {
            if (Threads <= 1)                                // the same, one world after the other
            {
                for (int k = start; k < start + each; k++)
                {
                    Game world = null;
                    foreach (var l in lines)
                    {
                        if (limit > 0 && k > start && clock.ElapsedMilliseconds > limit) break;
                        world ??= Imagine(real, p, SeedFor(real, p, 1000 + k), lent: true);
                        var g = world.Twin();
                        double r = Playout(g, p, l);
                        g.Return();
                        l.Sum += r; l.N++;
                    }
                    world?.Return();
                }
                return;
            }
            var jobs = (from k in Enumerable.Range(start, each) from l in lines select (Line: l, K: k)).ToList();
            var results = new double?[jobs.Count];
            var worlds = Worlds(each, k => Imagine(real, p, SeedFor(real, p, 1000 + start + k), lent: true));
            void Work(int i)
            {
                if (limit > 0 && clock.ElapsedMilliseconds > limit && jobs[i].K > start) return;
                var g = worlds[jobs[i].K - start].Value.Twin();
                results[i] = Playout(g, p, jobs[i].Line);
                g.Return();
            }
            int next = -1;
            var threads = Enumerable.Range(0, Threads).Select(_ => new Thread(() => { for (int i; (i = Interlocked.Increment(ref next)) < jobs.Count;) Work(i); }, 4 * 1024 * 1024)
                { IsBackground = true, Priority = ThreadPriority.BelowNormal }).ToList();
            foreach (var t in threads) t.Start();
            foreach (var t in threads) t.Join();
            foreach (var w in worlds) if (w.IsValueCreated) w.Value.Return();
            for (int i = 0; i < jobs.Count; i++) if (results[i] is double r) { jobs[i].Line.Sum += r; jobs[i].Line.N++; }
        }

        /// <summary>0 (lost) to 1 (won).</summary>
        double Playout(Game g, int p, Line line, Review.Facts.Seen seen = null, bool careful = false)
        {
            int took = Lost(g, 1 - p), lost = Lost(g, p);
            if (line.Played != null) PlayRecorded(g, p, line.Played);
            foreach (var pick in line.Picks)
            {
                if (g.Phase != "play" || g.Active != p) break;
                try
                {
                    if (pick.UseReserve && g.Players[p].Reserve > 0) g.Act(GameAction.Reserve);
                    g.Act(pick.Action, pick.Choices);
                }
                catch (IllegalPlayException) { break; }          // luck went another way than in the search
            }
            bool network = Policy.JudgedBy == "network";
            Bot[] bots = null;                               // most playouts only end the turn
            if (careful) bots = new Bot[] { new Planner(second) { Book = Book }, new Planner(second) { Book = Book } };
            else if (finish || horizon > 0)
            {
                var mine = quick.Clone();
                mine.Aggression = Policy.Aggression; mine.CursePolicy = Policy.CursePolicy; mine.ComboPatience = Policy.ComboPatience;
                bots = new[] { new Bot(quick), new Bot(quick) };
                bots[p] = new Bot(mine);
                if (network) foreach (var b in bots) b.NetPick = Policy.Reply;
            }
            if (finish && g.Phase == "play" && g.Active == p) { if (careful) TurnOf(g, bots[p]); else bots[p].Imagined(g, p); }
            if (g.Phase == "play" && g.Active == p) g.Act(GameAction.End);
            int turns = 0;
            for (; g.Phase == "play" && turns < horizon; turns++) { seen?.Turn(turns, g); if (careful) TurnOf(g, bots[g.Active]); else bots[g.Active].Imagined(g, g.Active); }
            if (g.Phase != "play") return g.Winner == p ? 1.0 - (careful ? 0 : Policy.Sooner) * turns : g.Winner == Game.DRAW ? 0.5 : 0.0;
            if (network)
            {
                double z = 0.02 + 0.96 / (1.0 + Math.Exp(Net.BuiltIn.LogOdds(g, g.Active) * (g.Active == p ? -1 : 1)));
                double liked = Policy.Push * (Lost(g, 1 - p) - took) - Policy.Guard * (Lost(g, p) - lost) + Policy.Hoard * g.Players[p].Hand.Count;
                return Math.Max(0.01, Math.Min(0.99, z + 4 * z * (1 - z) * liked));
            }
            // both sides' view, so that whose turn it is does not matter much
            double v = (Evaluate(g, p, plain) - Evaluate(g, 1 - p, plain)) / 2;
            return 0.02 + 0.96 / (1.0 + Math.Exp(-v / Policy.Scale));
        }
        static readonly Policy plain = new Policy();
        /// <summary>The life that a side's Dofus are short of.</summary>
        static int Lost(Game g, int p) { int n = 0; foreach (var d in g.Dofus[p]) n += Game.DOFUS_LIFE - Math.Max(0, d.Life); return n; }

        // ---- what is hidden --------------------------------------------------------------------

        /// <summary>
        /// A copy of the match where all that p cannot know is a guess: the other hand and deck are dealt from a
        /// deck of that god which fits the cards seen so far, and the hidden Dofus are dealt again.
        /// </summary>
        Game Imagine(Game g, int p, ulong seed, bool lent = false)
        {
            int o = 1 - p;
            var v = lent ? g.Borrow(seed) : g.Clone(seed);
            var them = v.Players[o];
            List<Card> hand = them.Hand, deck = them.Deck;
            var seen = new List<string>(them.Discard);
            foreach (var m in v.Minions) if (m.Owner == o) seen.Add(m.Card);
            foreach (var c in hand) if (c.Shown) seen.Add(c.Name);
            foreach (var c in deck) if (c.Shown) seen.Add(c.Name);
            var pool = GuessDeck(v.Rng, v.Gods[o], seen);
            v.Rng.Shuffle(pool);
            int i = 0;
            for (int k = 0; k < hand.Count + deck.Count; k++)
            {
                var c = k < hand.Count ? hand[k] : deck[k - hand.Count];
                if (c.Shown) continue;
                c.Name = pool[i++ % pool.Count];
                c.CostSet = null;
            }
            // from a fixed order, the fakes first, so that the true one does not even change the luck of a guess
            var real = new List<bool>(Game.ROWS);
            foreach (var d in v.Dofus[o]) if (!d.Revealed && !d.Destroyed) { if (d.Real) real.Add(true); else real.Insert(0, false); }
            v.Rng.Shuffle(real);
            int at = 0;
            foreach (var d in v.Dofus[o]) if (!d.Revealed && !d.Destroyed) d.Real = real[at++];
            return v;
        }

        /// <summary>The decks that may be behind the cards seen, and what is left of each. One decision asks dozens of times.</summary>
        sealed class Guess
        {
            public string God;
            public List<string> Seen;
            public IReadOnlyList<Deck> Book;
            public List<Deck> Decks;
            public double[] Weights;
            public double Sum;
            public List<string>[] Left;
        }
        volatile Guess guess;                            // never changed but for Left, as several threads may read it

        List<string> GuessDeck(Rng rng, string god, List<string> seen)
        {
            var g = guess;
            if (g == null || g.God != god || g.Book != Book || !Same(g.Seen, seen))
            {
                var decks = Book.Where(d => d.God == god).ToList();
                if (decks.Count == 0) decks = (Book.Count > 0 ? Book : Deck.BuiltIn).ToList();
                var names = seen.Distinct().ToList();
                var weights = decks.Select(d => Math.Pow(2.0, names.Count(d.Has))).ToArray();
                guess = g = new Guess { God = god, Seen = seen, Book = Book, Decks = decks, Weights = weights, Sum = weights.Sum(), Left = new List<string>[decks.Count] };
            }
            double at = rng.Randrange(1 << 20) / (double)(1 << 20) * g.Sum;
            int k = 0;
            while (k < g.Decks.Count - 1 && (at -= g.Weights[k]) >= 0) k++;
            var left = g.Left[k];
            if (left == null)
            {
                left = g.Decks[k].Cards.ToList();
                foreach (var n in seen) left.Remove(n);
                if (left.Count == 0) left = g.Decks[k].Cards.ToList();
                g.Left[k] = left;
            }
            return new List<string>(left);
        }

        static bool Same(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
