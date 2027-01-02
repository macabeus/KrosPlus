#nullable disable
using System;
using System.Collections.Generic;

namespace KrosPlus.Sim
{
    public enum Stat { Attack, Mp, Range, Resistance, Vulnerability }

    /// <summary>What an aura gives.</summary>
    public sealed class Bonus
    {
        public int Attack, Mp, Range, Resistance, Vulnerability;
        public string[] Keywords;
        public int Get(Stat s) => s == Stat.Attack ? Attack : s == Stat.Mp ? Mp : s == Stat.Range ? Range : s == Stat.Resistance ? Resistance : Vulnerability;
        public bool Gives(string kw) => Keywords != null && Array.IndexOf(Keywords, kw) >= 0;
    }

    /// <summary>The bonuses of the cards, made once: auras are asked thousands of times in every look-ahead.</summary>
    static class Given
    {
        public static readonly Bonus
            Attack1 = new Bonus { Attack = 1 },
            Attack1FirstStrike = new Bonus { Attack = 1, Keywords = new[] { "first_strike" } },
            Attack1Range1 = new Bonus { Attack = 1, Range = 1 },
            Attack2 = new Bonus { Attack = 2 },
            Attack2FirstStrike = new Bonus { Attack = 2, Keywords = new[] { "first_strike" } },
            Attack2Mp1 = new Bonus { Attack = 2, Mp = 1 },
            Attack2Resistance1 = new Bonus { Attack = 2, Resistance = 1 },
            AttackLess1 = new Bonus { Attack = -1 },
            FirstStrike = new Bonus { Keywords = new[] { "first_strike" } },
            FirstStrikeUntargetable = new Bonus { Keywords = new[] { "first_strike", "untargetable" } },
            Irremovable = new Bonus { Keywords = new[] { "irremovable" } },
            Mp1 = new Bonus { Mp = 1 },
            Mp2Untargetable = new Bonus { Mp = 2, Keywords = new[] { "untargetable" } },
            Mp3 = new Bonus { Mp = 3 },
            Piercing = new Bonus { Keywords = new[] { "piercing" } },
            Range2 = new Bonus { Range = 2 },
            Resistance1 = new Bonus { Resistance = 1 },
            Resistance2 = new Bonus { Resistance = 2 },
            ReturnsOnDeath = new Bonus { Keywords = new[] { "returns_on_death" } },
            Untargetable = new Bonus { Keywords = new[] { "untargetable" } },
            Vulnerability1 = new Bonus { Vulnerability = 1 };
    }

    /// <summary>What a card tells the bot, where its look-ahead cannot see it. All optional.</summary>
    public sealed class Hint
    {
        /// <summary>Lower plays earlier in the turn when gains are close; each point is worth 0.03.</summary>
        public int Order = 50;
        /// <summary>Never played with fewer allied / enemy minions on the board.</summary>
        public int NeedsAllies, NeedsEnemies;
        /// <summary>It puts a card in the opponent's hand: never played while that hand is full.</summary>
        public bool NeedsRoom;
        /// <summary>Combos IN PLAY ORDER that contain this card. The bot plays the pieces it holds as one
        /// sequence on a copy; see Policy.ComboPatience for when the card may be played alone.</summary>
        public string[][] Combo;
        /// <summary>Like Combo, but the card is free to be played alone.</summary>
        public string[][] Sequences;
        /// <summary>The value of keeping the card in hand: the play must gain more than this.</summary>
        public double Hold;
        /// <summary>Added to the score of a play.</summary>
        public Func<Game, int, GameAction, double> Value;
        /// <summary>Added per target; also ranks the targets that the look-ahead tries.</summary>
        public Func<Game, int, Aim, double> TargetValue;
        /// <summary>Nothing would come of this play now: better keep the card. The bot does not even think of it while its hand has room.</summary>
        public Func<Game, int, GameAction, bool> Pointless;
        /// <summary>The outcome depends on dice or draws: the look-ahead is averaged.</summary>
        public bool Random;
        /// <summary>The card asks to choose between this many options (Game.Choose): the bot tries each.</summary>
        public int Choices;
        /// <summary>Worth less than nothing in hand (Jiji Hair).</summary>
        public bool Junk;
        public double HandValue;
        /// <summary>"keep" or "toss" in the starting hand.</summary>
        public string Mulligan;
    }

