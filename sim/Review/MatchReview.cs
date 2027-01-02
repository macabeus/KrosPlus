#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using KrosPlus.Sim.Live;

namespace KrosPlus.Sim.Review
{
    using Json = Dictionary<string, object>;

    /// <summary>One play, as a person reads it: the card, where it went and what it was aimed at. Columns and rows are the board's; -1: none.</summary>
    public sealed class ToldPlay
    {
        public string Card, On = "";                     // On: a minion's name, "Dofus", "row" or "cell"
        public int Id, X = -1, Y = -1, AtX = -1, AtY = -1;
        public bool Reserve, OnMine;
        // A spell that takes two: the second minion, or the cell it goes to.
        public string With = "";
        public int ToX = -1, ToY = -1;
        public bool WithMine;

        internal string Key => $"{Card} {X},{Y} {On} {AtX},{AtY} {With} {ToX},{ToY}";

        internal static ToldPlay Of(Game g, int p, GameAction a, bool reserve)
        {
            var name = a.IsSeed ? "Seed" : g.Players[p].Hand[a.Hand].Name;
            var m = new ToldPlay { Card = Registry.Plain(name), Id = a.IsSeed ? 0 : Registry.IdOf(name), Reserve = reserve };
            if (!a.Cell.IsNone) (m.X, m.Y) = (a.Cell.Col, a.Cell.Row);
            var t = a.Target;
            switch (t.Kind)
            {
                case 'm': if (g.MinionByUid(t.A) is Minion on) (m.On, m.OnMine, m.AtX, m.AtY) = (Registry.Plain(on.Card).Replace(" Token", ""), on.Owner == p, on.Col, on.Row); break;
                case 'd': (m.On, m.OnMine, m.AtX, m.AtY) = ("Dofus", t.A == p, Game.DofusCol(t.A), t.B); break;
                case 'r': (m.On, m.AtX, m.AtY) = ("row", -1, t.A); break;
                case 'c': (m.On, m.AtX, m.AtY) = ("cell", t.A, t.B); break;
            }
            return m;
        }

        /// <summary>Adds the second target of the play, on the board before it.</summary>
        internal void And(Game g, int p, Cell to)
        {
            if (to.IsNone) return;
            (ToX, ToY) = (to.Col, to.Row);
            if (g.MinionAt(to) is Minion m) (With, WithMine) = (Registry.Plain(m.Card).Replace(" Token", ""), m.Owner == p);
        }

        /// <summary>The row as its player counts them, 1 to 5 from the far end of the own Dofus: the client turns the board for the second player.</summary>
        public static int Lane(int row, int me) => me == 0 ? Game.ROWS - row : row + 1;

        /// <summary>For example "Comen Goe, row 2" or "Ecaflip Die on the enemy Nox, row 4".</summary>
        public string Text(int me)
        {
            string s = (Reserve ? "Reserve, then " : "") + Card;
            string Place(int x, int y) => "row " + Lane(y, me) + (x == Game.SummonCol(me) || x < 0 ? "" : ", " + Ahead(x, me));
            if (X >= 0) s += ", " + Place(X, Y);
            if (On == "Dofus") s += (OnMine ? " on your" : " on the enemy") + " Dofus, row " + Lane(AtY, me);
            else if (On == "row") s += " on row " + Lane(AtY, me);
            else if (On == "cell") s += (X >= 0 ? "; aims at " : " on ") + Place(AtX, AtY);
            else if (On != "") s += (OnMine ? " on your " : " on the enemy ") + On + ", row " + Lane(AtY, me);
            if (ToY < 0) return s;
            if (With != "") return s + (WithMine ? " and your " : " and the enemy ") + With + ", row " + Lane(ToY, me);
            return s + ", to " + (ToX == Game.DofusCol(0) || ToX == Game.DofusCol(1) ? "row " + Lane(ToY, me) : Place(ToX, ToY));
        }

