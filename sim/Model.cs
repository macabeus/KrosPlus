#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>A cell of the board: columns 0 to 9 (the Dofus stand on 0 and 9), rows 0 to 4.</summary>
    public readonly struct Cell : IEquatable<Cell>, IComparable<Cell>
    {
        readonly int col, row;               // stored + 1, so that default(Cell) is None
        public Cell(int col, int row) { this.col = col + 1; this.row = row + 1; }
        public int Col => col - 1;
        public int Row => row - 1;
        public bool IsNone => col == 0 && row == 0;
        /// <summary>By column, then by row.</summary>
        public int CompareTo(Cell o) => col != o.col ? col.CompareTo(o.col) : row.CompareTo(o.row);
        public bool Playable => Col >= 1 && Col <= 8 && Row >= 0 && Row < Game.ROWS;
        public void Deconstruct(out int c, out int r) { c = Col; r = Row; }
        public bool Equals(Cell o) => col == o.col && row == o.row;
        public override bool Equals(object o) => o is Cell c && Equals(c);
        public override int GetHashCode() => col * 31 + row;
        public static bool operator ==(Cell a, Cell b) => a.Equals(b);
        public static bool operator !=(Cell a, Cell b) => !a.Equals(b);
        public override string ToString() => IsNone ? "-" : Col + "," + Row;
    }

    /// <summary>One Dofus, by its owner and its row.</summary>
    public readonly struct DofusSpot
    {
        readonly int owner;
        public readonly int Row;
        public DofusSpot(int owner, int row) { this.owner = owner + 1; Row = row; }
        public int Owner => owner - 1;
        public bool IsNone => owner == 0;
        public void Deconstruct(out int o, out int r) { o = Owner; r = Row; }
    }

    /// <summary>What a card is played on: nothing, a minion (by uid), a Dofus, a row or a cell.</summary>
    public readonly struct Target : IEquatable<Target>
    {
        public readonly char Kind;           // '\0' none, 'm' minion, 'd' Dofus, 'r' row, 'c' cell
        public readonly int A, B;
        Target(char kind, int a, int b) { Kind = kind; A = a; B = b; }
        public static readonly Target None = default;
        public static Target Of(Minion m) => new Target('m', m.Uid, 0);
        public static Target OfMinion(int uid) => new Target('m', uid, 0);
        public static Target Dofus(int owner, int row) => new Target('d', owner, row);
        public static Target Row(int row) => new Target('r', row, 0);
        public static Target At(int col, int row) => new Target('c', col, row);
        public static Target At(Cell c) => new Target('c', c.Col, c.Row);
        public static implicit operator Target(Minion m) => Of(m);
        public static List<Target> List(IEnumerable<Minion> ms) => ms.Select(Of).ToList();
        public static List<Target> List(IEnumerable<Target> ts) => ts as List<Target> ?? ts.ToList();
        public static List<Target> List(IEnumerable<Cell> cs) => cs.Select(At).ToList();
        public bool IsNone => Kind == '\0';
        public bool Equals(Target o) => Kind == o.Kind && A == o.A && B == o.B;
        public override bool Equals(object o) => o is Target t && Equals(t);
        public override int GetHashCode() => Kind * 961 + A * 31 + B;
    }

    /// <summary>What an attack or an effect is aimed at, resolved: the minion itself, or a Target.</summary>
    public readonly struct Aim
    {
        public readonly Minion Minion;
        public readonly Target Target;
        public Aim(Minion m) { Minion = m; Target = m == null ? default : Target.Of(m); }
        public Aim(Target t) { Minion = null; Target = t; }
        public static implicit operator Minion(Aim a) => a.Minion;
        public bool IsNone => Minion == null && Target.IsNone;
    }

    /// <summary>Who or what deals damage or removes a minion: a minion, a card's name, or nothing.</summary>
    public readonly struct Source
    {
        public readonly Minion Minion;
        public readonly string Text;
        Source(Minion m, string text) { Minion = m; Text = text; }
        public static implicit operator Source(Minion m) => new Source(m, null);
        public static implicit operator Source(string text) => new Source(null, text);
        public bool IsNone => Minion == null && Text == null;
        /// <summary>The name to show, or null.</summary>
        public string Name => Minion != null ? Minion.Card : Text;
        public bool Is(Minion m) => m != null && ReferenceEquals(Minion, m);
        public override string ToString() => Name;
    }

    /// <summary>Free storage for card code: numbers and strings by name.</summary>
    public sealed class Counters
    {
        Dictionary<string, object> values;
        bool shared;                         // with a copy: the one that changes takes its own
        public Counters Clone()
        {
            if (values == null || values.Count == 0) return new Counters();
            if (!shared) shared = true;
            return new Counters { values = values, shared = true };
        }
        void Own()
        {
            if (values == null) values = new Dictionary<string, object>();
            else if (shared) values = new Dictionary<string, object>(values);
            shared = false;
        }
        public object this[string key]
        {
            get => values != null && values.TryGetValue(key, out var v) ? v : null;
            set { Own(); values[key] = value; }
        }
        public int Int(string key, int otherwise = 0) => this[key] is int n ? n : otherwise;
        public string Str(string key) => this[key] as string;
        public bool Has(string key) => values != null && values.ContainsKey(key);
        /// <summary>Set to something other than 0 or "".</summary>
        public bool On(string key) { var v = this[key]; return v is int n ? n != 0 : v is string s && s != ""; }
        public void Add(string key, int n = 1) => this[key] = Int(key) + n;
        public bool Remove(string key) { if (!Has(key)) return false; Own(); return values.Remove(key); }
        public IEnumerable<string> Keys => values == null ? Enumerable.Empty<string>() : values.Keys;
    }

    /// <summary>A map from cells to things that keeps the order in which they were put.</summary>
    public sealed class CellMap<T> where T : class
    {
        static readonly T[] empty = new T[Game.COLS * Game.ROWS];
        T[] at = empty;                      // its own from the first Put on
        readonly List<Cell> order = new List<Cell>();
        static int Index(int c, int r) => c >= 0 && c < Game.COLS && r >= 0 && r < Game.ROWS ? c * Game.ROWS + r : -1;
        public T this[int c, int r] { get { int i = Index(c, r); return i < 0 ? null : at[i]; } }
        public T this[Cell c] => this[c.Col, c.Row];
        public bool Has(int c, int r) => this[c, r] != null;
        public bool Has(Cell c) => this[c.Col, c.Row] != null;
        public int Count => order.Count;
        public void Put(Cell c, T value)
        {
            int i = Index(c.Col, c.Row);
            if (at == empty) at = new T[Game.COLS * Game.ROWS];
            if (at[i] == null) order.Add(c);
            at[i] = value;
        }
        public bool Remove(Cell c)
        {
            int i = Index(c.Col, c.Row);
            if (i < 0 || at[i] == null) return false;
            at[i] = null;
            return order.Remove(c);
        }
        public IReadOnlyList<Cell> Cells => order;
        public IEnumerable<T> Values => order.Select(c => this[c]);
        /// <summary>A copy of the content, in order: safe to walk while things come and go.</summary>
        public List<(Cell Cell, T Value)> Items() => order.Select(c => (c, this[c])).ToList();
        public CellMap<T> Clone()
        {
            var m = new CellMap<T>();
            if (order.Count == 0) return m;
            m.at = (T[])at.Clone();
            m.order.AddRange(order);
            return m;
        }
    }

    /// <summary>A card in a deck or a hand.</summary>
    public sealed class Card
    {
        string name;
        public CardDef Def { get; private set; }
        public int Uid;
        public int? CostSet;                 // a fixed cost (Hunter: 0); null = the printed one
        public int CostDelta;                // added to the cost
        public int DearerBy;                 // the part of CostDelta that ends with the turn of its player
        public int FreeOn = -1;                 // it costs nothing during this player-turn (Cottonsock)
        public int Held;                     // ends of turn it has seen in this hand (CardDef.Turns)
        public bool Shown;                   // both players know it: it came to the hand in the open
        public string Name { get => name; set { name = value; Def = Registry.Get(value); } }

        public Card(string name, int uid, int? costSet = null) { Name = name; Uid = uid; CostSet = costSet; }
        public Card Clone() => (Card)MemberwiseClone();
        public override string ToString() => name;
    }

    /// <summary>
    /// A minion on the board. Attack, Mp and Range are its own values with lasting buffs; ask
    /// Game.AttackOf, MpOf and RangeOf for the values with auras and temporary effects. Armor (AR)
    /// takes damage before Life.
    /// </summary>
    public sealed class Minion
    {
        public struct Temp { public Stat Stat; public int Delta, Until; }

        public int Uid, Owner, Col, Row, Attack, Life, MaxLife, Armor, Mp, Range, Resistance, EnteredTurn, KillNo;
        public bool Silenced, OnBoard = true, Dead;
        public int AskedBy;                 // the minion that replaced it
        public string Asked;                // the card it arrived in place of, when that one would have come to the board first
        public bool Replaced;                // it arrived in place of another card
        public int? CostSet;                 // of its card, which keeps them when it goes back to a hand or a deck
        public int CostDelta;
        public string Card { get; }
        public CardDef Def { get; }
        public Source Killer;
        public List<Temp> Temps;             // null when there is none
        public Counters Counters = new Counters();
        public HashSet<string> Joined;       // the families it has instead of its own (Fleeflee); replaced, never changed
        HashSet<string> keywords;            // shared with the card and with copies: replaced, never changed

        public Minion(int uid, string card, int owner, int col, int row, int enteredTurn)
        {
            Uid = uid; Card = card; Owner = owner; Col = col; Row = row; EnteredTurn = enteredTurn;
            Def = Registry.Get(card);
            Attack = Def.Attack; Life = MaxLife = Def.Life; Mp = Def.Mp; Range = Def.Range; Resistance = Def.Resistance;
            keywords = Def.Keywords;
        }

        public bool Alive => OnBoard && Life > 0;
        public Cell Cell => new Cell(Col, Row);
        public IEnumerable<string> Keywords => keywords;
        /// <summary>Carries the keyword itself; see Game.HasKw for silence and auras.</summary>
        public bool Carries(string kw) => keywords.Contains(kw);
        public void AddKeyword(string kw) { if (!keywords.Contains(kw)) keywords = new HashSet<string>(keywords) { kw }; }
        public void DropKeyword(string kw) { if (keywords.Contains(kw)) { keywords = new HashSet<string>(keywords); keywords.Remove(kw); } }

        public Minion Clone()
        {
            var m = (Minion)MemberwiseClone();
            m.Temps = Temps == null || Temps.Count == 0 ? null : new List<Temp>(Temps);
            m.Counters = Counters.Clone();
            return m;
        }

        public override string ToString() => $"<P{Owner} {Card} {Attack}/{Life}{(Armor > 0 ? $"+{Armor}AR" : "")} @{Col},{Row}>";
    }

    /// <summary>One Dofus. Attached: the cards that sit on it (Sinistro), with the player each works for.</summary>
    public sealed class Dofus
    {
        public int Life = Game.DOFUS_LIFE;
        public readonly int Home;            // the row it started on: who it is, wherever it goes
        public bool Real, Revealed, Destroyed;
        public string DestroyedBy;
        public List<(string Name, int By)> Attached = new List<(string, int)>();
        public Counters Counters = new Counters();
        public Dofus(bool real, int home) { Real = real; Home = home; }
        public Dofus Clone()
        {
            var d = (Dofus)MemberwiseClone();
            d.Attached = Attached.Count == 0 ? new List<(string, int)>() : new List<(string, int)>(Attached);
            d.Counters = Counters.Clone();
            return d;
        }
    }

    public sealed class PlayerState
    {
        List<Card> deck = new List<Card>();
        Rng unshuffled;                                         // not null: deck is still the list of the match this is a copy of
        /// <summary>The top of the deck is the END of the list. A copy shares it, unshuffled, until it is looked at:
        /// most look-aheads never draw.</summary>
        public List<Card> Deck
        {
            get
            {
                if (unshuffled == null) return deck;
                var own = new List<Card>(deck.Count + 2);
                foreach (var c in deck) own.Add(c.Clone());
                unshuffled.Shuffle(own);
                unshuffled = null;
                return deck = own;
            }
            set { deck = value; unshuffled = null; }
        }
        public List<Card> Hand = new List<Card>();
        List<string> discard = new List<string>();
        bool borrowed;                                          // discard may be read by a copy, or by the match this is a copy of
        /// <summary>Card names, oldest first.</summary>
        public List<string> Discard
        {
            get { if (borrowed) { discard = new List<string>(discard); borrowed = false; } return discard; }
        }
        public int Ap, Reserve;
        /// <summary>AP less for the next card played.</summary>
        public int NextCheaper;
        public int Seeds;                                       // the seed reserve: beside the hand, not in it
        public Counters Counters = new Counters();
        public PlayerState() { }
        PlayerState(List<Card> deck, List<string> discard, List<Card> hand)
        {
            (this.deck, this.discard) = (deck, discard);
            Hand = new List<Card>(hand.Count + 2);
            foreach (var c in hand) Hand.Add(c.Clone());
        }
        /// <summary>shuffle: the dice for the order of the copy's deck.</summary>
        public PlayerState Clone(Rng shuffle)
        {
            borrowed = true;                                    // both read the same list until one looks closer
            return new PlayerState(Deck, discard, Hand)
            {
                unshuffled = shuffle, borrowed = true, Ap = Ap, Reserve = Reserve, NextCheaper = NextCheaper, Seeds = Seeds, Counters = Counters.Clone(),
            };
        }
    }

    /// <summary>Something lying on a cell: Pile of Bones, Glyph, Seed, Loot...</summary>
    public sealed class GroundObject
    {
        public readonly string Name;
        public readonly int Owner;
        public GroundObject(string name, int owner) { Name = name; Owner = owner; }
    }

    /// <summary>What a card's OnPlay receives.</summary>
    public sealed class PlayCtx
    {
        public readonly Game Game;
        public readonly int Player;
        public readonly Card Card;           // null when an effect summoned the minion
        public readonly CardDef Def;
        public readonly Cell Cell;
        public readonly string How;          // "play" or "summon"
        public readonly Target RawTarget;
        public Minion Minion;                // the minion that entered (minion cards)
        public bool Keep;                    // a spell sets it to go back to the hand instead of the discard
        public int KeepDearer;
        public Minion KeptBy;                    // whose death gives the card back               // AP more that it then costs
        public Minion Target;                // the target, whichever kind it is; the others are none
        public DofusSpot TargetDofus;
        public int TargetRow = -1;
        public Cell TargetCell;

        public PlayCtx(Game game, int player, Card card, CardDef def, Cell cell = default, Target target = default, Minion minion = null, string how = "play")
        {
            Game = game; Player = player; Card = card; Def = def; Cell = cell; Minion = minion; How = how; RawTarget = target;
            switch (target.Kind)
            {
                case 'm': Target = game.MinionByUid(target.A); break;
                case 'd': TargetDofus = new DofusSpot(target.A, target.B); break;
                case 'r': TargetRow = target.A; break;
                case 'c': TargetCell = new Cell(target.A, target.B); break;
            }
        }
    }

    public enum ActionKind { Play, Reserve, End }

    /// <summary>
    /// One action of the active player. Reveal: for a NECRO minion only, the row of one of the
    /// player's own hidden Dofus to show for a second Orb (-1: keep them hidden).
    /// </summary>
    public readonly struct GameAction : IEquatable<GameAction>
    {
        public readonly ActionKind Kind;
        public readonly int Hand;
        public readonly Cell Cell;
        public readonly Target Target;
        readonly int reveal;
        public int Reveal => reveal - 1;
        GameAction(ActionKind kind, int hand, Cell cell, Target target, int reveal) { Kind = kind; Hand = hand; Cell = cell; Target = target; this.reveal = reveal + 1; }
        public static GameAction Play(int hand, Cell cell = default, Target target = default, int reveal = -1) => new GameAction(ActionKind.Play, hand, cell, target, reveal);
        /// <summary>Put a Seed of the seed reserve on a cell. It is a play with no card of the hand (Hand -1).</summary>
        public static GameAction Plant(Target cell) => new GameAction(ActionKind.Play, -1, default, cell, -1);
        public bool IsSeed => Kind == ActionKind.Play && Hand < 0;
        public static readonly GameAction End = new GameAction(ActionKind.End, -1, default, default, -1);
        public static readonly GameAction Reserve = new GameAction(ActionKind.Reserve, -1, default, default, -1);
        public bool Equals(GameAction o) => Kind == o.Kind && Hand == o.Hand && Cell == o.Cell && Target.Equals(o.Target) && reveal == o.reveal;
        public override bool Equals(object o) => o is GameAction a && Equals(a);
        public override int GetHashCode() => ((int)Kind * 31 + Hand) * 961 + Cell.GetHashCode() * 31 + Target.GetHashCode();

        /// <summary>A short exact form, read back by Parse: "end", "reserve", "play 3 at 8,2 on m55 show 1", "play seed on c3,2".</summary>
        public override string ToString() => Kind == ActionKind.End ? "end" : Kind == ActionKind.Reserve ? "reserve"
            : "play " + (IsSeed ? "seed" : Hand.ToString()) + (Cell.IsNone ? "" : " at " + Cell)
              + (Target.IsNone ? "" : " on " + Target.Kind + Target.A + (Target.Kind == 'd' || Target.Kind == 'c' ? "," + Target.B : ""))
              + (Reveal < 0 ? "" : " show " + Reveal);

        public static GameAction Parse(string text)
        {
            var w = text.Split(' ');
            if (w[0] == "end") return End;
            if (w[0] == "reserve") return Reserve;
            Cell cell = default; Target target = default; int show = -1;
            for (int i = 2; i + 1 < w.Length; i += 2)
            {
                var n = w[i + 1].TrimStart('m', 'd', 'r', 'c').Split(',').Select(int.Parse).ToArray();
                if (w[i] == "at") cell = new Cell(n[0], n[1]);
                else if (w[i] == "show") show = n[0];
                else switch (w[i + 1][0])
                {
                    case 'm': target = Target.OfMinion(n[0]); break;
                    case 'd': target = Target.Dofus(n[0], n[1]); break;
                    case 'r': target = Target.Row(n[0]); break;
                    default: target = Target.At(n[0], n[1]); break;
                }
            }
            return w[1] == "seed" ? Plant(target) : Play(int.Parse(w[1]), cell, target, show);
        }
    }

    /// <summary>An action the rules do not allow now. Nothing has changed when it is thrown.</summary>
    public sealed class IllegalPlayException : Exception { public IllegalPlayException(string message) : base(message) { } }

    /// <summary>The game reached a state the rules forbid (see Game.InvariantProblems).</summary>
    public sealed class InvariantException : Exception { public InvariantException(string message) : base(message) { } }

    public static class ListExtensions
    {
        /// <summary>Remove the item at `index` and return it.</summary>
        public static T TakeAt<T>(this List<T> list, int index)
        {
            var item = list[index];
            list.RemoveAt(index);
            return item;
        }
    }
}