    /// <summary>
    /// What a card is and does: one per card name, shared by all games, never changed by one.
    ///
    /// The delegates are the card's effects. `me` is the minion carrying it. A silenced minion has
    /// none. The names of the game's keywords: APPEARANCE = OnPlay, DEATH = OnDeath, FINAL BLOW =
    /// OnKill, COUNTERATTACK = OnDamage, LEADER = Aura, RALLYING = the "rallying" keyword + OnRally.
    /// </summary>
    public sealed class CardDef
    {
        public readonly string Name;
        public readonly bool IsMinion;
        public readonly int Cost, Attack, Life, Mp;

        /// <summary>Keywords of the engine: wall, first_strike, untargetable, necro, pile_of_bones,
        /// irremovable, shield, piercing, rallying. Others are allowed: Game.HasKw reads them.</summary>
        public HashSet<string> Keywords = new HashSet<string>();
        /// <summary>Families and other marks: bow_meow, chafer, curse, ecaflip... See Game.HasTag.</summary>
        public HashSet<string> Tags = new HashSet<string>();
        public int Range = 1, Resistance;
        public string God, Rarity = "common";
        public bool Token;
        public Hint Hint = new Hint();
        /// <summary>No code for this card: it is played as a plain minion, or a spell that does nothing.</summary>
        public bool Fallback;
        /// <summary>The card has an effect that is not simulated.</summary>
        public bool EffectIgnored;
        /// <summary>The file that defines it, for `krosplus sim cards`.</summary>
        public string DefinedIn;

        /// <summary>What it has, as bits: looked up far more often than anything else. A card is complete before the first match.</summary>
        [Flags] internal enum Has
        {
            Known = 1, Aura = 2, CostAura = 4, StartOfTurn = 8, EndOfTurn = 16, AfterWalk = 32, Announced = 64, Played = 128, Replaces = 256,
            Shields = 512, SeesDamage = 1024, Standing = 2048, Enters = 4096, Deaths = 8192, Draws = 16384, Wall = 32768, Curse = 65536,
        }
        Has has;
        internal Has Marks => has != 0 ? has : has = Has.Known
            | (Aura != null ? Has.Aura : 0) | (CostAura != null ? Has.CostAura : 0) | (OnStartOfTurn != null ? Has.StartOfTurn : 0) | (OnEndOfTurn != null ? Has.EndOfTurn : 0)
            | (OnAfterWalk != null ? Has.AfterWalk : 0) | (OnCardAnnounced != null ? Has.Announced : 0) | (OnCardPlayed != null ? Has.Played : 0)
            | (ReplaceEntering != null ? Has.Replaces : 0) | (ModifyDamage != null ? Has.Shields : 0) | (OnAnyDamage != null ? Has.SeesDamage : 0)
            | (StandingArmor != null ? Has.Standing : 0) | (OnAllyEnter != null || OnAnyEnter != null || Counts ? Has.Enters : 0)
            | (OnKill != null || OnAnyDeath != null || SeesFallen ? Has.Deaths : 0) | (OnDraw != null ? Has.Draws : 0)
            | (Keywords.Contains("wall") ? Has.Wall : 0) | (Tags.Contains("curse") ? Has.Curse : 0);
        internal bool IsWall => (Marks & Has.Wall) != 0;
        internal bool IsCurse => (Marks & Has.Curse) != 0;

        // ---- target of a spell, or of a minion's APPEARANCE

        /// <summary>null, or: minion, ally, enemy, dofus, enemy_dofus, ally_dofus, any (a minion or an enemy
        /// Dofus), row, cell (an empty playable cell).</summary>
        public string Target;
        /// <summary>Instead of Target: the list itself.</summary>
        public Func<Game, int, List<Target>> TargetsFrom;
        public Func<Game, int, Minion, bool> TargetFilter;
        /// <summary>What the game lets this card point at, first and second: codes of Game.Aimed, 0 for nothing.</summary>
        public int Aim, Aim2;
        /// <summary>Unplayable without a legal target. Default: true for spells, false for minions.</summary>
        public bool TargetRequired;

