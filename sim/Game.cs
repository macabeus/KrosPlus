#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>One line of the match log. "&lt;0>" and "&lt;1>" stand for the players.</summary>
    public struct LogLine
    {
        public string Text;
        public int PrivateTo;                // the only player who reads Text; -1: both
        public string Alt;                   // what the other one reads, or null for nothing
        public string[] Views;               // one text per player, when each has its own
    }

    /// <summary>What a player did in a match, for statistics.</summary>
    public sealed class PlayerStats
    {
        public readonly List<(int Round, string Card, int Cost)> Played = new List<(int, string, int)>();
        public readonly List<(int Round, string Card)> Drawn = new List<(int, string)>();
        public int ApSpent, ApWasted, Overflow, Refused, MinionsKilled, MinionsLost, Prisms, ReserveUsed;
        public readonly Dictionary<string, int> DofusDamage = new Dictionary<string, int>();
        public readonly List<(int Row, bool Real, string By, int Turn)> DofusKills = new List<(int, bool, string, int)>();
    }

    /// <summary>
    /// A match: its state and the rules. Player 0 plays first, summons on column 1 and walks right;
    /// player 1 summons on column 8 and walks left. Everything random comes from Rng: the same decks,
    /// seed and actions give the same match.
    ///
    /// This file is the turn, the actions and the state. Game.Effects.cs is what cards call. The
    /// virtual methods are where a subclass can watch the match (LiveGame tells the real client).
    /// </summary>
    public partial class Game
    {
        public const int ROWS = 5, COLS = 10, DOFUS_LIFE = 5, HAND_LIMIT = 10, MAX_AP = 10;
        public const int SEED_LIMIT = 10;
        /// <summary>A match that reaches this round is stopped: more real Dofus, then more life, wins.</summary>
        public const int MAX_ROUNDS = 60;
        public static readonly string[] PRISM_ROWS = { "AP", "Curse", "Deck", "Curse", "AP" };

        public ulong Seed;
        public Rng Rng;
        public PlayerState[] Players;
        public Crowd Minions;                       // in the order they entered
        public CellMap<Minion> Grid;
        public CellMap<GroundObject> Objects;
        public Dofus[][] Dofus;
        public bool[][] Prisms;
        public int[] DofusInvulnerable;                    // the turn id until which a side's Dofus take no damage
        public int Round;                                  // the turn number the players see
        public int TurnId;                                 // counts player-turns: 1, 2, 3...
        public int Active;
        public string Phase = "mulligan";                  // mulligan, play, over
        public bool[] MulliganDone;
        public int? Winner;                                // 0, 1, or DRAW
        public const int DRAW = -1;
        public string WinReason;
        public (int Value, int Turn)[] DieFloor;           // lowest d6 result, and the turn id it holds for
        public int[] CoinForced;                           // the turn id during which coins fall a player's way
        /// <summary>Per player: (game, player, options, prompt) -> index, or null for the card's default.</summary>
        public Func<Game, int, IReadOnlyList<string>, string, int?>[] Choosers;           // null on a copy
        public bool IsCopy;
        public bool Check;                                 // Act() verifies the invariants after every action
        public List<LogLine> Log;                          // null on a copy
        public List<(string Card, int Owner)> DeathsThisTurn;
        public PlayerStats[] Stats;                        // null on a copy
        /// <summary>The player may leave out the target of a minion that could have one.</summary>
        public bool TargetOptional;

        /// <summary>The results of the next throws, for a match that is played again.</summary>
        public Queue<int> LoadedDice;
        /// <summary>Where the gifts of the next Kwismas Queen land, instead of random cells.</summary>
        public Queue<Cell> LoadedCells;
        public int[] LoadedChoices;
        /// <summary>The second cell that a player pointed at for a spell that takes two.</summary>
        public Cell Pointed;
        /// <summary>The second target of the last play: what the bot would point at. None when chance picks it.</summary>
        public Cell Second;
        protected internal int uid;
        protected int batch, killNo;
        protected bool settling;
        bool endRequested, walking, inAuraKw;
        List<(Minion M, int Amount, Source Source)> pendingHits = new List<(Minion, int, Source)>(), spareHits;
        Queue<int> choiceQueue;                            // null: no choice made in advance
        int[] lostPending;

        /// <summary>The god of each player, or null.</summary>
        public string[] Gods;

        /// <summary>For Clone, which sets every field.</summary>
        protected Game() { }

        public Game(IEnumerable<string> deck0, IEnumerable<string> deck1, ulong seed = 0)
        {
            Seed = seed;
            Rng = new Rng(seed);
            Players = new[] { new PlayerState(), new PlayerState() };
            Minions = new Crowd();
            Grid = new CellMap<Minion>(ordered: false);
            Choosers = new Func<Game, int, IReadOnlyList<string>, string, int?>[2];
            Objects = new CellMap<GroundObject>();
            Dofus = new Dofus[2][];
            Prisms = new[] { new[] { true, true, true, true, true }, new[] { true, true, true, true, true } };
            DofusInvulnerable = new[] { -1, -1 };
            MulliganDone = new bool[2];
            DieFloor = new[] { (0, -1), (0, -1) };
            CoinForced = new[] { -1, -1 };
            Log = new List<LogLine>();
            DeathsThisTurn = new List<(string, int)>();
            Stats = new[] { new PlayerStats(), new PlayerStats() };
            for (int p = 0; p < 2; p++)
            {
                var real = new[] { true, true, true, false, false };
                Rng.Shuffle(real);
                Dofus[p] = real.Select((r, i) => new Dofus(r, i)).ToArray();
            }
            var decks = new[] { deck0, deck1 };
            Gods = decks.Select(d => d.Where(Registry.Known).Select(n => Registry.Get(n).God).FirstOrDefault(x => !string.IsNullOrEmpty(x))).ToArray();
            for (int p = 0; p < 2; p++)
            {
                var cards = decks[p].Select(n => NewCard(n)).ToList();
                Rng.Shuffle(cards);
                Players[p].Deck = cards;
            }
            for (int p = 0; p < 2; p++) for (int i = 0; i < 3; i++) DrawOne(p, true);
        }

        /// <summary>A copy for look-ahead: no log, no statistics, its own dice. The decks are reshuffled
        /// so that a look-ahead cannot read the future.</summary>
        public Game Clone(ulong? seed = null) => CopyTo(new Game(), seed);

        internal void CopyInto(Game g, ulong seed) => CopyTo(g, seed);

        Game CopyTo(Game g, ulong? seed)
        {
            g.Seed = Seed;
            g.Gods = Gods;
            g.Rng = seed == null ? Rng.Split() : Rng.Light(seed.Value);
            g.Players = new[] { Players[0].Clone(g.Rng.Split()), Players[1].Clone(g.Rng.Split()) };
            g.Minions = new Crowd(Minions.Count + 4);
            g.Grid = new CellMap<Minion>(ordered: false);
            foreach (var m in Minions) { var c = m.Clone(); g.Minions.Add(c); g.Grid.Put(c.Cell, c); }
            g.Objects = Objects.Clone();
            g.Dofus = new[] { Copy(Dofus[0]), Copy(Dofus[1]) };
            g.Prisms = new[] { new[] { Prisms[0][0], Prisms[0][1], Prisms[0][2], Prisms[0][3], Prisms[0][4] }, new[] { Prisms[1][0], Prisms[1][1], Prisms[1][2], Prisms[1][3], Prisms[1][4] } };
            g.DofusInvulnerable = new[] { DofusInvulnerable[0], DofusInvulnerable[1] };
            g.MulliganDone = Phase == "mulligan" ? (bool[])MulliganDone.Clone() : MulliganDone;       // over: nobody changes it any more
            g.DieFloor = new[] { DieFloor[0], DieFloor[1] };
            g.CoinForced = new[] { CoinForced[0], CoinForced[1] };
            g.DeathsThisTurn = new List<(string, int)>(DeathsThisTurn);
            CopyRest(g);
            return g;
        }

        void CopyRest(Game g)
        {
            g.Round = Round; g.TurnId = TurnId; g.Active = Active; g.Phase = Phase;
            g.Winner = Winner; g.WinReason = WinReason;
            g.uid = uid; g.killNo = killNo;
            g.IsCopy = true; g.Log = null; g.Stats = null;
            g.TargetOptional = TargetOptional;
        }

        [ThreadStatic] static Stack<Game> returned;
        List<Minion> copies;                               // of a borrowed copy: its minions, for the next one; or else null
        int usedCopies;
        bool lent;
        /// <summary>A Clone for a moment: Return it when done, and nothing of it may be kept. A look-ahead makes thousands, and in the
        /// game's Mono every new object waits for one lock that all threads share, so what the last one left is filled again.</summary>
        internal Game Borrow(ulong seed) => Lend(seed, false);
        /// <summary>The same for a copy that is to go on exactly as this one would, with the same dice and decks. This one must be a copy that nobody plays on.</summary>
        internal Game Twin() => Lend(Seed, true);

        Game Lend(ulong seed, bool twin)
        {
            var old = returned?.Count > 0 ? returned.Pop() : null;
            var g = old ?? new Game();
            if (old != null) g.Forget();
            g.lent = true;
            g.Seed = Seed; g.Gods = Gods;
            g.Rng = twin ? Rng.Twin(old?.Rng) : Rng.Light(seed, old?.Rng);
            g.pendingHits = old?.pendingHits ?? g.pendingHits;
            g.pendingHits.Clear();
            g.spareHits = old?.spareHits;
            g.spareHits?.Clear();
            if (old?.batchEnd != null) (g.batchEnd = old.batchEnd).Of = g;
            g.Players = old?.Players ?? new PlayerState[2];
            for (int p = 0; p < 2; p++) g.Players[p] = Players[p].Borrow(old?.Players[p], g.Rng, twin);
            g.Grid = old?.Grid ?? new CellMap<Minion>(ordered: false);
            g.Objects = old?.Objects ?? new CellMap<GroundObject>();
            g.Objects.Fill(Objects);
            g.Grid.Clear();
            g.Minions = old?.Minions ?? new Crowd(Minions.Count + 4);
            g.Minions.Clear();
            g.copies = old?.copies ?? new List<Minion>();
            for (int i = 0; i < Minions.Count; i++)
            {
                Minion m;
                if (i < g.copies.Count) m = g.copies[i].Fill(Minions[i]); else g.copies.Add(m = Minions[i].Clone());
                g.Minions.Add(m);
                g.Grid.Put(m.Cell, m);
            }
            g.usedCopies = Minions.Count;
            if (old == null) g.Dofus = new[] { Copy(Dofus[0]), Copy(Dofus[1]) };
            else
            {
                g.Dofus = old.Dofus;
                for (int p = 0; p < 2; p++) for (int r = 0; r < ROWS; r++) g.Dofus[p][r].Fill(Dofus[p][r]);
            }
            g.Prisms = old?.Prisms ?? new[] { new bool[ROWS], new bool[ROWS] };
            for (int p = 0; p < 2; p++) for (int r = 0; r < ROWS; r++) g.Prisms[p][r] = Prisms[p][r];
            g.DofusInvulnerable = old?.DofusInvulnerable ?? new int[2];
            g.DieFloor = old?.DieFloor ?? new (int, int)[2];
            g.CoinForced = old?.CoinForced ?? new int[2];
            for (int p = 0; p < 2; p++) (g.DofusInvulnerable[p], g.DieFloor[p], g.CoinForced[p]) = (DofusInvulnerable[p], DieFloor[p], CoinForced[p]);
            g.DeathsThisTurn = old?.DeathsThisTurn ?? new List<(string, int)>();
            g.DeathsThisTurn.Clear();
            g.DeathsThisTurn.AddRange(DeathsThisTurn);
            g.MulliganDone = Phase == "mulligan" ? (bool[])MulliganDone.Clone() : MulliganDone;
            CopyRest(g);
            return g;
        }

        /// <summary>The next play is one of LegalActions: no need to check it again.</summary>
        internal void Known() => known = true;
        bool known;

        internal void Return() { if (lent) (returned ??= new Stack<Game>()).Push(this); lent = false; }

        /// <summary>Nothing that was under way in a returned copy stays: every field that Lend does not fill (SimPoolTests sees to it).</summary>
        void Forget()
        {
            Choosers = null; Check = false; LoadedDice = null; LoadedCells = null; LoadedChoices = null; Pointed = default; Second = default; choiceQueue = null; lostPending = null;
            batch = together = 0;
            settling = endRequested = walking = inAuraKw = known = charging = Fighting = joining = dropping = false;
            walker = charged = null; after = null; resolving = null; leaving = null; waiting = default; lifted = default; manner = null; bequest = null; merged = null;
            counted?.Clear();
            fallen = none;
        }

        static Dofus[] Copy(Dofus[] side)
        {
            var copy = new Dofus[side.Length];
            for (int i = 0; i < copy.Length; i++) copy[i] = side[i].Clone();
            return copy;
        }

        // ---- small helpers -------------------------------------------------------------------

        public static int Opponent(int p) => 1 - p;
        /// <summary>+1 for player 0 (walks right), -1 for player 1.</summary>
        public static int Direction(int p) => p == 0 ? 1 : -1;
        public static int SummonCol(int p) => p == 0 ? 1 : 8;
        /// <summary>The column of player p's own Dofus.</summary>
        public static int DofusCol(int p) => p == 0 ? 0 : 9;

        public bool Over => Phase == "over";
        /// <summary>False on a copy: test it before building a log line.</summary>
        public bool Logging => Log != null;

        public void Ev(string text) => Log?.Add(new LogLine { Text = text, PrivateTo = -1 });
        /// <summary>A line for one player; the other reads `alt`, or nothing.</summary>
        public void EvTo(int player, string text, string alt = null) => Log?.Add(new LogLine { Text = text, PrivateTo = player, Alt = alt });

        protected internal virtual Card NewCard(string name, int? costSet = null) => copies == null ? new Card(name, ++uid, costSet) : Players[0].Fresh(name, ++uid, costSet);

        public CardDef Def(string name) => Registry.Get(name);

        /// <summary>The effect of a minion, or null: a silenced minion has none.</summary>
        protected static T Of<T>(Minion m, T effect) where T : class => m.Silenced ? null : effect;

        /// <summary>Wraps every effect of a minion in play: `using (Acting(me)) effect(...)`.</summary>
        protected virtual IDisposable Acting(Minion m) { SpellToPile(); return null; }
        /// <summary>Wraps what answers something that happened to m: a hit, a healing, or that it came.</summary>
        protected virtual IDisposable Answering(Minion m, Happened what) => null;
        protected enum Happened { Hit, Healed, Came }
        /// <summary>What a spell does because of its hit on m.</summary>
        public virtual IDisposable AfterHit(Minion m) => Answering(m, Happened.Hit);
        /// <summary>Wraps what answers the damage to a Dofus.</summary>
        /// <summary>What the fall of a Dofus sets off comes under it, for the client.</summary>
        public virtual IDisposable AnsweringDofus(int owner, int row, Minion by = null) => null;
        /// <summary>Several minions die together inside.</summary>
        protected virtual IDisposable Mourning(List<Minion> dead) => null;
        /// <summary>Wraps what answers the loss of a card of p.</summary>
        protected virtual IDisposable Losing(int p) => null;
        /// <summary>Several minions come at once inside.</summary>
        protected virtual IDisposable Massing() => null;
        /// <summary>A hit on `struck` is taken by its bodyguard inside.</summary>
        public virtual IDisposable Guarding(Minion struck, Minion by) => null;
        /// <summary>The armor that m has "as long as" something holds has just changed.</summary>
        protected virtual void Stood(Minion m) { }
        /// <summary>Wraps what a player gets for showing a Dofus.</summary>
        protected virtual IDisposable Shown(int owner, int row) => null;
        /// <summary>The card being played is paid and no longer in the hand.</summary>
        protected virtual void Paid(int p) { }

        /// <summary>Has a keyword (never when silenced), of its own or from an aura.</summary>
        public bool HasKw(Minion m, string kw) => !m.Silenced && m.Carries(kw) || AuraKw(m, kw);          // what others lend outlasts a silence (recorded: Toothy Arachnee)

        bool AuraKw(Minion m, string kw)
        {
            if (!Minions.May(CardDef.Has.Aura) && m.Def.SelfAura == null) return false;
            if (inAuraKw) return false;          // an aura that reads keywords does not see aura keywords
            inAuraKw = true;
            try
            {
                foreach (var s in Minions)
                    if (s.Def.Aura != null && s != m && !s.Silenced && s.Def.Aura(this, s, m) is Bonus b && b.Gives(kw)) return true;
                return !m.Silenced && m.Def.SelfAura != null && m.Def.SelfAura(this, m) is Bonus own && own.Gives(kw);
            }
            finally { inAuraKw = false; }
        }

        /// <summary>The minion's card carries a family tag; silence does not remove a family.</summary>
        public bool HasTag(Minion m, string tag) => (m.Joined ?? m.Def.Tags).Contains(tag);

        /// <summary>Of the same family.</summary>
        static bool Related(Minion m, CardDef d) => (m.Joined ?? m.Def.Tags).Overlaps(d.Tags);

        /// <summary>Some minion in play, of either side or of `owner`, carries this keyword: for what one minion changes for everybody.</summary>
        public bool InPlay(string kw, int? owner = null)
        {
            for (int i = 0; i < Minions.Count; i++) if (Minions[i] is var m && m.Carries(kw) && !m.Silenced && m.Alive && (owner == null || m.Owner == owner)) return true;
            return false;
        }

        public Minion MinionByUid(int id)
        {
            for (int i = 0; i < Minions.Count; i++) if (Minions[i].Uid == id) return Minions[i];
            return null;
        }

        public Minion MinionAt(int col, int row) => Grid[col, row];
        public Minion MinionAt(Cell c) => Grid[c];
        public List<Minion> Allies(int p) => Of(p, true);
        public List<Minion> Enemies(int p) => Of(p, false);

        List<Minion> Of(int p, bool own)
        {
            var found = new List<Minion>(Minions.Count);
            foreach (var m in Minions) if (m.Owner == p == own) found.Add(m);
            return InOrder(found);
        }

        /// <summary>The minions as they are now, to go through while they come and go.</summary>
        Snapshot Each() => new Snapshot(Minions);

        struct Snapshot : IDisposable
        {
            [ThreadStatic] static Stack<Minion[]> spare;             // look-aheads do this all the time: the arrays are used again
            readonly Minion[] all;
            readonly int count;
            int at;
            public Snapshot(List<Minion> minions)
            {
                spare ??= new Stack<Minion[]>();
                count = minions.Count;
                all = spare.Count > 0 && count <= 64 ? spare.Pop() : new Minion[Math.Max(64, count)];
                minions.CopyTo(all);
                at = -1;
            }
            public Snapshot GetEnumerator() => this;
            public Minion Current => all[at];
            public bool MoveNext() => ++at < count;
            public void Dispose() { for (int i = 0; i < count; i++) all[i] = null; spare.Push(all); }
        }

        /// <summary>The order in which an effect reaches several minions, of either side: from the far column of the
        /// player who makes it (the active one by default) back to their own Dofus. Seen in every recorded effect on many minions (326 damages, moves, gains).</summary>
        public List<Minion> Front(IEnumerable<Minion> minions, int? player = null) => InOrder(minions.ToList(), player);

        List<Minion> InOrder(List<Minion> found, int? player = null)
        {
            int d = Direction(player ?? Active);
            for (int i = 1; i < found.Count; i++)
            {
                var m = found[i];
                int at = (m.Col * 8 + m.Row) * d, j = i - 1;
                for (; j >= 0 && (found[j].Col * 8 + found[j].Row) * d < at; j--) found[j + 1] = found[j];
                found[j + 1] = m;
            }
            return found;
        }
        public List<Minion> RowMinions(int row)
        {
            var found = new List<Minion>();
            foreach (var m in Minions)
            {
                if (m.Row != row) continue;
                int at = found.Count;
                while (at > 0 && found[at - 1].Col > m.Col) at--;
                found.Insert(at, m);
            }
            return found;
        }
        /// <summary>All minions: those of p first, each side from the top row down, from left to right.</summary>
        List<Minion> ByRow(int p)
        {
            var found = new List<Minion>(Minions.Count);
            int Key(Minion m) => (m.Owner != p ? 1000 : 0) + m.Row * 20 + m.Col;
            foreach (var m in Minions)
            {
                int at = found.Count;
                while (at > 0 && Key(found[at - 1]) > Key(m)) at--;
                found.Insert(at, m);
            }
            return found;
        }
        public int CountTag(int p, string tag) => Minions.Count(m => m.Owner == p && HasTag(m, tag));

        /// <summary>1 + the number of fake Dofus of the opponent that are destroyed.</summary>
        public int ZoneWidth(int p)
        {
            int n = 1;
            foreach (var d in Dofus[1 - p]) if (d.Destroyed && !d.Real) n++;
            return n;
        }

        /// <summary>The columns where player p summons.</summary>
        public IReadOnlyList<int> ZoneCols(int p) => zones[p][Math.Min(ZoneWidth(p), 8)];

        /// <summary>The columns of player p's half, and of the summoning zone when it is wider.</summary>
        public IReadOnlyList<int> HalfCols(int p) => halves[p][Math.Min(ZoneWidth(p), 8)];

        static readonly int[][][] zones = Enumerable.Range(0, 2).Select(p => Enumerable.Range(0, 9).Select(w => Enumerable.Range(0, w).Select(i => p == 0 ? 1 + i : 8 - i).ToArray()).ToArray()).ToArray();
        static readonly int[][][] halves = zones.Select((side, p) => side.Select(zone => zone.Union(Enumerable.Range(p == 0 ? 1 : 5, 4)).OrderBy(c => c).ToArray()).ToArray()).ToArray();

        /// <summary>Free cells where player p may put a minion (walls: the whole own half).</summary>
        public List<Cell> SummonCells(int p, bool wall = false)
        {
            var cells = new List<Cell>(ROWS * 4);
            foreach (int c in (wall ? halves : zones)[p][Math.Min(ZoneWidth(p), 8)])
                for (int r = 0; r < ROWS; r++) if (!Grid.Has(c, r)) cells.Add(new Cell(c, r));
            if (Objects.Count > 0)
                foreach (var (c, o) in Objects.Items())
                    if (o.Name == "Bush" && o.Owner == p && !Grid.Has(c) && !cells.Contains(c)) cells.Add(c);
            return cells;
        }

        public Cell RandomSummonCell(int p, bool wall = false)
        {
            var cells = SummonCells(p, wall);
            return cells.Count > 0 ? Rng.Choice(cells) : default;
        }

        public List<Cell> FreeCells()
        {
            var cells = new List<Cell>();
            for (int c = 1; c < 9; c++) for (int r = 0; r < ROWS; r++) if (!Grid.Has(c, r)) cells.Add(new Cell(c, r));
            return cells;
        }

        /// <summary>The first enemy minion ahead of m on its row and its distance, or (null, 0).</summary>
        public (Minion Minion, int Distance) FirstEnemyAhead(Minion m, int maxDist = 8)
        {
            int d = Direction(m.Owner);
            for (int k = 1; k <= maxDist; k++)
            {
                int c = m.Col + d * k;
                if (c <= 0 || c >= 9) break;
                var o = Grid[c, m.Row];
                if (o != null && o.Owner != m.Owner) return (o, k);
            }
            return (null, 0);
        }

        /// <summary>The minion closest to fromPlayer's Dofus on a row, of either side, or null.</summary>
        public Minion FirstMinionInRow(int row, int fromPlayer)
        {
            var ms = RowMinions(row);
            return ms.Count == 0 ? null : fromPlayer == 0 ? ms[0] : ms[ms.Count - 1];
        }

        // ---- effective values

        protected int AuraSum(Minion m, Stat key, bool temporary = true)
        {
            int total = 0;
            if (Minions.May(CardDef.Has.Aura)) foreach (var s in Minions)
                if (s.Def.Aura != null && s != m && !s.Silenced && s.Def.Aura(this, s, m) is Bonus b) total += b.Get(key);
            if (m.Def.SelfAura != null && !m.Silenced && m.Def.SelfAura(this, m) is Bonus own) total += own.Get(key);
            if (temporary && m.Temps != null) foreach (var t in m.Temps) if (t.Stat == key) total += t.Delta;
            return total;
        }

        /// <summary>The same, by the minion that gives it (0: what lasts only this turn).</summary>
        protected Dictionary<int, int> AuraShares(Minion m, Stat key, bool temporary = true)
        {
            var by = new Dictionary<int, int>();
            foreach (var s in Minions)
                if (s.Def.Aura != null && s != m && !s.Silenced && s.Def.Aura(this, s, m) is Bonus b && b.Get(key) != 0) by[s.Uid] = b.Get(key);
            if (m.Def.SelfAura != null && !m.Silenced && m.Def.SelfAura(this, m) is Bonus own && own.Get(key) != 0) by[m.Uid] = own.Get(key);
            if (temporary && m.Temps != null && m.Temps.Where(t => t.Stat == key).Sum(t => t.Delta) is int d && d != 0) by[0] = d;
            return by;
        }
        /// <summary>Who gives m a keyword for as long as it is there.</summary>
        protected List<Minion> Lenders(Minion m, string kw) =>
            Minions.Where(s => !s.Silenced && (s != m ? s.Def.Aura?.Invoke(this, s, m) : m.Def.SelfAura?.Invoke(this, m)) is Bonus b && b.Gives(kw)).ToList();

        /// <summary>For judging a position: the damage a minion can take on its way to the Dofus ahead, less what Gangreed costs it
        /// for each cell. 0: it falls before it arrives.</summary>
        public int LastsFor(Minion m)
        {
            int all = m.Life + m.Armor;
            if (m.Silenced || m.Counters.Str("attached") is not string names || !names.Contains("Gangreed") || MpOf(m) == 0) return all;
            int each = names.Split(',').Count(n => n == "Gangreed");
            return Math.Max(0, all - each * Math.Abs((m.Owner == 0 ? 8 : 1) - m.Col));
        }

        public int AttackOf(Minion m) => Math.Max(0, m.Attack + AuraSum(m, Stat.Attack));
        /// <summary>A wall never walks, whatever a LEADER gives, silenced or not.</summary>
        public int MpOf(Minion m) => IsWall(m) ? 0 : Math.Max(0, m.Mp + AuraSum(m, Stat.Mp));
        /// <summary>The MP the game counts, also for a wall, which does not walk with them.</summary>
        public int CountedMp(Minion m) => Math.Max(0, m.Mp + AuraSum(m, Stat.Mp));
        /// <summary>What every hit on m does more.</summary>
        public int HitBoost(Minion m) => m.Counters.Int("vulnerability") + AuraSum(m, Stat.Vulnerability, false);
        /// <summary>The part of it that others give for as long as they are there.</summary>
        public int LentMp(Minion m) => AuraSum(m, Stat.Mp);
        public bool DofusGuarded(int p, int row) => !Dofus[p][row].Destroyed && (DofusInvulnerable[p] >= TurnId || Minions.Any(o => o.Owner == p && !o.Silenced && o.Card == "Grougaloragran#3")
            || Dofus[p][row].Counters.On("guard") && MinionByUid(Dofus[p][row].Counters.Int("guard")) is Minion guard && !guard.Silenced);
        public int RangeOf(Minion m) => Math.Max(1, m.Range + AuraSum(m, Stat.Range));
        public int ResistanceOf(Minion m) => m.Resistance + AuraSum(m, Stat.Resistance, false);
        public bool IsWall(Minion m) => m.IsWall;
        /// <summary>Life plus armor: what a non-piercing hit must do to kill m.</summary>
        public int Toughness(Minion m) => m.Life + m.Armor;

        /// <summary>What player p pays for a card in hand right now.</summary>
        public int CostOf(int p, Card card)
        {
            if (card.FreeOn == TurnId) return 0;
            var d = card.Def;
            int cost = (card.CostSet ?? d.Cost) + card.CostDelta;
            if (d.God == "Feca") cost -= Players[p].Counters.Int("new_wave");
            if (d.DynamicCost != null) cost = d.DynamicCost(this, p, cost);
            if (Minions.May(CardDef.Has.CostAura)) foreach (var s in Minions) if (s.Def.CostAura != null && !s.Silenced) cost = s.Def.CostAura(this, s, p, d, cost);
            return Math.Max(0, cost - Players[p].NextCheaper);
        }

        /// <summary>Eternal Rest: until the end of the turn p pays with cards of the discard pile.</summary>
        public bool PaysWithPile(int p) => Players[p].Counters.Int("pays_with_pile") == TurnId;
        public void PayWithPile(int p) => Players[p].Counters["pays_with_pile"] = TurnId;
        /// <summary>One card of a discard pile is banished; what comes inside comes of that.</summary>
        public virtual IDisposable BanishAt(int p, int i) { Players[p].Discard.RemoveAt(i); return null; }

        /// <summary>The last n cards of a discard pile are banished; by: the player whose card does it, when it is no price.</summary>
        public virtual void Banish(int p, int n, int? by = null)
        {
            var pile = Players[p].Discard;
            n = Math.Min(n, pile.Count);
            pile.RemoveRange(pile.Count - n, n);
        }

        // ---- setup ---------------------------------------------------------------------------

        /// <summary>Replace the hand cards at `indices`: once per player, before Start().</summary>
        public void Mulligan(int p, IEnumerable<int> indices)
        {
            if (Phase != "mulligan" || MulliganDone[p]) throw new IllegalPlayException("no mulligan available for player " + p);
            var pl = Players[p];
            var gone = new List<Card>();
            foreach (int i in indices.Where(i => i >= 0 && i < pl.Hand.Count).Distinct().OrderByDescending(i => i))
            {
                gone.Add(pl.Hand[i]);
                pl.Hand.RemoveAt(i);
            }
            foreach (var _ in gone) DrawOne(p, true);
            foreach (var c in gone) pl.Deck.Insert(Rng.Randrange(pl.Deck.Count + 1), c);
            MulliganDone[p] = true;
            if (Logging) Ev($"MULLIGAN <{p}> replaced {gone.Count} card(s)");
            if (gone.Count > 0)
                EvTo(p, $"MULLIGAN <{p}> replaced: {string.Join(", ", Enumerable.Reverse(gone))} | hand now: {string.Join(", ", pl.Hand)}");
        }

        /// <summary>End of the mulligans: a card and 1 reserve AP for player 1, then turn 1.</summary>
        public void Start()
        {
            if (Phase != "mulligan") throw new IllegalPlayException("the game has already started");
            Phase = "play";
            DrawOne(1, true);
            Players[1].Reserve = 1;
            for (int p = 0; p < 2; p++)
            {
                EvTo(p, $"DOFUS <{p}> real Dofus on rows {string.Join(", ", Enumerable.Range(0, ROWS).Where(r => Dofus[p][r].Real))}");
                EvTo(p, $"HAND <{p}> starts with: {string.Join(", ", Players[p].Hand)}");
            }
            Active = 1;
            BeginTurn(0);
        }

        // ---- the turn ------------------------------------------------------------------------

        /// <summary>What acts at the start of a turn has acted; the AP and the draw follow.</summary>
        protected virtual void Woken() { }

        protected virtual void BeginTurn(int p)
        {
            if (p == 0) Round++;
            if (Round > MAX_ROUNDS) { DecideOnTime(); return; }
            TurnId++;
            Active = p;
            DeathsThisTurn.Clear();
            var pl = Players[p];
            pl.Ap = Math.Min(Round, MAX_AP);
            Ev("");
            if (Logging) Ev($"=== TURN {Round} <{p}> === AP {pl.Ap}");
            if (Array.IndexOf(Prisms[0], true) < 0 && Array.IndexOf(Prisms[1], true) < 0 && !Objects.Items().Any(o => o.Value.Name.EndsWith(" Prism"))) RespawnPrisms();
            if (Minions.May(CardDef.Has.StartOfTurn)) foreach (var m in Each())
                if (m.Owner == p && m.Alive && Of(m, m.Def.OnStartOfTurn) is Action<Game, Minion> h)
                {
                    using (Acting(m)) h(this, m);
                    Settle();
                }
            Woken();
            DrawOne(p);
            if (Logging)
                EvTo(p, $"    hand ({pl.Hand.Count}): {string.Join(", ", pl.Hand)} | AP {pl.Ap}, reserve {pl.Reserve}{SeedText(pl)}",
                     $"    <{p}> hand: {pl.Hand.Count} cards | AP {pl.Ap}, reserve {pl.Reserve}{SeedText(pl)}");
        }

        /// <summary>END OF TURN effects, the walk, what follows it; then the other player's turn.</summary>
        public virtual void EndTurn(bool beginNext = true)
        {
            if (Phase != "play") return;
            int p = Active;
            var pl = Players[p];
            if (Stats != null) Stats[p].ApWasted += pl.Ap;
            int unspent = pl.Ap;
            pl.Counters.Remove("pays_with_pile");
            RunWalkPhase(p);
            pl.Ap = 0;
            if (Phase == "over") return;
            if (Logging)
            {
                if (Logging) Ev($"    -- end: {unspent} AP unspent, reserve {pl.Reserve}, hand {pl.Hand.Count}");
                Ev("       " + BoardLine());
                Log.Add(new LogLine { Text = "       " + DofusLine(), PrivateTo = -1, Views = new[] { "       " + DofusLine(0), "       " + DofusLine(1) } });
            }
            if (beginNext) BeginTurn(1 - p);
        }

        void RunWalkPhase(int p)
        {
            for (int owner = 0; owner < 2; owner++)
                for (int row = 0; row < ROWS; row++)
                {
                    var dof = Dofus[owner][row];
                    if (dof.Attached.Count == 0) continue;
                    foreach (var (name, by) in dof.Attached.ToList())
                        if (by == p && !dof.Destroyed && Winner == null && Def(name).OnDofusEndOfTurn is Action<Game, int, int> h)
                        {
                            using (Haunting(owner, row)) h(this, owner, row);
                            Settle();
                        }
                }
            foreach (var c in Players[p].Hand)
                if (c.DearerBy != 0) { c.CostDelta -= c.DearerBy; c.DearerBy = 0; }
            if (Minions.May(CardDef.Has.EndOfTurn)) foreach (var m in Each())
                if (m.Owner == p && m.Alive && Winner == null && Of(m, m.Def.OnEndOfTurn) is Action<Game, Minion> h)
                {
                    using (Acting(m)) h(this, m);
                    Settle();
                }
            // After the minions (recorded: a Tormented Lily, then a trap).
            foreach (var card in Timed(Players[p].Hand))
                if (card.Def.Turns > 0 && Winner == null && Players[p].Hand.Contains(card))
                {
                    using (Holding(card))
                    {
                        card.Held++;
                        CounterMoved(p);
                        if (card.Held >= card.Def.Turns)
                        {
                            card.Def.OnTimeUp(this, p, card);
                            CounterMoved(p);
                            Players[p].Hand.Remove(card);
                            CounterMoved(p);
                        }
                    }
                    Settle();
                }
            if (Winner == null)
            {
                walking = true;
                try { Walk(p); } finally { walking = false; }
            }
            if (Minions.May(CardDef.Has.AfterWalk)) foreach (var m in Each())
                if (m.Owner == p && m.Alive && Winner == null && Of(m, m.Def.OnAfterWalk) is Action<Game, Minion> h)
                {
                    using (Acting(m)) h(this, m);
                    Settle();
                }
            bool marked = false;                         // with a counter of some sort: few are
            for (int i = 0; i < Minions.Count; i++) marked |= Minions[i].Counters.Any;
            if (marked) foreach (var m in Each())
                if (m.Owner == p && m.OnBoard && m.Counters.On("doomed") && Winner == null) Destroy(m, m.Counters.Str("doomed"));
            WalkOver();
            if (marked) foreach (var m in Each())
                if (m.OnBoard && m.Counters.On("attached") && Winner == null)
                    foreach (var name in m.Counters.Str("attached").Split(','))
                        if (name != "") Def(name).OnCarrierTurnEnd?.Invoke(this, m);
            for (int i = 0; i < Minions.Count; i++) if (Minions[i].Temps is List<Minion.Temp> temps) temps.RemoveAll(t => t.Until <= TurnId);
        }

        static readonly List<Card> noCards = new List<Card>();
        static List<Card> Timed(List<Card> hand)
        {
            foreach (var c in hand) if (c.Def.Turns > 0) return hand.ToList();
            return noCards;
        }

        /// <summary>On a copy: player p's END OF TURN effects and walk, as if their turn ended now.</summary>
        public void SimulateWalk(int p)
        {
            if (Phase != "play") return;
            TurnId++;
            Active = p;
            RunWalkPhase(p);
        }

        /// <summary>All that answers the end of the walk has.</summary>
        protected virtual void WalkOver() { foreach (var m in Minions) if (m.Owner == Active) m.Counters.Remove("woken"); }

        /// <summary>The minions of p that did not arrive this turn walk, the front ones first.</summary>
        protected virtual void Walk(int p)
        {
            // p is the active player: the front ones come first. Recorded: looked at anew after each, so one that
            // charged meanwhile may come earlier.
            var walked = spareWalked ?? new List<Minion>();
            spareWalked = null;
            int d = Direction(Active);
            while (Winner == null)
            {
                Minion m = null;
                int first = 0;                           // the first of Allies(p) that has not
                foreach (var o in Minions)
                {
                    if (o.Owner != p) continue;
                    int at = (o.Col * 8 + o.Row) * d;
                    if ((m == null || at > first) && !walked.Contains(o)) (m, first) = (o, at);
                }
                if (m == null) break;
                walked.Add(m);
                if (!m.Alive || m.Owner != p) continue;
                if (m.Counters.On("stun")) { m.Counters.Add("stun", -1); continue; }       // skips this walk; one that arrived this turn as well (recorded)
                if (m.EnteredTurn >= TurnId) continue;
                int mp = MpOf(m);
                if (mp <= 0 && RangeOf(m) < 2) continue;
                walker = m;
                Advance(m, mp);
                if (walker != null && walker != m) walked.Add(walker);
                walker = null;
            }
            walked.Clear();
            spareWalked = walked;
        }

        /// <summary>The next Advance is a charge: the minion runs, and fights only what is right before it, whatever its range
        /// (recorded: Kokoko and Remington Smisse with All or Nothing).</summary>
        bool charging;

        List<Minion> spareWalked;            // for the next walk, of a copy of this too

        /// <summary>The minion that walks now. What it turns into has walked too (recorded: Alpha Boowolf).</summary>
        Minion walker;

        /// <summary>
        /// Move m forward up to `steps` cells. An enemy in the way is fought (an attack costs no step);
        /// a kill in close combat lets it go on; reaching the enemy Dofus hits it. For the walk and for
        /// charges; `label` names the source of the damage in the log.
        /// </summary>
        protected virtual void Advance(Minion m, int steps, string label = null)
        {
            bool rush = charging;
            charging = false;
            for (int guard = 0; m.Alive && Winner == null && guard < 40; guard++)
            {
                int p = m.Owner, d = Direction(p), reach = rush ? 1 : RangeOf(m);
                var (target, dist) = FirstEnemyAhead(m, reach);
                // recorded (a Lebolas behind a stunned Betty Boops): nobody shoots past a minion of its own side
                bool Clear(int upTo) { for (int c = m.Col + d; c != upTo; c += d) if (Grid.Has(c, m.Row)) return false; return true; }
                if (target != null && Clear(target.Col))
                {
                    // A minion whose death is not resolved yet still blocks the cell and is not fought again.
                    if (target.Life <= 0) break;
                    charged = null;
                    Fight(m, target, dist, label);
                    SettleInside();
                    if (m.Alive && charged == m && target.Dead) continue;       // the death made it charge: it goes on from there
                    if (dist != 1 || !target.Dead || !m.Alive) break;
                    // After a kill in close combat it steps onto the cell it emptied, with the MP left; only
                    // then does it look for the next target.
                    int next = m.Col + d;
                    if (steps <= 0 || Grid.Has(next, m.Row) || next < 1 || next > 8) break;
                    Place(m, next, m.Row);
                    steps--;
                    continue;
                }
                int distDofus = Math.Abs(DofusCol(1 - p) - m.Col);
                if (distDofus <= reach && !Dofus[1 - p][m.Row].Destroyed && Clear(DofusCol(1 - p)))
                {
                    bool destroyed = DamageDofus(1 - p, m.Row, AttackOf(m), m, label);
                    Struck(m, new Aim(Target.Dofus(1 - p, m.Row)));
                    // It leaves the board also when a charge decides the match, not when the walk does.
                    if (destroyed && m.Alive && !(Winner != null && walking))
                    {
                        var h = Winner == null ? Of(m, m.Def.OnDestroyDofus) : null;
                        bool handled = false;
                        if (h != null) handled = AnswerDofus(m, h, 1 - p);
                        // A shot from 2 cells or more leaves the shooter where it stands.
                        if (!handled && m.OnBoard && distDofus == 1) LeaveBoard(m, true);
                    }
                    break;
                }
                if (distDofus == 1) { LeaveBoard(m, true); break; }
                if (steps <= 0 || Grid.Has(m.Col + d, m.Row)) break;
                Place(m, m.Col + d, m.Row);
                steps--;
            }
        }

        /// <summary>What a minion does that has just destroyed a Dofus of `owner`. True: it does not leave the board as others do.</summary>
        protected virtual bool AnswerDofus(Minion m, Func<Game, Minion, int, int, bool> does, int owner)
        {
            using (Acting(m)) return does(this, m, owner, m.Row);
        }

        /// <summary>a attacks t. Both strike at once; FIRST STRIKE strikes first and the dead do not strike
        /// back. At a distance t never strikes back, not even when it has range itself.</summary>
        public virtual void Fight(Minion a, Minion t, int dist = 1, string label = null)
        {
            bool outer = Fighting;
            Fighting = true;
            try { Blows(a, t, dist, label); } finally { Fighting = outer; }
        }

        /// <summary>The damage dealt now is that of a fight.</summary>
        public bool Fighting { get; private set; }

        void Blows(Minion a, Minion t, int dist, string label)
        {
            int aa = AttackOf(a);
            bool answers = dist == 1;
            int ta = answers ? AttackOf(t) : 0;
            bool afs = HasKw(a, "first_strike"), tfs = answers && HasKw(t, "first_strike");
            var (ac, tc) = (a.Cell, t.Cell);
            bool Together() => a.Cell == ac && t.Cell == tc;
            void AStrikes() { Striking(a, t); DealDamage(t, aa, a, label); Struck(a, new Aim(t)); }
            void TStrikes() { Striking(t, a); DealDamage(a, ta, t); Struck(t, new Aim(a)); }
            if (t.Counters.On("stun"))
            {
                // Hit first; it wakes up and strikes back only if it lives.
                AStrikes();
                if (t.Alive)
                {
                    Wake(t);
                    if (a.Alive && answers) TStrikes();
                }
            }
            else if (afs && !tfs)
            {
                AStrikes();
                if (t.Alive && a.Alive && answers && Together()) TStrikes();
            }
            else if (tfs && !afs)
            {
                TStrikes();
                if (a.Alive && t.Alive && Together()) AStrikes();
            }
            else
                using (Batch())
                {
                    AStrikes();
                    if (answers) TStrikes();
                }
        }

        /// <summary>a is about to hit t in a fight, with 0 attack too.</summary>
        protected virtual void Striking(Minion a, Minion t) { }

        void Struck(Minion a, Aim target)
        {
            if (Winner == null && a.OnBoard && Of(a, a.Def.OnAttack) is Action<Game, Minion, Aim> h)
                using (Besides(a, target)) using (Acting(a)) h(this, a, target);
        }

        // ---- actions -------------------------------------------------------------------------

        /// <summary>The legal targets of a card. One Target.None when it takes none, or when a minion's
        /// APPEARANCE has none available.</summary>
        public List<Target> TargetsFor(int p, CardDef d)
        {
            string spec = d.Target;
            if (spec == null && d.TargetsFrom == null && !Joins(d)) return nothing;
            var all = new List<Target>();
            if (Joins(d))
            {
                foreach (var m in Minions) if (Aimed(p, d, d.Aim, m)) all.Add(m);
                all.Add(Target.None);
                return all;
            }
            if (d.TargetsFrom != null) all.AddRange(d.TargetsFrom(this, p));
            else
            {
                if (spec == "minion" || spec == "ally" || spec == "enemy" || spec == "any")
                    foreach (var m in ByRow(p))
                    {
                        if (spec == "ally" && m.Owner != p || spec == "enemy" && m.Owner == p) continue;
                        if (m.Owner != p && HasKw(m, "untargetable")) continue;
                        if (d.TargetFilter != null && !d.TargetFilter(this, p, m)) continue;
                        all.Add(m);
                    }
                if (spec == "dofus" || spec == "enemy_dofus" || spec == "any")
                    for (int r = 0; r < ROWS; r++) if (!Dofus[1 - p][r].Destroyed) all.Add(Target.Dofus(1 - p, r));
                if (spec == "dofus" || spec == "ally_dofus")
                    for (int r = 0; r < ROWS; r++) if (!Dofus[p][r].Destroyed) all.Add(Target.Dofus(p, r));
                if (spec == "row") for (int r = 0; r < ROWS; r++) all.Add(Target.Row(r));
                if (spec == "cell") all.AddRange(FreeCells().Select(Target.At));
            }
            if (d.Aim > 1) for (int i = all.Count - 1; i >= 0; i--) if (all[i].Kind != 'r' && !all[i].IsNone && !Aimed(p, d, d.Aim, all[i])) all.RemoveAt(i);
            if (all.Count == 0 && !d.TargetRequired || TargetOptional && !all.Contains(Target.None)) all.Add(Target.None);
            return all;
        }

        static readonly List<Target> nothing = new List<Target> { Target.None };      // to read only

        public List<Cell> CellsFor(int p, CardDef d) =>
            d.Cells != null ? d.Cells(this, p).Where(c => !Grid.Has(c)).ToList() : SummonCells(p, d.IsWall);

        /// <summary>Can player p play this card of their hand now: enough AP, a cell, a target?</summary>
        public bool Playable(int p, Card card, int extraAp = 0)
        {
            var d = card.Def;
            return Affordable(p, card, extraAp) && (!d.IsMinion || CellsFor(p, d).Count > 0) && TargetsFor(p, d).Count > 0;
        }

        bool Affordable(int p, Card card, int extraAp) =>
            (PaysWithPile(p) ? CostOf(p, card) + card.Def.PileCost <= Players[p].Discard.Count : CostOf(p, card) <= Players[p].Ap + extraAp)
            && (card.Def.PileCost == 0 || card.Def.PileCost <= Players[p].Discard.Count) && (card.Def.CanPlay == null || card.Def.CanPlay(this, p));

        static readonly Card seedCard = new Card("Seed", -1);

        /// <summary>The card an action of player p plays: one of the hand, or the Seed of the seed reserve.</summary>
        public Card CardOf(int p, GameAction action) => action.IsSeed ? seedCard : Players[p].Hand[action.Hand];

        /// <summary>Every action the active player may take. Copies of a card in hand are listed once.
        /// withReserve also lists the plays that need the reserve (send GameAction.Reserve first).</summary>
        public List<GameAction> LegalActions(bool withReserve = false) => LegalActions(withReserve, new List<GameAction>());

        internal List<GameAction> LegalActions(bool withReserve, List<GameAction> acts)
        {
            List<Cell> zone = null, half = null;             // the same for most cards
            if (Phase != "play") return acts;
            int p = Active;
            var pl = Players[p];
            for (int i = 0; i < pl.Hand.Count; i++)
            {
                var card = pl.Hand[i];
                var d = card.Def;
                bool again = false;
                for (int k = 0; k < i && !again; k++) { var o = pl.Hand[k]; again = o.Name == card.Name && o.CostSet == card.CostSet && o.CostDelta == card.CostDelta && o.FreeOn == card.FreeOn; }
                if (again || !Affordable(p, card, withReserve ? pl.Reserve : 0)) continue;
                var cells = !d.IsMinion ? null : d.Cells != null ? CellsFor(p, d) : d.IsWall ? half ??= SummonCells(p, true) : zone ??= SummonCells(p);
                if (cells != null && cells.Count == 0) continue;
                var targets = TargetsFor(p, d);
                if (cells != null)
                {
                    foreach (var cell in cells) foreach (var t in targets) if (!d.Puts || !t.Equals(Target.At(cell))) acts.Add(GameAction.Play(i, cell, t));   // not where it will stand
                }
                else foreach (var t in targets) acts.Add(GameAction.Play(i, default, t));
            }
            if (pl.Seeds > 0 && Playable(p, seedCard, withReserve ? pl.Reserve : 0))
                foreach (var t in TargetsFor(p, seedCard.Def)) acts.Add(GameAction.Plant(t));
            if (pl.Reserve > 0) acts.Add(GameAction.Reserve);
            acts.Add(GameAction.End);
            return acts;
        }

        /// <summary>One action of the active player. `choices` answers Choose() in advance.</summary>
        public virtual void Act(GameAction action, IEnumerable<int> choices = null)
        {
            if (Phase != "play") throw new IllegalPlayException("the game is not in play (phase " + Phase + ")");
            Second = default;
            choiceQueue = choices == null ? null : new Queue<int>(choices);
            try
            {
                if (action.Kind == ActionKind.End) EndTurn();
                else if (action.Kind == ActionKind.Reserve) UseReserve(Active);
                else
                {
                    endRequested = false;
                    Play(Active, action);
                    if (endRequested) { endRequested = false; EndTurn(); }
                }
            }
            finally { choiceQueue = null; }
            if (Check && !IsCopy)
            {
                var problems = InvariantProblems();
                if (problems.Count > 0) throw new InvariantException($"after \"{action}\" in round {Round}: {string.Join("; ", problems)}");
            }
        }

        /// <summary>Things that must never be true between two actions.</summary>
        public List<string> InvariantProblems()
        {
            var bad = new List<string>();
            var seen = new HashSet<Cell>();
            foreach (var m in Minions)
            {
                if (!m.OnBoard) bad.Add(m + " is in the minion list but not on the board");
                if (m.Life <= 0) bad.Add(m + " is on the board with no life");
                if (!m.Cell.Playable) bad.Add(m + " stands outside the playable cells");
                if (!seen.Add(m.Cell)) bad.Add("two minions on cell " + m.Cell);
                if (Grid[m.Cell] != m) bad.Add(m + " is not where the grid says");
                if (m.Attack < 0 || m.MaxLife < m.Life || m.Armor < 0) bad.Add(m + " has impossible values");
            }
            if (Grid.Count != Minions.Count) bad.Add($"grid has {Grid.Count} cells for {Minions.Count} minions");
            for (int p = 0; p < 2; p++)
            {
                var pl = Players[p];
                if (pl.Hand.Count > HAND_LIMIT) bad.Add($"player {p} holds {pl.Hand.Count} cards");
                if (pl.Ap < 0 || pl.Reserve < 0) bad.Add($"player {p} has AP {pl.Ap}, reserve {pl.Reserve}");
                if (pl.Seeds < 0 || pl.Seeds > SEED_LIMIT) bad.Add($"player {p} has {pl.Seeds} Seeds in reserve");
                if (pl.Deck.Count > 90) bad.Add($"player {p} has a deck of {pl.Deck.Count} cards");
                if (pl.Hand.Concat(pl.Deck).Select(c => c.Uid).Distinct().Count() != pl.Hand.Count + pl.Deck.Count) bad.Add($"player {p} has the same card twice");
                foreach (var d in Dofus[p]) if (d.Life < 0 || d.Life > DOFUS_LIFE || d.Destroyed != (d.Life == 0)) bad.Add($"player {p} has a Dofus with life {d.Life}");
                if (Dofus[p].Count(d => d.Destroyed && d.Real) >= 2 && Phase != "over") bad.Add($"player {p} lost 2 real Dofus and the match goes on");
                if (Dofus[p].Count(d => d.Real) != 3) bad.Add($"player {p} does not have 3 real Dofus");
            }
            if (batch != 0 || pendingHits.Count > 0) bad.Add("damage left unresolved");
            return bad;
        }

        public virtual void UseReserve(int p)
        {
            var pl = Players[p];
            if (pl.Reserve <= 0) throw new IllegalPlayException("the reserve is empty");
            int n = pl.Reserve;
            pl.Ap += n;
            pl.Reserve = 0;
            if (Stats != null) Stats[p].ReserveUsed += n;
            if (Logging) Ev($"    <{p}> uses the AP reserve: AP +{n} -> {pl.Ap}");
        }

        /// <summary>Throws IllegalPlayException when the play is not allowed, before anything changes.</summary>
        public void CheckPlay(int p, GameAction action)
        {
            var pl = Players[p];
            if (action.IsSeed) { if (pl.Seeds <= 0) throw new IllegalPlayException("the seed reserve is empty"); }
            else if (action.Hand >= pl.Hand.Count) throw new IllegalPlayException("no such card in hand: " + action.Hand);
            var card = CardOf(p, action);
            int cost = CostOf(p, card);
            if (PaysWithPile(p) ? cost + card.Def.PileCost > pl.Discard.Count : cost > pl.Ap)
                throw new IllegalPlayException($"{card.Name} costs {cost} AP, only {(PaysWithPile(p) ? pl.Discard.Count + " cards to banish" : pl.Ap.ToString())} available");
            if (card.Def.PileCost > pl.Discard.Count) throw new IllegalPlayException($"{card.Name} banishes {card.Def.PileCost} cards, only {pl.Discard.Count} in the discard pile");
            if (card.Def.CanPlay != null && !card.Def.CanPlay(this, p)) throw new IllegalPlayException(card.Name + " cannot be played now");
            // TargetsFor leaves out what is legal but pointless; a player may do it all the same.
            if (!TargetsFor(p, card.Def).Contains(action.Target) && !(card.Def.AnyCell && action.Target.Kind == 'c')
                && !(card.Def.Aim > 0 && !action.Target.IsNone && Aimed(p, card.Def, card.Def.Aim, action.Target))) throw new IllegalPlayException(card.Name + ": illegal target " + DescribeTarget(action.Target));
            if (card.Def.IsMinion && card.Def.Puts && action.Target.Equals(Target.At(action.Cell))) throw new IllegalPlayException(card.Name + ": it stands on that cell itself");
            if (card.Def.IsMinion && !CellsFor(p, card.Def).Contains(action.Cell)) throw new IllegalPlayException(card.Name + ": illegal cell " + action.Cell);
        }

        protected virtual void Play(int p, GameAction action)
        {
            if (known) known = false; else CheckPlay(p, action);
            var pl = Players[p];
            var card = CardOf(p, action);
            var d = card.Def;
            int cost = CostOf(p, card);
            if (Minions.May(CardDef.Has.Announced)) foreach (var m in Each()) if (m.Alive && Of(m, m.Def.OnCardAnnounced) is Action<Game, Minion, int, CardDef> h) using (Acting(m)) h(this, m, p, d);
            if (PaysWithPile(p)) Banish(p, cost); else pl.Ap -= cost;
            pl.NextCheaper = 0;
            if (action.IsSeed) pl.Seeds--;
            else pl.Hand.RemoveAt(action.Hand);
            if (d.Banishes > 0) Banish(p, d.Banishes);
            d.OnPaid?.Invoke(this, p);
            Paid(p);
            if (Stats != null) { Stats[p].ApSpent += cost; Stats[p].Played.Add((Round, card.Name, cost)); }
            if (Logging)
                Ev($"    <{p}> PLAYS {card.Name}{(action.Cell.IsNone ? "" : " at " + action.Cell)}{(action.Target.IsNone ? "" : " -> on " + DescribeTarget(action.Target))} [{cost} AP]");
            var ctx = new PlayCtx(this, p, card, d, action.Cell, action.Target);
            if (d.IsMinion)
            {
                joining = d.Aim is 119 or 128 && ctx.Target != null;
                var m = ctx.Minion = Enter(p, card.Name, action.Cell, "play");
                if (m != null) (m.CostSet, m.CostDelta) = (card.CostSet, card.CostDelta);
                bool runs = d.Keywords.Contains("rallying");               // before it gives its Orbs
                if (runs && m != null && m.Alive) d.OnPlay?.Invoke(this, ctx);
                if (m != null && m.Alive && d.Keywords.Contains("necro"))
                {
                    AddToHand(p, "Orb");
                    int r = action.Reveal;
                    if (r >= 0 && r < ROWS && !Dofus[p][r].Revealed && !Dofus[p][r].Destroyed)
                    {
                        RevealDofus(p, r);
                        using (Shown(p, r)) AddToHand(p, "Orb");
                    }
                }
                if (d.Tags.Contains("forgotten")) { Brotherhood(p, ctx.Target); Settle(); }
                bool merges = d.Aim is 119 or 128 && ctx.Target != null;
                if (merges) Merge(m, ctx.Target);                          // first: what its APPEARANCE gives itself is lost (recorded: Eleanor)
                if (!runs && m != null && (m.Alive || merges)) d.OnPlay?.Invoke(this, ctx);
                if (m != null) LateAnswers(m);
                StepOnWaiting();
            }
            else
            {
                bool piled = !action.IsSeed && !Banishing;              // recorded: banished as it is played, whatever happens to the Necro Drheller
                if (piled) resolving = (p, card.Name, pl.Discard.Count);
                d.OnPlay?.Invoke(this, ctx);
                SpellToPile();
                int last = ctx.Keep && piled && pl.Hand.Count < HAND_LIMIT ? pl.Discard.LastIndexOf(card.Name) : -1;
                if (last >= 0)
                {
                    pl.Discard.RemoveAt(last);
                    // It went through the discard pile: what made it cheaper is over.
                    card.CostSet = null; card.CostDelta = ctx.KeepDearer; card.DearerBy = 0;
                    using (ctx.KeptBy == null ? null : DeathOf(ctx.KeptBy)) pl.Hand.Add(card);
                    if (Logging) Ev($"    <{p}> gets {card.Name} back in hand");
                }
            }
            Resolved();
            Settle();
            if (Minions.May(CardDef.Has.Played)) foreach (var m in Each())
                if (m.Alive && Winner == null && Of(m, m.Def.OnCardPlayed) is Action<Game, Minion, PlayCtx> h)
                    using (Acting(m)) h(this, m, ctx);
            Settle();
            if (PlayDone) RunAfter();
        }

        /// <summary>Nothing is left to tell between the card and what comes after it.</summary>
        protected virtual bool PlayDone => true;

        List<Action> after;
        /// <summary>Once the card being played is done with, whatever answered it.</summary>
        public void Afterwards(Action act) => (after ??= new List<Action>()).Add(act);
        protected void RunAfter()
        {
            var all = after;
            after = null;
            if (all != null) foreach (var act in all) { act(); Settle(); }
        }
        /// <summary>For the client: m deals more while its card is resolved.</summary>
        public virtual void Stronger(Minion m, int by) { }
        /// <summary>For the client: an effect took nothing from p's empty reserve.</summary>
        public virtual void Dry(int p) { }

        (int Player, string Name, int At)? resolving;

        /// <summary>A spell lies in the discard pile while it acts, so a minion that answers it may take it from there
        /// (recorded: the Scoundrel that Die Alright killed); its own effect never touches it.</summary>
        void SpellToPile()
        {
            if (!(resolving is (int Player, string Name, int At) spell)) return;
            resolving = null;
            if (Def(spell.Name).Token) return;       // recorded: Curses, Orbs, the Necronomigore leave the game
            var pile = Players[spell.Player].Discard;
            pile.Insert(Math.Min(spell.At, pile.Count), spell.Name);
        }

        // ---- the end -------------------------------------------------------------------------

        int together;
        /// <summary>Several minions are charging: nothing is decided yet.</summary>
        /// <summary>All of these are about to leave.</summary>
        public virtual IDisposable AllLeaving(List<Minion> minions) => null;
        protected bool joining;                          // the minion being played is about to merge with another
        protected bool Undecided => together > 0;

        /// <summary>Everything in `act` happens before the match is decided, however many Dofus fall (recorded: Rollback).</summary>
        public void Together(Action act)
        {
            together++;
            try { act(); } finally { together--; }
            if (together == 0) DecideOnDofus();
        }

        void DecideOnDofus()
        {
            if (together > 0) return;
            bool Lost(int p) { int n = 0; foreach (var d in Dofus[p]) if (d.Destroyed && d.Real) n++; return n >= 2; }
            if (Lost(0) || Lost(1)) Finish(!Lost(1) ? 1 : !Lost(0) ? 0 : DRAW, "DOFUS_DESTROYED");
        }

        public void Finish(int winner, string reason)
        {
            if (Phase == "over") return;
            Winner = winner;
            WinReason = reason;
            Phase = "over";
            Ev("      ## the match is decided");
            if (Logging) Ev($"RESULT: {(winner == DRAW ? "DRAW" : $"<{winner}> WON")} ({reason}) after {Round} turns");
        }

        void DecideOnTime()
        {
            int Real(int p) => Dofus[p].Count(d => d.Real && !d.Destroyed);
            int Life(int p) => Dofus[p].Sum(d => d.Life);
            int c = Real(0) != Real(1) ? Real(0) - Real(1) : Life(0) - Life(1);
            Round = MAX_ROUNDS;
            Finish(c > 0 ? 0 : c < 0 ? 1 : DRAW, "TURN_LIMIT");
        }

        public virtual void Concede(int p) => Finish(1 - p, "PLAYER_RESIGN");
    }
}