        static string Ahead(int x, int me)
        {
            int cells = Math.Abs(x - Game.SummonCol(me));
            return cells + (cells == 1 ? " cell ahead" : " cells ahead");
        }

        internal Json ToJson() => new Json
        {
            ["card"] = Card, ["id"] = Id, ["reserve"] = Reserve ? (object)true : null, ["x"] = X < 0 ? null : (object)X, ["y"] = Y < 0 ? null : (object)Y,
            ["on"] = On == "" ? null : On, ["mine"] = OnMine ? (object)true : null, ["atX"] = AtX < 0 ? null : (object)AtX, ["atY"] = AtY < 0 ? null : (object)AtY,
            ["with"] = With == "" ? null : With, ["withMine"] = WithMine ? (object)true : null, ["toX"] = ToX < 0 ? null : (object)ToX, ["toY"] = ToY < 0 ? null : (object)ToY,
        };
        internal static ToldPlay FromJson(JsonItem j) => new ToldPlay
        {
            Card = j.Text("card"), Id = (int)j.Number("id"), Reserve = j.Is("reserve"), X = (int)j.Number("x", -1), Y = (int)j.Number("y", -1),
            On = j.Text("on"), OnMine = j.Is("mine"), AtX = (int)j.Number("atX", -1), AtY = (int)j.Number("atY", -1),
            With = j.Text("with"), WithMine = j.Is("withMine"), ToX = (int)j.Number("toX", -1), ToY = (int)j.Number("toY", -1),
        };
    }

    /// <summary>One way to play it, with the chance to win after it (0 to 1).</summary>
    public sealed class Option
    {
        public List<ToldPlay> Plays;
        public double Win;
        public bool Yours;
        /// <summary>A choice of the mulligan: the plays are the cards that go, X their place in the hand.</summary>
        public bool Swap;
        public string Text(int me) => Swap ? Plays.Count == 0 ? "Keep all" : "Replace " + string.Join(", ", Plays.Select(m => m.Card)) : Plays.Count == 0 ? "End the turn" : string.Join("  >  ", Plays.Select(m => m.Text(me)));
    }

    /// <summary>What the review says of one decision: a turn, or the part of one up to a drawn card, a die or a shown Dofus.</summary>
    public sealed class Moment
    {
        public int Turn, Part, Parts, Seq, End;          // Seq, End: the messages of its first and last play. Turn 0: the mulligan
        public bool Mulligan => Turn == 0;
        /// <summary>?? blunder, ? mistake, !! brilliant, ! great; = when the second look did not confirm the first; empty: nothing to say.</summary>
        public string Mark = "";
        public double Best, Yours, Error;                // the chance to win after the bot's best line and after yours
        public bool Checked;
        public double Gap, GapError;                     // the second look: how much better the better one is
        public string Why = "";
        /// <summary>For a mistake: "missed", the enemy did not profit; "paid", they did; empty: something in between.</summary>
        public string Then = "";
        public List<Option> Options = new List<Option>();
        public string Drawn = "";                        // the card drawn as the turn started, and what it was worth
        public double DrawLuck, PlayLuck;                // PlayLuck: the dice and cards of its last play
        /// <summary>The dice thrown as the enemy's turn before it ended, and as this one did (Comen Goe, Arty Romi...): the cards that threw them, and what they were worth.</summary>
        public string CameBy = "", EndedBy = "";
        public double CameLuck, EndedLuck;
        public bool Bad => Mark == "??" || Mark == "?";
        public bool Good => Mark == "!!" || Mark == "!";
        /// <summary>How much it mattered.</summary>
        public double Size => Bad || Good ? Mark == "!" ? Math.Max(0, Gap) : Math.Min(Math.Abs(Best - Yours), Math.Max(0, Gap)) : 0;
        public Option BestOption => Options.Where(o => !o.Yours).OrderByDescending(o => o.Win).FirstOrDefault();
        public Option YourOption => Options.FirstOrDefault(o => o.Yours);