        // ---- effects

        /// <summary>The spell's effect, or the APPEARANCE of a minion.</summary>
        public Action<Game, PlayCtx> OnPlay;
        /// <summary>(game, me, killer): `me` has left the board; Col and Row still say where it was.</summary>
        public Action<Game, Minion, Source> OnDeath;
        /// <summary>OnDeath comes of its card reaching the discard pile: after all that answers the death.</summary>
        public bool Rests;
        /// <summary>OnAllyEnter only changes itself, once more for a minion that comes in place of another.</summary>
        public bool Counts;
        /// <summary>What it does when it comes is told before what it gives the others.</summary>
        public bool ActsFirst;
        /// <summary>OnAllyEnter answers after the APPEARANCE of a minion that is played.</summary>
        public bool AnswersLast;
        /// <summary>`me` leaves the board, dead or not.</summary>
        public Action<Game, Minion> OnLeave;
        /// <summary>END OF TURN of the owner, before the walk.</summary>
        public Action<Game, Minion> OnEndOfTurn;
        /// <summary>START OF TURN of the owner, after the draw.</summary>
        public Action<Game, Minion> OnStartOfTurn;
        public Action<Game, Minion> OnAfterWalk;
        /// <summary>(game, me, amount, source): also for the hit that kills.</summary>
        public Action<Game, Minion, int, Source> OnDamage;
        /// <summary>(game, me, victim)</summary>
        public Action<Game, Minion, Minion> OnKill;
        /// <summary>(game, me, entering, how): how is "play", "summon" or "transform".</summary>
        public Action<Game, Minion, Minion, string> OnAllyEnter, OnAnyEnter;
        /// <summary>(game, me, dead, killer)</summary>
        public Action<Game, Minion, Minion, Source> OnAnyDeath;
        /// <summary>OnAnyDeath also answers the deaths of those that fall together with it, OnAnyHeal the heals its own death brings.</summary>
        public bool SeesFallen;
        /// <summary>(game, me, damaged, amount, source)</summary>
        public Action<Game, Minion, Minion, int, Source> OnAnyDamage;
        /// <summary>(game, me, returned, player): a minion went from the board back to a player's hand.</summary>
        public Action<Game, Minion, Minion, int> OnAnyReturn;
        /// <summary>(game, me, side, by): player `by` collected or destroyed a prism of `side`'s column.</summary>
        public Action<Game, Minion, int, int> OnPrismGone;
        /// <summary>(game, me): AR it has as long as something is true; given and taken back as that changes.</summary>
        public Func<Game, Minion, int> StandingArmor;
        /// <summary>(game, me, player): a card was drawn, or fetched from the deck.</summary>
        public Action<Game, Minion, int> OnDraw;
        /// <summary>A card is about to be paid and played.</summary>
        public Action<Game, Minion, int, CardDef> OnCardAnnounced;
        /// <summary>Any card was played, after its effect.</summary>
        public Action<Game, Minion, PlayCtx> OnCardPlayed;
        /// <summary>(game, player, card): the card just arrived in a hand.</summary>
        public Action<Game, int, Card> OnAddToHand;
        /// <summary>(game, me, other): what `other` gets while `me` is in play, or null.</summary>
        public Func<Game, Minion, Minion, Bonus> Aura;
        /// <summary>The player may point at any cell; TargetsFrom gives those worth thinking about.</summary>
        public bool AnyCell;
        /// <summary>It points at the free cell where it puts something. A minion never means its own.</summary>
        public bool Puts;
        /// <summary>What the minion gives itself from the state of the board, or null.</summary>
        public Func<Game, Minion, Bonus> SelfAura;
        /// <summary>(game, me, player, card, cost) -> cost</summary>
        public Func<Game, Minion, int, CardDef, int, int> CostAura;
        /// <summary>(game, player, cost) -> this card's own cost in hand.</summary>
        public Func<Game, int, int, int> DynamicCost;
        public Func<Game, int, bool> CanPlay;
        /// <summary>Cards of its player's discard pile banished to play it.</summary>
        public int PileCost;
        /// <summary>That many cards of the own discard pile are banished as it is played, before anything else.</summary>
        public int Banishes;
        /// <summary>What it takes from its player besides the cost, before it is on the board.</summary>
        public Action<Game, int> OnPaid;
        /// <summary>Replaces the legal summoning cells.</summary>
        public Func<Game, int, List<Cell>> Cells;
        /// <summary>(game, me, owner, name, how): the card that enters play instead of `name`, or null.</summary>
        public Func<Game, Minion, int, string, string, string> ReplaceEntering;
        /// <summary>(game, me, target, amount, source) -> amount, before damage to any minion.</summary>
        public Func<Game, Minion, Minion, int, Source, int> ModifyDamage;
        /// <summary>(game, me, owner, row, amount, source)</summary>
        public Action<Game, Minion, int, int, int, Source> OnDofusDamage;
        /// <summary>(game, me, owner, row): `me` destroyed a Dofus with its attack; true when it left the board itself.</summary>
        public Func<Game, Minion, int, int, bool> OnDestroyDofus;
        /// <summary>(game, me, healed, amount)</summary>
        public Action<Game, Minion, Minion, int> OnAnyHeal;
        /// <summary>RALLYING: (game, me, the ally reached) and (game, me, the ally that came).</summary>
        public Action<Game, Minion, Minion> OnRally, OnRallied;
        /// <summary>For a card on a Dofus: the end of each turn of the player who put it there.</summary>
        public Action<Game, int, int> OnDofusEndOfTurn;
        /// <summary>For a card in hand: (game, player, card, dead).</summary>
        public Action<Game, int, Card, Minion> OnHandDeath;
        /// <summary>`me` just struck a minion or a Dofus, before deaths are resolved.</summary>
        public Action<Game, Minion, Aim> OnAttack;
        /// <summary>(game, me, player, n): n cards lost to a full hand.</summary>
        public Action<Game, Minion, int, int> OnCardLost;
        /// <summary>(game, me, player): a die or a coin was thrown.</summary>
        public Action<Game, Minion, int> OnThrow;
        /// <summary>For a card in hand: (game, holder, card, player).</summary>
        public Action<Game, int, Card, int> OnHandThrow;
        /// <summary>For a card named in a minion's Counters["attached"]: (game, minion, old, new).</summary>
        public Action<Game, Minion, Cell, Cell> OnCarrierMoved;
        public Action<Game, Minion> OnCarrierTurnEnd;
        /// <summary>It can be held this many turns of its player (0: for ever). Then OnTimeUp, and the card is gone.</summary>
        public int Turns;
        public Action<Game, int, Card> OnTimeUp;