        internal Json ToJson() => new Json
        {
            ["turn"] = Turn, ["part"] = Part, ["parts"] = Parts, ["seq"] = Seq, ["end"] = End, ["mark"] = Mark, ["best"] = Best, ["yours"] = Yours, ["error"] = Error,
            ["checked"] = Checked, ["gap"] = Gap, ["gapError"] = GapError, ["why"] = Why, ["then"] = Then, ["drawn"] = Drawn, ["drawLuck"] = DrawLuck, ["playLuck"] = PlayLuck,
            ["cameBy"] = CameBy, ["cameLuck"] = CameLuck, ["endedBy"] = EndedBy, ["endedLuck"] = EndedLuck,
            ["options"] = Options.Select(o => (object)new Json { ["win"] = o.Win, ["yours"] = o.Yours, ["swap"] = o.Swap ? (object)true : null, ["plays"] = o.Plays.Select(m => (object)m.ToJson()).ToList() }).ToList(),
        };
        internal static Moment FromJson(JsonItem j) => new Moment
        {
            Turn = (int)j.Number("turn"), Part = (int)j.Number("part"), Parts = (int)j.Number("parts"), Seq = (int)j.Number("seq"), End = (int)j.Number("end"), Mark = j.Text("mark"),
            Best = j.Number("best"), Yours = j.Number("yours"), Error = j.Number("error"), Checked = j.Is("checked"), Gap = j.Number("gap"), GapError = j.Number("gapError"),
            Why = j.Text("why"), Then = j.Text("then"), Drawn = j.Text("drawn"), DrawLuck = j.Number("drawLuck"), PlayLuck = j.Number("playLuck"),
            CameBy = j.Text("cameBy"), CameLuck = j.Number("cameLuck"), EndedBy = j.Text("endedBy"), EndedLuck = j.Number("endedLuck"),
            Options = j.List("options").Select(o => new Option { Win = o.Number("win"), Yours = o.Is("yours"), Swap = o.Is("swap"), Plays = o.List("plays").Select(ToldPlay.FromJson).ToList() }).ToList(),
        };
    }

    /// <summary>
    /// The review of a finished match, from the recorded player's side: their decisions against the bot's best ideas, and
    /// their luck apart. Only what they could know then counts. For finished matches only: during one it would be cheating.
    /// </summary>
    public sealed class MatchReview
    {
        /// <summary>Raised when reviews come out differently: older ones are then made again.</summary>
        public const int Engine = 9;

        public int Me;
        public List<Moment> Moments = new List<Moment>();
        /// <summary>The enemy's dice, summed: above 0 they fell well for the player.</summary>
        public double EnemyDice;
        /// <summary>The same for the end of the enemy's last turn, when no turn of the player came after it.</summary>
        public double LastDice;
        public double TurnEnds => Moments.Sum(m => m.CameLuck + m.EndedLuck) + LastDice;
        public double Draws => Moments.Sum(m => m.DrawLuck);
        public double Plays => Moments.Sum(m => m.PlayLuck);

        /// <summary>The moments to look at first: the ones that mattered most, one of them a good one when there is one. In the order of the match.</summary>
        public List<Moment> First(int count = 3)
        {
            var good = Moments.Where(m => m.Good).OrderByDescending(m => m.Size).ToList();
            var bad = Moments.Where(m => m.Bad).OrderByDescending(m => m.Size).ToList();
            var first = good.Take(1).ToList();
            first.AddRange(bad.Take(count - first.Count));
            first.AddRange(good.Skip(1).Take(count - first.Count));
            return first.OrderBy(m => m.Seq).ToList();
        }