        /// <summary>A spell.</summary>
        public CardDef(string name, int cost) { Name = name; Cost = cost; Life = 1; TargetRequired = true; }

        /// <summary>A minion.</summary>
        public CardDef(string name, int cost, int attack, int life, int mp = 3)
        {
            Name = name; Cost = cost; Attack = attack; Life = life; Mp = mp; IsMinion = true;
        }

        static readonly System.Reflection.FieldInfo[] effects = Array.FindAll(typeof(CardDef).GetFields(),
            f => typeof(Delegate).IsAssignableFrom(f.FieldType) && f.Name != nameof(TargetsFrom) && f.Name != nameof(TargetFilter));

        /// <summary>The card does something besides its numbers and keywords.</summary>
        public bool HasEffect => Array.Exists(effects, f => f.GetValue(this) != null);

        public override string ToString() => Name;
    }

    /// <summary>
    /// What happens when a minion arrives on a cell with this object: (game, object, minion) -> true
    /// to keep the object there.
    /// </summary>
    public delegate bool ObjectEnter(Game game, GroundObject obj, Minion m);

    /// <summary>What a file of cards gives to the registry.</summary>
    public sealed class CardSet
    {
        public string Name;
        public readonly List<CardDef> Cards = new List<CardDef>();
        public readonly Dictionary<string, ObjectEnter> Objects = new Dictionary<string, ObjectEnter>();
        /// <summary>Where these cards differ from the game, or how a rule was read from recorded matches.</summary>
        public string[] Notes = new string[0];
    }
}