        public string ToJson() => JsonItem.Write(new Json { ["me"] = Me, ["enemyDice"] = EnemyDice, ["lastDice"] = LastDice, ["moments"] = Moments.Select(m => (object)m.ToJson()).ToList() });
        public static MatchReview FromJson(string text)
        {
            var j = JsonItem.Parse(text);
            return new MatchReview { Me = (int)j.Number("me"), EnemyDice = j.Number("enemyDice"), LastDice = j.Number("lastDice"), Moments = j.List("moments").Select(Moment.FromJson).ToList() };
        }
    }

    /// <summary>Reviews one match on threads of its own.</summary>
    public sealed class Reviewer
    {
        readonly Recording.Opening opening;              // null: the recording does not tell the mulligan
        readonly int first;                              // the place of the first decision among the moments: the mulligan comes before it
        readonly List<Recording.Decision> decisions;
        readonly List<Recording.Noted> enemyDice;
        readonly Moment[] done;
        readonly double[] dice;
        readonly Recording.Noted lastEnd;
        readonly int me;
        readonly IReadOnlyList<Deck> book;
        readonly bool? won;
        readonly bool[] taken;
        int finished;
        volatile bool stop;
        volatile Exception error;

        // The jobs: the mulligan, every decision, then its luck, then the enemy's dice. So the marks come first.
        public int Total => first + 2 * decisions.Count + enemyDice.Count;
        public int Finished => finished;
        public Exception Error => error;
        /// <summary>The whole review, once it is complete.</summary>
        public volatile MatchReview Result;

        /// <summary>The recorded messages, the player's number, the cards of their deck (trading card ids), whether they won, and the decks that the
        /// opponent may play (MetDecks).</summary>
        public Reviewer(IEnumerable<(int Seq, int Turn, string Type, string Json)> messages, int me, IEnumerable<int> deck, bool? won, IReadOnlyList<Deck> book = null)
        {
            this.me = me; this.won = won; this.book = book ?? Deck.BuiltIn;
            var recording = new Recording(me) { Keep = true };
            recording.Follow(messages);
            decisions = recording.Decisions;
            enemyDice = recording.EnemyDice;
            lastEnd = recording.LastEnd;
            var names = deck.Select(i => Registry.NameOf(i)).Where(n => n != null).ToList();
            opening = recording.Start;
            if (opening != null) opening.Deck = names;
            if (opening?.Swapped == null || opening.Hand.Count == 0 || opening.Gods.Contains(null) || opening.Hand.GroupBy(n => n).Any(n => names.Count(x => x == n.Key) < n.Count())) opening = null;
            first = opening == null ? 0 : 1;
            done = new Moment[first + decisions.Count];
            dice = new double[enemyDice.Count];
            taken = new bool[Total];
            Plan = decisions.Select(d => (d.Turn, d.Seq, d.End)).ToList();
            if (opening != null) Plan.Insert(0, (0, opening.Seq, opening.End));
            foreach (var d in decisions) { OwnDeck(d.Start, names); foreach (var n in d.Did) { OwnDeck(n.Before, names); if (n.After != null) OwnDeck(n.After, names); } }
            foreach (var n in decisions.SelectMany(d => new[] { d.Came, d.Ended }).Concat(new[] { lastEnd })) if (n != null) OwnDeck(n.Before, names);
            foreach (var n in enemyDice) { OwnDeck(n.Before, names); if (n.After != null) OwnDeck(n.After, names); }
        }

        /// <summary>The player knows their deck: the cards that the recording never showed are what is left of it.</summary>
        void OwnDeck(Game g, List<string> deck)
        {
            var own = g.Players[me];
            var left = deck.ToList();
            foreach (var n in own.Hand.Concat(own.Deck).Where(c => c.Uid <= 91).Select(c => c.Name).Concat(own.Discard).Concat(g.Minions.Where(m => m.Owner == me).Select(m => m.Card))) left.Remove(n);
            int k = 0;
            foreach (var c in own.Deck.Concat(own.Hand)) if (c.Name == Recording.UNKNOWN && left.Count > 0) c.Name = left[k++ % left.Count];
        }

        /// <summary>Starts to work, the first turns first. Progress tells.</summary>
        public void Start(int threads)
        {
            for (int i = 0; i < Math.Max(1, threads); i++)
                new Thread(Work, 4 * 1024 * 1024) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "match review" }.Start();
            if (Total == 0) Finish();
        }

        public void Stop() => stop = true;

        /// <summary>All decisions, judged or not: their turn, first and last message.</summary>
        public readonly List<(int Turn, int Seq, int End)> Plan;
        /// <summary>The message that a replay is at: what comes from there on is judged before what has passed.</summary>
        public volatile int Watching;

        // The next job for a thread, -1 when all are taken.
        int Take()
        {
            lock (taken)
            {
                int i = Enumerable.Range(0, Plan.Count).Where(k => !taken[k]).OrderBy(k => Plan[k].End < Watching ? 1 : 0).DefaultIfEmpty(-1).First();
                if (i < 0) i = Array.FindIndex(taken, Plan.Count, t => !t);
                if (i >= 0) taken[i] = true;
                return i;
            }
        }

        /// <summary>The moments that are ready, in order.</summary>
        public List<Moment> Ready() { lock (done) return done.Where(m => m != null).ToList(); }

        void Work()
        {
            try
            {
                for (int i; !stop;)
                {
                    if (Help()) continue;                // what is begun goes first
                    if ((i = Take()) < 0)
                    {
                        lock (open) { if (finished == Total) return; if (open.Count == 0) Monitor.Wait(open, 50); }
                        continue;
                    }
                    int n = decisions.Count, luck = first + n, other = luck + n;
                    if (i < luck) { var m = i < first ? Bot().Review(opening, me) : Judge(decisions[i - first]); lock (done) { done[i] = m; Monitor.PulseAll(done); } }
                    else if (i < other) LuckOf(decisions[i - luck], first + i - luck);
                    else dice[i - other] = Bot().PlayLuck(enemyDice[i - other], me);
                    if (Interlocked.Increment(ref finished) == Total) Finish();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { error = e; stop = true; }
        }

        Planner Bot() => new Planner(Planner.Strong(new Policy())) { Stop = () => stop, Share = Share, Book = book };

        // One hard decision may be most of the work, so the threads share what is inside a decision too.
        sealed class Batch { public int Count, Next, Done; public Action<int> Job; public Exception Error; }
        readonly List<Batch> open = new List<Batch>();

        void Share(int count, Action<int> job)
        {
            if (count == 0) return;
            var b = new Batch { Count = count, Job = job };
            lock (open) { open.Add(b); Monitor.PulseAll(open); }
            while (Do(b)) { }
            lock (open) while (b.Done < b.Count) Monitor.Wait(open);
            if (b.Error != null) throw b.Error is OperationCanceledException ? b.Error : new InvalidOperationException(b.Error.Message, b.Error);
        }

        // One job of the batch; false when none is left to take.
        bool Do(Batch b)
        {
            int i = Interlocked.Increment(ref b.Next) - 1;
            if (i >= b.Count) return false;
            try { if (b.Error == null) b.Job(i); } catch (Exception e) { b.Error = e; }
            if (i == b.Count - 1) lock (open) open.Remove(b);
            if (Interlocked.Increment(ref b.Done) == b.Count) lock (open) Monitor.PulseAll(open);
            return true;
        }

        bool Help()
        {
            Batch b;
            lock (open) b = open.Count > 0 ? open[0] : null;
            return b != null && Do(b);
        }

        // What was played in a decision, in the bot's terms.
        List<Planner.Did> PlaysOf(Recording.Decision d)
        {
            var plays = new List<Planner.Did>();
            bool reserve = false;
            foreach (var n in d.Did)
            {
                if (n.Card == null) { reserve = true; continue; }
                var g = n.Before.Clone(3);
                int at = n.Uid < 0 ? -1 : g.Players[me].Hand.FindIndex(c => c.Uid == n.Uid);
                if (n.Uid >= 0 && at < 0) throw new InvalidOperationException($"turn {d.Turn}: {n.Card} is not in the hand");
                g.TargetOptional = true;
                var a = n.Uid < 0 ? GameAction.Plant(Target.At(new Cell(n.A.X, n.A.Y))) : LiveMatch.ActionOf(g, me, at, n.A, n.B);
                var told = ToldPlay.Of(g, me, a, reserve);
                if (n.Uid >= 0 && !g.Players[me].Hand[at].Def.IsMinion) told.And(g, me, g.Pointed);
                plays.Add(new Planner.Did { Uid = n.Uid, Card = at < 0 ? null : g.Players[me].Hand[at].Name, Reserve = reserve, Action = a, Choices = n.Choices, Pointed = g.Pointed, Told = told });
                reserve = false;
            }
            return plays;
        }

        Moment Judge(Recording.Decision d)
        {
            var bot = Bot();
            var m = new Moment { Turn = d.Turn, Part = d.Part, Parts = d.Parts, Seq = d.Seq, End = d.End };
            var plays = PlaysOf(d);
            var rest = d.Last ? null : decisions.SkipWhile(x => x != d).Skip(1).TakeWhile(x => x.Turn == d.Turn).SelectMany(PlaysOf).ToList();
            var v = bot.Review(d.Start, me, plays, d.Last, rest);
            (m.Mark, m.Best, m.Yours, m.Error, m.Checked, m.Gap, m.GapError, m.Why, m.Options) = (v.Mark, v.Yours.Win + v.Loss, v.Yours.Win, v.Error, v.Checked, v.Gap, v.GapError, v.Why, v.Options);
            if (d.Drawn >= 0) m.Drawn = Registry.Plain(d.Start.Players[me].Hand.First(c => c.Uid == d.Drawn).Name);
            string By(Recording.Noted n) => n.Throwers.Count == 0 ? "dice" : string.Join(" and ", n.Throwers);
            if (d.Came != null) m.CameBy = By(d.Came);
            if (d.Ended != null) m.EndedBy = By(d.Ended);
            return m;
        }

        void LuckOf(Recording.Decision d, int i)
        {
            var bot = Bot();
            double draw = d.Drawn >= 0 ? bot.DrawLuck(d.Start, me, d.Drawn) : 0;
            double came = d.Came != null ? bot.EndLuck(d.Came, me) : 0, ended = d.Ended != null ? bot.EndLuck(d.Ended, me) : 0;
            var last = d.Did.LastOrDefault();
            double play = last != null && last.News && last.Card != null ? bot.PlayLuck(last, me) : 0;
            Moment m;
            // another thread may still judge it
            while (true) { lock (done) { m = done[i]; if (m != null) break; if (stop) return; Monitor.Wait(done, 50); } }
            (m.DrawLuck, m.CameLuck, m.EndedLuck, m.PlayLuck) = (draw, came, ended, play);
        }

        void Finish()
        {
            var r = new MatchReview { Me = me, Moments = done.ToList(), EnemyDice = dice.Sum(), LastDice = lastEnd == null ? 0 : Bot().EndLuck(lastEnd, me) };
            // Did the enemy profit? The chance at the start of the next turn, before its card, against that before the mistake.
            for (int i = 0; i < r.Moments.Count; i++)
            {
                var m = r.Moments[i];
                if (!m.Bad || m.Mulligan) continue;      // what the next turns bring hides what a mulligan cost
                var later = r.Moments.Skip(i + 1).FirstOrDefault(x => x.Turn > m.Turn);
                double? then = later != null ? later.Best - later.DrawLuck : won is bool w ? w ? 1 : 0 : (double?)null;
                m.Then = then == null ? "" : then >= m.Best - Planner.SAME ? "missed" : then <= m.Yours + Planner.SAME ? "paid" : "";
            }
            Result = r;
        }
    }
}
