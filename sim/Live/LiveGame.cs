#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Live
{
    using Json = Dictionary<string, object>;

    /// <summary>
    /// The simulator's match, telling a real Krosmaga client what happens.
    ///
    /// The client keeps its own copy of the match and only changes it through the server's events. So
    /// LiveGame keeps a picture of what the client was told, and Sync() emits the events that turn the
    /// picture into the simulator's current state. The overridden methods below only add the structure
    /// that the client animates (fights, deaths, prisms, transformations, dice); a change nobody
    /// announced is still caught by the next Sync().
    ///
    /// Ids: deck cards 2-91, Dofus 92-101, then prisms, minions and new cards from the engine's counter.
    /// Columns, rows and player numbers are the protocol's own.
    /// </summary>
    public sealed partial class LiveGame : Game
    {
        const string NS = "Ankama.OMG.Games.";
        internal const string Init = NS + "GamesInitPublicProtocol.", Playing = NS + "GamesPlayingPublicProtocol.", Public = NS + "GamesPublicProtocol.";
        const int NOWHERE = 0, HAND = 1, DECK = 2, GRAVE = 3, BOARD = 7;       // where a card is, for CARD_MOVED
        const int FIRST_DOFUS = 92, TURN_MS = 75000, WALL = 17, STUNNED = 18;
        static readonly (int Card, int Type)[] realDofus = { (43, 5), (58, 2), (578, 4) };
        static readonly (string Keyword, int Id)[] properties =
            { ("untargetable", 0), ("first_strike", 3), ("shield", 4), ("piercing", 21), ("irremovable", 36), ("rallying", 38),
              ("necro", 41), ("returns_on_death", 13), ("heals_hurt", 14), ("prisms_twice", 28), ("prisms_off", 35) };
        /// <summary>Cards whose cost goes on to take all the AP left, before they do anything else.</summary>
        static readonly HashSet<string> paysAll = new HashSet<string> { "Desynchronization", "Hour of Glory", "Frostbite" };
        /// <summary>Cards that move a minion without crossing the cells between (recorded).</summary>
        static readonly HashSet<string> teleports = new HashSet<string>
            { "Azraoul", "Feline Leap", "Marline", "Guy", "Light Speed", "Teleportation", "Jump", "Luvav Slice", "Fumfamfim", "Jypp", "Ush", "Chaferfu" };
        const int PAYS_WITH_PILE = 29;                                         // on a player, not on a minion
        // the events that the server never gives a "triggerer"
        static readonly HashSet<string> noTrigger = new HashSet<string>
        {
            "A_P_RESERVE_MODIFIED", "CARD_MOVED", "DICE_THROW", "DYNAMIC_CARD_VALUES", "PHORZERKER_TRANSFORMATION", "FIGHT_OBJECT_MOVED", "FIGHT_OBJECT_TRANSFORMED", "HAND_FULL",
            "NEW_A_O_E", "NEW_SUMMON", "PLAYER_CARD_COST_MODIFIED", "PROPERTY_APPLIED", "PROPERTY_UNAPPLIED", "RESISTANCE",
            "SEED_RESERVE_MODIFIED", "SHOOTER_RANGE", "SPAWN_AREA_EXPANDED", "SUMMONING_CHANGED_TEAM",
        };

        /// <summary>The client's player number. The other side's hidden cards are never named to it.</summary>
        public readonly int Human;
        /// <summary>Events are only made once the match has started.</summary>
        public bool Started { get; private set; }

        /// <summary>Messages (type, content) not sent yet.</summary>
        internal List<(string Type, Json Body)> Outbox = new List<(string, Json)>();

        /// <summary>The card that causes events: its instance, its trading card, the object it acts through.</summary>
        sealed class Cause { public int Instance, Trading; public int? Trigger; }

        // the message being built
        List<object> events;                                             // null: none is open
        int nextId, root;
        List<int?> parents = new List<int?> { null };
        List<Cause> causes = new List<Cause> { null };
        readonly Dictionary<int, int> last = new Dictionary<int, int>(), hurt = new Dictionary<int, int>(), rested = new Dictionary<int, int>();      // object -> its latest move, damage event, the move of its card when it left
        readonly Dictionary<Cell, int> transformed = new Dictionary<Cell, int>();

        sealed class Hit { public Minion Minion; public int DofusOwner = -1, DofusRow; public int Source; }
        sealed class FightPair { public int? Under; public Dictionary<(int, int), int?> Attacks = new Dictionary<(int, int), int?>(); }
        sealed class Leaving { public int Uid; public int? Event; }
        Hit hit;
        FightPair pair, fight;                                           // fight: also while a bodyguard steps in
        Minion advancing;
        string move = "WALK";
        bool transforming;
        int mergedCard;                                  // the card of the minion that two are merging into
        Card played;                                                     // the minion card entering now
        Leaving back;                                                    // a minion's card on its way to a hand or a deck
        (int Uid, string Name)? kept;
        Json turnTold;                                   // the last StartOfTurnEvent
        int turnAp = -1, apBefore, modifier, ability;
        bool finished;
        readonly Dictionary<int, int> tradingOf = new Dictionary<int, int>();        // card instance -> trading card, when the deck names an exact one
        readonly Dictionary<int, int> cardOf = new Dictionary<int, int>();           // minion -> its card instance
        Dictionary<int, string>[] deckNames;
        readonly (int Card, int Type)[][] dofusType = new (int, int)[2][];

        sealed class SeenMinion { public bool Buried, Returns; public int Uid, CardUid, Owner, Attack, Life, Armor, Mp, Range, Resistance; public string Card; public Cell At; public HashSet<int> Props = new HashSet<int>(); public (int Object, int Event, int Card) First; public bool Joined, Limited, Fresh; public Dictionary<(int, Stat), int> Shares = new Dictionary<(int, Stat), int>(); public int Entered, Standing, LessMp, LentMp, Boost, Poison, Guards, Shields; public List<(int Id, char Kind)> Abilities; }
        sealed class SeenObject { public Cell At; public int Object, Instance, Owner; public string Name; public bool Replaced, Sharp; }
        sealed class SeenDofus { public int Life = DOFUS_LIFE, NecroCard, NecroCount; public bool Revealed, Destroyed, Shield, Armed, Guarded; public int Row, Tied; }

        /// <summary>What the client knows.</summary>
        sealed class Picture
        {
            public bool[] PaysWithPile = { false, false };
            public int[] Ap = { 0, 0 }, Reserve = { 0, 0 }, Seeds = { 0, 0 }, Zone = { 1, 1 };
            public List<(int Uid, string Name)>[] Hand = { new List<(int, string)>(), new List<(int, string)>() };
            public List<(int Uid, string Name)>[] Grave = { new List<(int, string)>(), new List<(int, string)>() };
            public HashSet<int>[] Deck = { new HashSet<int>(), new HashSet<int>() };
            public List<SeenMinion> Minions = new List<SeenMinion>();
            public Dictionary<(int Player, int Row), (int Object, int Instance)> Prisms = new Dictionary<(int, int), (int, int)>();
            public List<SeenObject> Objects = new List<SeenObject>();
            public SeenDofus[][] Dofus = { Row(), Row() };
            public Dictionary<int, int> Cost = new Dictionary<int, int>();           // the human's hand: the cost shown
            public Dictionary<int, int> Counter = new Dictionary<int, int>();   // turns left of cards in hand
            static SeenDofus[] Row() => Enumerable.Range(0, ROWS).Select(r => new SeenDofus { Row = r }).ToArray();
            public SeenMinion Minion(int uid) => Minions.Find(m => m.Uid == uid);
            public SeenObject Object(Cell at) => Objects.Find(o => o.At == at);
        }
        readonly Picture seen = new Picture();
        readonly Dictionary<int, int> came = new Dictionary<int, int>();       // card -> the event that brought it to a hand, in this message
        readonly HashSet<int> throws = new HashSet<int>();                     // the dice of this message
        int scope;                                       // the parents that do not belong to the acting card
        (int Card, int Event) restedCard;                // the last card of a minion that went to a discard pile
        int onto;                                        // the minion the one being played is aimed at, 0: none
        int? aimed;                                      // what the spell being played is aimed at
        int planted;                                     // the card of the Seed being planted, for its ground object

        /// <summary>humanIds: the trading cards of the client's deck, to show it its own versions.</summary>
        public LiveGame(IEnumerable<string> deck0, IEnumerable<string> deck1, int human, ulong seed, IEnumerable<int> humanIds = null) : base(deck0, deck1, seed)
        {
            Human = human;
            foreach (var c in Players.SelectMany(p => p.Hand.Concat(p.Deck))) c.Uid++;      // the server starts with 2, and a recording is read so
            uid = FIRST_DOFUS + 2 * ROWS;
            for (int p = 0; p < 2; p++)
            {
                var kinds = realDofus.ToList();
                Rng.Shuffle(kinds);
                dofusType[p] = Dofus[p].Select(d => d.Real ? kinds.TakeAt(kinds.Count - 1) : (0, 0)).ToArray();
            }
            var pool = (humanIds ?? new int[0]).GroupBy(i => i).SelectMany(g => g).ToList();
            foreach (var c in Players[human].Hand.Concat(Players[human].Deck))
            {
                int i = pool.FindIndex(id => Registry.NameOf(id) == c.Name);
                if (i >= 0) tradingOf[c.Uid] = pool.TakeAt(i);
            }
        }

        /// <summary>A match taken over in the middle, for a client that knows all of it: `krosplus sim check` compares what this
        /// says with what the server said. cards: the instances of the minions' cards, by minion.</summary>
        public LiveGame(Game at, ulong seed, int human, IReadOnlyDictionary<int, int> cards, IReadOnlyDictionary<int, int> wallMp = null,
            IReadOnlyDictionary<int, int> came = null, IReadOnlyDictionary<Cell, int> laid = null)
        {
            at.CopyInto(this, seed);
            Human = human;
            Started = true;
            if (came != null) foreach (var (m, id) in came) age[m] = id;
            deckNames = new Dictionary<int, string>[2];
            for (int p = 0; p < 2; p++)
            {
                var pl = Players[p];
                dofusType[p] = Dofus[p].OrderBy(d => d.Home).Select(d => d.Real ? realDofus[0] : (0, 0)).ToArray();
                seen.PaysWithPile[p] = PaysWithPile(p);
                (seen.Ap[p], seen.Reserve[p], seen.Seeds[p], seen.Zone[p]) = (pl.Ap, TurnId == 1 && p == 1 ? 0 : pl.Reserve, pl.Seeds, ZoneWidth(p));
                seen.Hand[p] = pl.Hand.Select(c => (c.Uid, c.Name)).ToList();
                seen.Deck[p] = pl.Deck.Select(c => c.Uid).ToHashSet();
                seen.Grave[p] = pl.Discard.Where(n => !Def(n).Token).Select(n => (++uid, n)).ToList();
                deckNames[p] = pl.Deck.ToDictionary(c => c.Uid, c => c.Name);
                foreach (var c in pl.Hand) if (c.Def.Turns > 0) seen.Counter[c.Uid] = c.Def.Turns - c.Held;
                for (int r = 0; r < ROWS; r++)
                {
                    if (Prisms[p][r])
                    {
                        seen.Prisms[(p, r)] = (++uid, ++uid);
                        if (laid != null && laid.TryGetValue(new Cell(SummonCol(p), r), out int id)) age[seen.Prisms[(p, r)].Object] = id;
                    }
                    var (d, s) = (Dofus[p][r], seen.Dofus[p][Dofus[p][r].Home]);
                    (s.Row, s.Life, s.Revealed, s.Destroyed, s.Shield, s.Armed, s.Guarded) = (r, d.Life, d.Revealed, d.Destroyed, d.Counters.On("shield"), Armed(d), DofusGuarded(p, r));
                    s.Tied = d.Counters.Int("blood_tie");
                    if (d.Attached.Any(a => a.Name == NECRO)) (s.NecroCard, s.NecroCount) = (++uid, d.Counters.Int("necronomigore", 6));
                }
            }
            foreach (var c in Players[human].Hand) seen.Cost[c.Uid] = CostOf(human, c);
            foreach (var (cell, o) in Objects.Items())
            {
                seen.Objects.Add(new SeenObject { At = cell, Object = ++uid, Instance = ++uid, Name = o.Name, Owner = o.Owner, Sharp = o.Name == "Seed" && InPlay("sharp_seeds", o.Owner) });
                if (laid != null && laid.TryGetValue(cell, out int id)) age[seen.Objects[seen.Objects.Count - 1].Object] = id;
            }
            foreach (var m in Minions)
            {
                int card = cardOf[m.Uid] = cards.TryGetValue(m.Uid, out int c) ? c : ++uid;
                seen.Minions.Add(new SeenMinion
                {
                    Uid = m.Uid, Card = m.Card, CardUid = card, Owner = m.Owner, At = m.Cell, Attack = AttackOf(m), Life = m.Life, Armor = m.Armor, Mp = IsWall(m) && wallMp != null && wallMp.TryGetValue(m.Uid, out int w) ? w : CountedMp(m), LentMp = Math.Max(0, Math.Min(LentMp(m), (IsWall(m) && wallMp != null && wallMp.TryGetValue(m.Uid, out w) ? w : CountedMp(m)) - m.Mp)), Entered = m.EnteredTurn, Boost = HitBoost(m), Poison = Poisons(m), Guards = Guarded(m),
                    Range = RangeOf(m), Resistance = ResistanceOf(m), Props = PropertiesOf(m), Joined = m.Joined != null, Limited = true,
                    LessMp = IsWall(m) && wallMp != null && wallMp.TryGetValue(m.Uid, out w) ? Math.Min(0, w - m.Mp) : 0,
                    Abilities = m.Silenced ? new List<(int, char)>() : Abilities.Of(Registry.IdOf(m.Card), m.Def).Where(char.IsUpper).Select(k => (++ability, k)).ToList(),
                    Standing = m.Counters.Int("standing"), Buried = HasKw(m, "buried"), Returns = m.Carries("returns_on_death"), Shields = m.Card == "Joris#2" && !m.Silenced ? ++ability : 0,
                });
                foreach (var key in shared) Share(m, seen.Minions[seen.Minions.Count - 1], key);
            }
        }

        /// <summary>What the client calls each object now, and what it is: "P0 Barry 3,1".</summary>
        public Dictionary<int, string> ObjectNames()
        {
            var names = seen.Minions.ToDictionary(m => m.Uid, m => ObjectName(m.Owner, m.Card, m.At));
            foreach (var ((p, r), o) in seen.Prisms) names[o.Object] = ObjectName(p, "Prism", new Cell(SummonCol(p), r));
            foreach (var o in seen.Objects) names[o.Object] = ObjectName(o.Owner, o.Name, o.At);
            return names;
        }
        public static string ObjectName(int owner, string name, Cell at) => $"P{owner} {(name.EndsWith(" Prism") ? "Prism" : Registry.Plain(name).Replace(" Token", ""))} {at.Col},{at.Row}";

        // ---- messages ------------------------------------------------------------------------

        static Json Of(params (string Key, object Value)[] fields)
        {
            var o = new Json();
            foreach (var (k, v) in fields) o[k] = v;
            return o;
        }
        static Json At(Cell c) => Of(("x", c.Col), ("y", c.Row));
        static Json Change(int before, int after) => Of(("valueBefore", before), ("modification", after - before), ("valueAfter", after));

        internal void Send(string type, params (string, object)[] body) => Outbox.Add((type, Of(body)));

        int? Parent => parents[parents.Count - 1];

        /// <summary>Add an event to the current message, under the current one. Returns its id.</summary>
        int Emit(string type, params (string, object)[] fields) => Emit(type, Parent, false, fields);

        /// <summary>plain: no cause, for the game's own steps rather than a card's effect.</summary>
        int moves;                                       // how many moves and fights were told
        (int Uid, int Why, int Moves, Json Event) run;   // the last move
        bool searching;                                  // cards are looked for in the deck
        readonly HashSet<int> allLeaving = new HashSet<int>();
        public override IDisposable AllLeaving(List<Minion> minions)
        {
            Sync();
            foreach (var m in minions) allLeaving.Add(m.Uid);
            return new Undo(() => { Sync(); allLeaving.Clear(); });
        }
        public override Card TakeFromDeck(int p, Func<CardDef, bool> pred)
        {
            Sync();
            searching = true;
            try { var c = base.TakeFromDeck(p, pred); Sync(); return c; } finally { searching = false; }
        }
        readonly HashSet<int> milled = new HashSet<int>();           // cards that go straight to the discard pile, whatever the hand holds
        public override void Mill(int p, int n)
        {
            milled.UnionWith(Enumerable.Reverse(Players[p].Deck).Take(n).Select(c => c.Uid));
            base.Mill(p, n);
        }
        protected override void Healed() => Sync();

        int Emit(string type, int? parent, bool plain, params (string Key, object Value)[] fields)
        {
            if (events == null) throw new InvalidOperationException(type + " outside a message");
            if (losing == 0) Burn();
            int id = nextId++;
            if (type == "FIGHT_OBJECT_MOVED" || type == "FIGHT_STARTED" || type == "CARD_TO_BE_PLAYED") moves++;
            var e = Of(("eventType", type), ("id", id));
            if (parent != null) e["parentId"] = parent.Value;
            var cause = causes[causes.Count - 1];
            if (cause != null && !plain)
            {
                e["relatedCardInstance"] = cause.Instance;
                e["relatedTradingCardId"] = cause.Trading;
                if (cause.Trigger != null && !noTrigger.Contains(type)) e["triggerer"] = cause.Trigger.Value;
            }
            foreach (var (k, v) in fields) e[k] = v;
            Needs.Complete(e);
            events.Add(e);
            return id;
        }

        int Open(string type, int firstId, params (string, object)[] fields)
        {
            if (events != null) throw new InvalidOperationException("a message is already open");
            events = new List<object>();
            nextId = firstId;
            parents = new List<int?> { null };
            causes = new List<Cause> { null };
            last.Clear(); joinedAt.Clear(); fell.Clear(); came.Clear(); hurt.Clear(); unanswered.Clear(); healed.Clear(); born.Clear(); gone.Clear(); shown.Clear(); burning.Clear(); foreach (var gone in passing) gone.Clear(); rested.Clear(); throws.Clear(); transformed.Clear(); wounded.Clear(); woundOf.Clear(); killOf.Clear(); laid.Clear(); attackOf.Clear(); massBorn = 0; givers.Clear(); lastBlow = 0; awaited = 0; asked.Clear();
            scope = 0; seenEntry = 0; veiled = false;
            int id = Emit(type, new (string, object)[] { ("int1", root++) }.Concat(fields).ToArray());
            parents = new List<int?> { id };
            return id;
        }

        void Close()
        {
            if (events == null) return;
            Burn();
            Sync(true);
            Send(Playing + "GameEventsEvent", ("events", events));
            events = null;
        }

        sealed class Undo : IDisposable
        {
            readonly Action undo;
            public Undo(Action a) { undo = a; }
            public void Dispose() => undo();
        }

        /// <summary>The events made inside are children of `id`.</summary>
        IDisposable Under(int? id)
        {
            parents.Add(id);
            int depth = parents.Count;
            return new Undo(() => { if (events != null && parents.Count >= depth) parents.RemoveRange(depth - 1, parents.Count - depth + 1); });
        }

        /// <summary>The events made inside are caused by a card.</summary>
        IDisposable Because(Cause cause)
        {
            var (h, p, a) = (hit, pair, advancing);
            hit = null; pair = null; advancing = null;
            causes.Add(cause);
            return new Undo(() => { causes.RemoveAt(causes.Count - 1); hit = h; pair = p; advancing = a; });
        }

        IDisposable Moving(string how)
        {
            Sync();
            string saved = move;
            move = how;
            return new Undo(() => { Sync(); move = saved; });
        }

        protected override IDisposable Acting(Minion m)
        {
            base.Acting(m);
            if (events == null) return null;
            // What younger ones count is told after it.
            int saved = limit;
            if (!(m.Dead && m.Def.Rests)) limit = Math.Min(limit, Age(m.Uid));
            Sync();
            var because = Because(cardOf.TryGetValue(m.Uid, out int c) ? new Cause { Instance = c, Trading = TradingId(c, m.Card), Trigger = m.Uid } : null);
            var (outer, depth) = (scope, parents.Count);
            if (depth == 1 && m.Card == "Cammy Kazzy" && seenEntry != 0) parents.Add(seenEntry);           // it answers the minion, not the card
            if (m.Dead && m.Def.Rests && rested.TryGetValue(m.Uid, out int card)) parents.Add(card);
            scope = depth;
            return new Undo(() =>
            {
                Sync();
                because.Dispose();
                limit = saved;
                scope = outer;
                if (events != null && parents.Count > depth) parents.RemoveRange(depth, parents.Count - depth);
            });
        }

        int TradingId(int instance, string name) => tradingOf.TryGetValue(instance, out int id) ? id : Registry.IdOf(name);
        /// <summary>Damage comes from a player only when a spell or a trap makes it.</summary>
        int? drawer;                                     // who had no card left to draw
        int shooter;                                     // the Dofus whose Sinistro shoots
        public override IDisposable Shooting(int owner, int row)
        {
            if (events == null) return null;
            Sync();
            var saved = shooter;
            shooter = DofusId(owner, row);
            Emit("SINISTRO_SHOT", ("int1", shooter));
            var (bare, alone) = (Because(null), Under(null));
            return new Undo(() => { Sync(); alone.Dispose(); bare.Dispose(); shooter = saved; });
        }

        int SourceId(Source source) => source.Minion != null ? source.Minion.Uid : shooter != 0 ? shooter
            : drawer ?? (causes[causes.Count - 1]?.Trigger is int by && by > 1 && by >= FIRST_DOFUS + 2 * ROWS ? by : SourceOwner(source));
        int DofusId(int p, int r) => FIRST_DOFUS + p * ROWS + Dofus[p][r].Home;

        // ---- turns ---------------------------------------------------------------------------

        protected override void BeginTurn(int p)
        {
            EndMessage();
            int n = Round + (p == 0 ? 1 : 0);
            if (n <= MAX_ROUNDS)
            {
                int ap = Math.Min(n, MAX_AP);
                apBefore = Math.Min(n - 1, MAX_AP);
                Send(Playing + "StartOfTurnEvent", ("turn", n), ("playerIndex", p), ("realActionPoints", ap), ("maxActionPointsForTurn", ap));
                turnTold = Outbox[Outbox.Count - 1].Body;
                Open("TURN_STARTED", 0, ("int2", p), ("int3", TURN_MS));
                seen.Ap[1 - p] = Players[1 - p].Ap;
                turnAp = p;
                awake = false;
            }
            base.BeginTurn(p);
            if (events == null) return;
            Sync(true);
            if (Phase == "play") Emit("TURN_STARTED_READY", Parent, true, ("int1", p));
            Close();
        }

        void EndMessage()
        {
            if (events == null) return;
            seen.Ap[Active] = Players[Active].Ap;
            Close();
        }

        public override void EndTurn(bool beginNext = true)
        {
            if (Phase != "play") return;
            Send(Playing + "EndOfTurnEvent", ("outOfTime", false), ("playerIndex", Active));
            Open("TURN_ENDED", 0, ("int2", Active));
            base.EndTurn(beginNext);
            EndMessage();
        }

        protected override void Walk(int p)
        {
            Close();
            int id = Open("MOVEMENT_PHASE_STARTED", 0, ("int2", p));
            // the client's minions wake up when the walk is over
            dozing.UnionWith(Minions.Where(m => m.Owner == p && m.Counters.On("stun")).Select(m => m.Uid));
            using (Moving("WALK")) base.Walk(p);
            parents = new List<int?> { id };
            if (Winner == null) parents = new List<int?> { Emit("MOVEMENT_PHASE_ENDED", Parent, true, ("int1", p)) };
            Sync();
        }

        protected override void WalkOver()
        {
            dozing.Clear();
            Sync();
            // recorded: the stun of one that was woken is ended once more
            foreach (var m in Minions)
                if (events != null && m.Owner == Active && m.Counters.On("woken"))
                    using (Under(Emit("EFFECT_STOPPED"))) Emit("PROPERTY_UNAPPLIED", ("int1", m.Uid), ("int2", STUNNED));
            base.WalkOver();
        }

        public override void UseReserve(int p)
        {
            Open("A_P_RESERVE_USED", 1, ("int2", p), ("int3", p));
            parents = new List<int?> { null };               // as recorded: the AP gained stand beside it
            seen.Reserve[p] = 0;
            base.UseReserve(p);
            Close();
        }

        public override void Act(GameAction action, IEnumerable<int> choices = null)
        {
            base.Act(action, choices);
            SendResult();
        }

        public override void Concede(int p)
        {
            base.Concede(p);
            SendResult();
        }

        /// <summary>The last message, once.</summary>
        void SendResult()
        {
            if (Phase != "over" || finished) return;
            EndMessage();
            finished = true;
            if (Winner == DRAW) Send(Public + "GameFinishedEvent", ("result", "DRAW"), ("reason", "DOFUS_DESTROYED"));
            else
                Send(Public + "GameFinishedEvent", ("result", "WIN_LOSE"), ("winnerPlayer", Winner.Value), ("looserPlayer", 1 - Winner.Value),
                     ("reason", WinReason == "PLAYER_RESIGN" ? "PLAYER_RESIGN" : "DOFUS_DESTROYED"));
        }

        // ---- playing a card ------------------------------------------------------------------

        Json Location(int p, Target t)
        {
            if (t.IsNone) return Of(("locType", p == 1 ? "SECOND_PLAYER_GOD" : "FIRST_PLAYER_GOD"));
            var at = t.Kind == 'm' ? MinionByUid(t.A).Cell : t.Kind == 'd' ? new Cell(DofusCol(t.A), t.B) : t.Kind == 'r' ? new Cell(SummonCol(p), t.A) : new Cell(t.A, t.B);
            return Of(("locType", "CELL"), ("cell", At(at)));
        }

        /// <summary>What a spell is played on: a whole row or column is told as such.</summary>
        Json Spot(int p, CardDef d, Target t) =>
            t.Kind == 'r' ? Of(("locType", "ROW"), ("rowIndex", t.A))
            : d.Aim == 125 && !t.IsNone ? Of(("locType", "COLUMN"), ("columnIndex", t.Kind == 'm' ? MinionByUid(t.A).Col : t.A)) : Location(p, t);

        Json playing;                                    // the announcement of the spell in play

        /// <summary>The client draws a spell with two targets from both, so the second one belongs to the announcement.</summary>
        public override void SecondPlace(Cell cell)
        {
            if (playing != null && !playing.ContainsKey("location2")) playing["location2"] = Of(("locType", "CELL"), ("cell", At(cell)));
        }

        protected override void Play(int p, GameAction action)
        {
            CheckPlay(p, action);                            // before anything is announced
            var pl = Players[p];
            var c = action.IsSeed ? new Card("Seed", ++uid) : pl.Hand[action.Hand];      // a Seed becomes a card when it is planted
            int tid = TradingId(c.Uid, c.Name), cost = CostOf(p, c);
            bool minion = c.Def.IsMinion;
            var fields = new List<(string, object)> { ("triggerer", p), ("int2", p), ("int3", c.Uid), ("uint1", tid),
                ("location1", minion ? Location(p, Target.At(action.Cell)) : Spot(p, c.Def, action.Target)) };
            if (!Pointed.IsNone) fields.Add(("location2", Of(("locType", "CELL"), ("cell", At(Pointed)))));
            else if (minion && !action.Target.IsNone) fields.Add(("location2", Location(p, action.Target)));
            else if (minion && action.Reveal >= 0) fields.Add(("location2", Location(p, Target.Dofus(p, action.Reveal))));
            int id = Open("CARD_TO_BE_PLAYED", 0, fields.ToArray());
            playing = minion ? null : (Json)events[events.Count - 1];
            nextId = 2;
            int ap = pl.Ap, seeds = pl.Seeds;
            void Pay()
            {
            if (!PaysWithPile(p))
            {
                Emit("ACTION_POINTS_USED", ("int1", p), ("valueModification1", Change(ap, ap - cost)));
                seen.Ap[p] = ap - cost;
            }
            foreach (var g in Enumerable.Reverse(seen.Grave[p]).ToList())           // the last first
                if (seen.Grave[p].Count(x => x.Name == g.Name) > pl.Discard.Count(n => n == g.Name)) { seen.Grave[p].Remove(g); CardMoved(p, g.Uid, GRAVE, NOWHERE, g.Name); }
            if (c.Name is "Rollback" or "Xelor's Sandglass")
            {
                Emit("A_P_RESERVE_USED", ("int1", 0), ("int2", p), ("int3", p));
                seen.Reserve[p] = 0;
            }
            if (c.Def.OnPaid != null)
            {
                if (pl.Reserve != seen.Reserve[p]) Emit("A_P_RESERVE_MODIFIED", ("int1", p), ("valueModification1", Change(seen.Reserve[p], pl.Reserve)));
                if (pl.Ap != seen.Ap[p]) Emit("ACTION_POINTS_USED", ("int1", p), ("valueModification1", Change(seen.Ap[p], pl.Ap)));
                (seen.Reserve[p], seen.Ap[p]) = (pl.Reserve, pl.Ap);
            }
            if (action.IsSeed)
            {
                Emit("SEED_RESERVE_MODIFIED", ("int1", p), ("valueModification1", Change(seeds, seeds - 1)));
                seen.Seeds[p] = seeds - 1;
                planted = c.Uid;
            }
            else
            {
                seen.Hand[p].RemoveAll(x => x.Uid == c.Uid);
                if (paysAll.Contains(c.Name) && ap > cost)
                {
                    Emit("ACTION_POINTS_USED", ("int1", p), ("valueModification1", Change(ap - cost, 0)));
                    seen.Ap[p] = 0;
                }
                int to = minion || c.Name is "Pile of Bones" or "Glyph" or "Bomb" ? BOARD : c.Def.Token ? NOWHERE : GRAVE;
                if (to == GRAVE) seen.Grave[p].Add((c.Uid, c.Name));
                if (to == GRAVE && Banishing) Passes(p, c.Name);
                CardMoved(p, c.Uid, HAND, to, c.Name);
            }
            }
            pay = () => { using (Because(null)) using (Under(id)) Pay(); };
            if (c.Name is "Pile of Bones" or "Glyph" or "Bomb") planted = c.Uid;
            causes = new List<Cause> { minion || action.IsSeed ? null : new Cause { Instance = c.Uid, Trading = tid, Trigger = p } };
            played = minion ? c : null;
            resolving = c.Uid;
            paying = p;
            onto = minion && action.Target.Kind == 'm' ? action.Target.A : 0;
            aimed = minion || action.Target.Kind != 'm' && action.Target.Kind != 'd' ? (int?)null
                : action.Target.Kind == 'm' ? action.Target.A : DofusId(action.Target.A, action.Target.B);
            try { base.Play(p, action); } finally { paying = -1; }
            played = null;
            (actsFirst, running) = (0, 0);
            if (c.Name == "Moribund" && action.Target.Kind == 'm' && events != null && seen.Minion(action.Target.A) is SeenMinion host && host.Abilities != null) ShowAbility(host, 'S', id);
            aimed = null;
            Sync(true);
            resolving = 0;
            parents = new List<int?> { id };
            causes = new List<Cause> { null };
            int done = Emit("CARD_PLAYED", Parent, true, ("triggerer", p), ("int1", p), ("int2", c.Uid));
            using (Under(done))
            {
                foreach (int m in stronger)
                    using (Under(Emit("EFFECT_STOPPED"))) Emit("DAMAGE_GAINED", ("int1", m), ("valueModification1", Change(0, 0)));
                stronger.Clear();
                RunAfter();
                Sync();
            }
            if (action.IsSeed) Emit("SEED_PLANTED", Parent, true, ("int1", p));
            planted = 0;
            Close();
        }

        protected override bool PlayDone => events == null;
        readonly List<int> stronger = new List<int>();
        public override void Stronger(Minion m, int by)
        {
            if (events == null) return;
            Sync();
            stronger.Add(m.Uid);
            Emit("DAMAGE_GAINED", ("int1", m.Uid), ("valueModification1", Change(0, by)));
        }
        public override void Dry(int p)
        {
            Sync();
            if (events != null) Emit("A_P_RESERVE_MODIFIED", ("int1", p), ("valueModification1", Change(0, 0)));
        }

        bool massing;
        int firstBorn;                                   // what several newcomers get stands under the entry of the first
        protected override IDisposable Massing()
        {
            if (events == null) return null;
            Sync();
            bool saved = massing;
            massing = true;
            return new Undo(() => { massing = saved; Lent(); LentWords(); int was = limit; limit = int.MaxValue; Sync(); limit = was; massBorn = firstBorn; firstBorn = 0; });
        }

        /// <summary>What weakens or strengthens the newcomers is told before the prisms they stand on (recorded: Black Crow against Echo).</summary>
        protected override void AllStand()
        {
            if (events == null || !massing || givers.Count > 0) return;
            SyncMinions(false);                          // their entries
            massing = false;
            int was = limit;
            limit = int.MaxValue;
            int e = firstBorn;
            LentWords();
            if (e != 0) using (Under(e)) SyncValues();
            limit = was;
            massing = true;
        }

        /// <summary>As recorded: what comes while the giver is still there gets its share, and loses it when it goes.</summary>
        void Lent()
        {
            if (givers.Count == 0 || massing) return;
            var all = givers.ToList();
            givers.Clear();
            var fresh = seen.Minions.Where(s => s.Fresh && MinionByUid(s.Uid) != null).ToList();
            foreach (var (stat, type) in new[] { (Stat.Attack, "ATTACK_GAINED"), (Stat.Mp, "MOVEMENT_POINT_BOOST") })
                foreach (var g in all)
                    foreach (var s in fresh.Where(s => s.Owner == g.Owner))
                    {
                        int more = stat == Stat.Attack ? g.Attack : g.Mp, had = stat == Stat.Attack ? s.Attack : s.Mp;
                        if (more == 0) continue;
                        Emit(type, firstBorn, false, ("int1", s.Uid), ("valueModification1", Change(had, had + more)));
                        if (stat == Stat.Attack) s.Attack += more; else s.Mp += more;
                    }
            foreach (var g in all)
                if (gone.TryGetValue(g.Uid, out int e))
                    foreach (var (stat, type) in new[] { (Stat.Attack, "ATTACK_GAINED"), (Stat.Mp, "MOVEMENT_POINT_BOOST") })
                        foreach (var m in Minions.ToList())
                        {
                            int less = stat == Stat.Attack ? g.Attack : g.Mp;
                            if (less == 0 || m.Owner != g.Owner || !(seen.Minion(m.Uid) is SeenMinion s)) continue;
                            if (!s.Fresh && !(s.Shares.TryGetValue((g.Uid, stat), out int share) && share == less)) continue;
                            int had = stat == Stat.Attack ? s.Attack : s.Mp;
                            Emit(type, e, false, ("int1", m.Uid), ("valueModification1", Change(had, had - less)));
                            if (stat == Stat.Attack) s.Attack -= less; else s.Mp -= less;
                            s.Shares.Remove((g.Uid, stat));
                        }
        }
        /// <summary>The same for keywords (recorded: Toothy Arachnee, with Black Crow and with Golden Young Wild Boar): told once for all newcomers,
        /// under the first, when all have come.</summary>
        void LentWords()
        {
            if (massing) return;
            var gives = wordGivers.ToList();
            wordGivers.Clear();
            foreach (var s in seen.Minions.Where(s => s.Fresh && firstBorn != 0).OrderBy(s => s.Uid).ToList())
                if (MinionByUid(s.Uid) is Minion m && m.Asked == null && Entry(m.Uid) >= firstBorn)
                    foreach (var (word, id) in properties)
                        if (!s.Props.Contains(id) && (gives.Any(g => g.Id == id && g.Owner == m.Owner) || Lenders(m, word).Any(o => seen.Minion(o.Uid)?.Fresh == false)))
                        {
                            s.Props.Add(id);
                            Property("PROPERTY_APPLIED", firstBorn, m.Uid, id);
                        }
            foreach (var g in gives)
                if (gone.TryGetValue(g.Uid, out int e))
                    foreach (var m in Minions.Where(m => m.Owner == g.Owner).OrderBy(m => m.Uid).ToList())
                        if (seen.Minion(m.Uid) is SeenMinion s && s.Props.Contains(g.Id) && !PropertiesOf(m).Contains(g.Id))
                        {
                            s.Props.Remove(g.Id);
                            Property("PROPERTY_UNAPPLIED", e, m.Uid, g.Id);
                        }
        }
        readonly List<(int Uid, int Owner, int Id)> wordGivers = new List<(int, int, int)>();
        readonly Dictionary<int, Stack<int>> unanswered = new Dictionary<int, Stack<int>>();       // minion -> its hits that it has not answered yet
        readonly List<(int Uid, int Owner, int Attack, int Mp)> givers = new List<(int, int, int, int)>();
        int massBorn;                                    // the first of those that came together last

        readonly HashSet<int> dozing = new HashSet<int>();
        Minion arriving;
        int[] owed;                                      // attack, armor, MP and resistance of its own not told yet

        readonly Dictionary<int, int> shown = new Dictionary<int, int>();           // Dofus -> the event that showed it
        protected override IDisposable Shown(int owner, int row)
        {
            if (events == null) return null;
            veiled = false;
            Sync();
            return shown.TryGetValue(DofusId(owner, row), out int e) ? Under(e) : null;
        }

        int seenEntry;                                   // the entry of the minion being played
        int resolving;                                   // the card being played
        int paying = -1;                                 // who is paying: that player's cards and AP are told already
        Action pay;
        protected override void Paid(int p)
        {
            if (events == null) return;
            var tell = pay;
            pay = null;
            tell?.Invoke();                              // after what answers the announcement
            paying = -1;
        }

        // ---- answers -------------------------------------------------------------------------

        readonly Dictionary<int, int> healed = new Dictionary<int, int>(), born = new Dictionary<int, int>();       // minion -> its latest healing, its entry
        int full;                                        // the latest HAND_FULL
        // The cards it is about leave after what answers. One lies under the event; several of one effect stand beside it.
        List<Action<int?>> burning = new List<Action<int?>>();
        int? fullUnder;
        int fullPlayer, fullEnd, losing;                 // fullEnd: how many events there were when it was told
        Cause fullCause;

        protected override IDisposable Answering(Minion m, Happened what)
        {
            if (events == null) return null;
            if (what == Happened.Came && born.TryGetValue(m.Uid, out int entry)) { var at = Under(entry); Sync(); return new Undo(() => { Sync(); at.Dispose(); }); }
            Sync();
            if (!(what == Happened.Hit ? hurt : what == Happened.Healed ? healed : born).TryGetValue(m.Uid, out int e)) return null;
            // Hit again before it could answer: the later hit is answered first (recorded: Barry, hit by Burning Blood and then by Enklarver).
            if (what == Happened.Hit && unanswered.TryGetValue(m.Uid, out var open) && open.Count > 0) e = open.Pop();
            var under = Under(e);
            if (what == Happened.Hit && awaited == m.Uid && m.Life > 0) return new Undo(() => { Sync(); lastBlow = e; Release(); under.Dispose(); });
            return what == Happened.Came ? new Undo(() => { Sync(); under.Dispose(); }) : under;
        }

        /// <summary>Recorded: a minion answers the blow (Sire Flexington), a spell and the Martyred Hero the fall.</summary>
        public override IDisposable AnsweringDofus(int owner, int row, Minion by = null)
        {
            if (events == null) return null;
            Sync();
            int obj = DofusId(owner, row);
            bool blow = by != null && by.Card != "Martyred Hero";
            if (!(!blow && Dofus[owner][row].Destroyed && fell.TryGetValue(obj, out int e)) && !hurt.TryGetValue(obj, out e)) return null;
            var under = Under(e);
            return new Undo(() => { Sync(); under.Dispose(); });
        }

        public override void Banish(int p, int n, int? by = null)
        {
            if (events == null || by == null) { base.Banish(p, n, by); return; }
            Sync();
            var pile = Players[p].Discard;
            var names = Enumerable.Reverse(pile.Skip(Math.Max(0, pile.Count - n))).ToList();           // the last first
            base.Banish(p, n, by);
            foreach (var name in names)
                if (seen.Grave[p].FindLastIndex(g => g.Name == name) is var at && at >= 0)
                {
                    int card = seen.Grave[p][at].Uid;
                    seen.Grave[p].RemoveAt(at);
                    CardMoved(by.Value, card, p == by ? GRAVE : GRAVE + 3, NOWHERE, name);
                }
            Sync();
        }

        public override Minion TransformEvenDead(Minion m, string name)
        {
            if (events == null || m.OnBoard) return base.TransformEvenDead(m, name);
            Sync();
            using (Under(Emit("FIGHT_OBJECT_TRANSFORMED", hurt.TryGetValue(m.Uid, out int blow) ? blow : Parent, false, ("int1", m.Uid))))
            {
                Emit("FIGHT_OBJECT_REMOVED", ("int1", m.Uid), ("bool1", false));
                var now = base.TransformEvenDead(m, name);
                Sync();
                return now;
            }
        }

        public override void TakeFromAfar(Minion m, Cell at, Action take, Action then)
        {
            if (events != null) Sync();
            if (events == null || !(seen.Object(at) is SeenObject o)) { base.TakeFromAfar(m, at, take, then); return; }
            int tid = Registry.IdOf(o.Name);
            using (Under(Emit("A_O_E_ACTIVATED", ("triggerer", m.Uid), ("int1", o.Object), ("uint1", tid), ("bool1", o.Owner == m.Owner))))
            {
                using (Because(new Cause { Instance = o.Instance, Trading = tid })) { take(); Sync(); }
                then();
                Sync();
            }
        }

        public override IDisposable BanishAt(int p, int i)
        {
            string name = Players[p].Discard[i];
            if (events != null) Sync();
            base.BanishAt(p, i);
            if (events == null || seen.Grave[p].FindLastIndex(g => g.Name == name) is var at && at < 0) return null;
            var card = seen.Grave[p][at];
            seen.Grave[p].RemoveAt(at);
            var under = Under(CardMoved(p, card.Uid, GRAVE, NOWHERE, name));
            return new Undo(() => { Sync(); under.Dispose(); });
        }

        public override IDisposable Following(bool own = false)
        {
            if (events == null) return null;
            Sync();
            int told = nextId - 1;
            var under = Under(told);
            return new Undo(() => { Sync(); using (Under(own ? told : nextId - 1)) EndAbilities(k => k == 's', causes[causes.Count - 1]?.Trigger ?? -1, 2); under.Dispose(); });
        }

        readonly Dictionary<int, int> asked = new Dictionary<int, int>();             // minion -> the entry of what was asked for
        protected override IDisposable AsAsked(Minion m)
        {
            if (events == null) return null;
            Sync();
            var under = Under(asked.TryGetValue(m.Uid, out int e) ? e : Parent);
            return new Undo(() => { Sync(); under.Dispose(); });
        }

        protected override void Woken() { Sync(); awake = true; }

        public override IDisposable AfterHit(Minion m)
        {
            if (m.Dead) return DeathOf(m);
            var under = Answering(m, Happened.Hit);
            return under == null ? null : new Undo(() => { Sync(); under.Dispose(); });
        }

        protected override IDisposable Losing(int p)
        {
            if (events == null) return null;
            Sync();
            if (burning.Count == 0) return null;
            if (fullCause != null && Minions.Any(o => o.Alive && !o.Silenced && o.Def.OnCardLost != null)) Burn();                    // only a turn's draw waits for the answers
            var under = Under(full);
            losing++;
            return new Undo(() => { Sync(); losing--; under.Dispose(); if (events != null && events.Count != fullEnd) Burn(); });
        }

        void Burn()
        {
            if (burning.Count == 0) return;
            var all = burning;
            burning = new List<Action<int?>>();
            causes.Add(fullCause);
            foreach (var card in all) card(all.Count > 1 ? fullUnder : full);
            causes.RemoveAt(causes.Count - 1);
        }

        /// <summary>A hand is full: what happens to the card is told after what answers its loss.</summary>
        void HandFull(int p, Action<int?> then, int? parent = null)
        {
            int? under = parent ?? Parent;
            var cause = causes[causes.Count - 1];
            if (burning.Count == 0 || p != fullPlayer || under != fullUnder || cause != fullCause || events.Count != fullEnd)
            {
                Burn();
                full = Emit("HAND_FULL", under, false, ("int1", p));
                (fullPlayer, fullUnder, fullCause, fullEnd) = (p, under, cause, events.Count);
            }
            burning.Add(then);
        }

        // ---- fights and damage ---------------------------------------------------------------

        /// <summary>The FIGHT_ATTACK event of a striking t in the current fight, made when first needed.</summary>
        int Attack(int a, int t)
        {
            if (pair.Attacks[(a, t)] == null) pair.Attacks[(a, t)] = Emit("FIGHT_ATTACK", pair.Under, true, ("triggerer", a), ("int1", a), ("int2", t));
            attackOf[a] = pair.Attacks[(a, t)].Value;
            return attackOf[a];
        }

        public override void Fight(Minion a, Minion t, int dist = 1, string label = null)
        {
            if (events == null) { base.Fight(a, t, dist, label); return; }
            Sync();
            bool both = dist == 1 && HasKw(a, "first_strike") == HasKw(t, "first_strike") && !t.Counters.On("stun");
            int fight = Emit("FIGHT_STARTED", Parent, true, ("triggerer", a.Uid), ("int1", a.Uid), ("int2", t.Uid), ("bool1", both));
            var saved = pair;
            pair = this.fight = new FightPair { Under = dist > 1 ? Parent : fight, Attacks = { [(a.Uid, t.Uid)] = null, [(t.Uid, a.Uid)] = null } };
            if (both) { Attack(a.Uid, t.Uid); Attack(t.Uid, a.Uid); }
            try
            {
                base.Fight(a, t, dist, label);
                Sync();
            }
            finally { pair = saved; this.fight = saved; }
            Emit("FIGHT_ENDED", Parent, true, ("triggerer", a.Uid));
        }

        protected override void Striking(Minion a, Minion t)
        {
            if (events == null) return;
            Sync();
            if (pair != null && pair.Attacks.ContainsKey((a.Uid, t.Uid))) Attack(a.Uid, t.Uid);
        }

        protected override void Advance(Minion m, int steps, string label = null)
        {
            var saved = advancing;
            advancing = m;
            try { base.Advance(m, steps, label); }
            finally { advancing = saved; }
            Sync();
        }

        // ---- who is told first ---------------------------------------------------------------

        // The server lets everything answer in the order it came: what an older minion counts is told before what a
        // younger one or the prism does, what a younger one counts after it.
        readonly Dictionary<int, int> age = new Dictionary<int, int>();             // where it is not the object's own number
        int Age(int obj) => age.TryGetValue(obj, out int a) ? a : obj;
        int limit = int.MaxValue;                        // only what is older is told now
        int trodden;                                     // what acts on who steps on it goes after that
        readonly HashSet<int> wounded = new HashSet<int>();      // what its wounds change in a minion waits for the other blows
        readonly Dictionary<int, int> joinedAt = new Dictionary<int, int>();    // minion -> the event that gave it other families
        readonly Dictionary<int, int> fell = new Dictionary<int, int>();        // Dofus -> the event that took it away
        readonly Dictionary<int, int> woundOf = new Dictionary<int, int>();     // minion -> what wounded it, for the client
        int giver;                                       // who gives, or gave, the last value asked for: a newcomer, or the minion itself
        bool released;                                   // what the wounds change is told now
        int lastBlow;                                    // the first one of an effect that strikes many
        int firstHit;                                    // who took it
        int awaited;                                     // the first one hit died of it, or answers it (Mandhal): what the wounds change is told after that (recorded 4 times)
        readonly Dictionary<int, int> killOf = new Dictionary<int, int>();
        int running;                                     // it rallies before anything else about it is told
        int actsFirst;                                   // what it gives the others waits for what it does
        bool hushing;                                    // a silence takes what it takes
        bool awake;                                      // what acts at the start of a turn has acted
        bool recounting;
        static readonly HashSet<string> counters = new HashSet<string> { "Zorine", "Ambushing Impaler" };
        bool stepping;                                   // the newcomer is on what it stepped on
        static readonly Stat[] shared = { Stat.Attack, Stat.Mp, Stat.Range, Stat.Resistance, Stat.Vulnerability };

        readonly List<Minion> mourned = new List<Minion>();    // died together with others: what goes with them is told after the last one
        protected override IDisposable Mourning(List<Minion> dead)
        {
            if (events == null || dead.Count < 1 || mourned.Count > 0) return null;
            ArmorFalls();
            var all = dead.ToList();
            mourned.AddRange(all);
            return new Undo(() =>
            {
                foreach (var m in all)
                {
                    mourned.Remove(m);
                    if (events != null && gone.TryGetValue(m.Uid, out int e)) using (Under(e)) Sync();
                }
            });
        }

        /// <summary>What others and its own card add to m now, as far as it may be told.</summary>
        int Share(Minion m, SeenMinion s, Stat key)
        {
            var now = AuraShares(m, key, key != Stat.Resistance && key != Stat.Vulnerability);
            int total = 0;
            foreach (int by in now.Keys.Concat(s.Shares.Keys.Where(k => k.Item2 == key).Select(k => k.Item1)).Distinct().ToList())
            {
                now.TryGetValue(by, out int v);
                s.Shares.TryGetValue((by, key), out int had);
                if (v != had && by != 0 && by == actsFirst) v = had;
                bool recount = recounting && MinionByUid(by) is Minion c && c != arriving && counters.Contains(c.Card) && (key == Stat.Attack || key == Stat.Vulnerability);
                if (v != had && by != 0 && !recount && Age(by) >= limit && MinionByUid(by)?.Silenced != true || v != had && mourned.Any(x => x.Uid == by)) v = had;
                if (v != had && by == m.Uid && (wounded.Contains(by) || mourned.Count > 1 && m.Card == "Zorine")) v = had;
                if (v != had && by != 0) giver = by;
                s.Shares[(by, key)] = v;
                total += v;
            }
            return total;
        }

        /// <summary>A minion strikes outside of a fight.</summary>
        IDisposable Alone(string label, Source source, int target)
        {
            if (events == null || label != "Rapid Fire" || source.Minion == null) return null;
            var saved = pair;
            pair = new FightPair { Under = Parent, Attacks = { [(source.Minion.Uid, target)] = null } };
            return new Undo(() => pair = saved);
        }

        public override IDisposable Guarding(Minion struck, Minion by)
        {
            if (events == null) return null;
            Sync();
            int src = hit?.Source ?? Active;
            var pair = this.pair ?? fight;
            if (pair != null) foreach (var (a, t) in pair.Attacks.Keys.ToList()) if (t == struck.Uid) src = a;
            var under = Under(Emit("DAMAGE_REFLECTED", pair != null && pair.Attacks.TryGetValue((src, struck.Uid), out int? blow) ? blow ?? Parent : Parent, false, ("int1", struck.Uid), ("int2", by.Uid)));
            return new Undo(() => { Sync(); under.Dispose(); });
        }

        public override bool TakePrism(Minion m, int side, int row)
        {
            var at = new Cell(SummonCol(side), row);
            if (events == null || !Prisms[side][row] || m.Cell == at) return base.TakePrism(m, side, row);
            Sync();
            if (!seen.Prisms.TryGetValue((side, row), out var prism)) return base.TakePrism(m, side, row);
            seen.Prisms.Remove((side, row));                 // taken from afar (Badaclocom)
            int tid = PrismId(row);
            using (Under(Emit("A_O_E_ACTIVATED", ("triggerer", m.Uid), ("int1", prism.Object), ("uint1", tid), ("bool1", side == m.Owner))))
            using (Because(new Cause { Instance = prism.Instance, Trading = tid }))
            {
                ObjectGone(side, prism.Object, prism.Instance, tid, true);
                base.TakePrism(m, side, row);
                Sync();
            }
            return true;
        }

        public override int Heal(Minion m, int amount) { Sync(); return base.Heal(m, amount); }

        public override int DealDamage(Minion m, int amount, Source source = default, string label = null, bool piercing = false)
        {
            Sync();
            using var alone = Alone(label, source, m.Uid);
            var saved = hit;
            hit = new Hit { Minion = m, Source = SourceId(source) };
            bool shielded = events != null && HasKw(m, "shield");
            try
            {
                int dealt = base.DealDamage(m, amount, source, label, piercing);
                bool inFight = pair != null && pair.Attacks.ContainsKey((hit.Source, m.Uid));
                if (events != null && !shielded && dealt == 0 && amount > 0 && m.Life > 0 && seen.Minion(m.Uid) is SeenMinion s && ResistanceOf(m) >= amount)
                    Emit("DAMAGE", inFight ? Attack(hit.Source, m.Uid) : Parent, inFight, ("triggerer", hit.Source), ("int1", m.Uid), ("int2", hit.Source), ("bool1", false),
                         ("valueModification1", Change(s.Life, s.Life)), ("valueModification2", Change(s.Armor, s.Armor)));
                if (!shielded || dealt > 0 || HasKw(m, "shield")) return dealt;
                using (Under(inFight ? Attack(hit.Source, m.Uid) : Parent))
                {
                    Emit("DAMAGE_DODGED", ("int1", m.Uid));
                    Sync();
                }
                return dealt;
            }
            finally { Sync(); hit = saved; }
        }

        public override bool DamageDofus(int owner, int row, int amount, Source source = default, string label = null)
        {
            Sync();
            int obj = DofusId(owner, row), src = SourceId(source);
            using var alone = Alone(label, source, obj);
            var (savedHit, savedPair) = (hit, pair);
            bool attack = events != null && source.Minion != null && source.Minion == advancing;
            hit = new Hit { DofusOwner = owner, DofusRow = row, Source = src };
            if (attack)
            {
                int fight = Emit("FIGHT_STARTED", Parent, true, ("triggerer", src), ("int1", src), ("int2", obj), ("bool1", false));
                pair = new FightPair { Under = Math.Abs(source.Minion.Col - DofusCol(owner)) > 1 ? Parent : fight, Attacks = { [(src, obj)] = null } };
                Attack(src, obj);
            }
            else if (events != null && source.Minion != null && source.Minion.Counters.On("_again"))
            {
                pair = new FightPair { Under = Parent, Attacks = { [(src, obj)] = null } };             // Cleome strikes again
                Attack(src, obj);
            }
            bool done;
            try
            {
                int life = Dofus[owner][row].Life;
                bool shielded = events != null && Dofus[owner][row].Counters.On("shield"), tied = Dofus[owner][row].Counters.On("blood_tie");
                if (attack && (resolving != 0 || causes[causes.Count - 1] != null) && source.Minion.OnBoard && Dofus[owner][row].Life <= amount) veiled = true;
                var blood = events != null && tied && amount > 0 && !DofusGuarded(owner, row) ? MinionByUid(Dofus[owner][row].Counters.Int("blood_tie")) : null;
                using (blood != null && blood.Alive ? Under(Emit("DAMAGE_REFLECTED", attack ? Attack(src, obj) : Parent, false, ("int1", obj), ("int2", blood.Uid))) : null)
                {
                    done = base.DamageDofus(owner, row, amount, source, label);
                    if (blood != null) Sync();
                }
                if ((attack || shielded) && amount > 0 && !tied && Dofus[owner][row].Life == life)
                    using (Under(attack ? Attack(src, obj) : Parent)) { Emit("DAMAGE_DODGED", ("int1", obj)); Sync(); }
                Sync();
            }
            finally { (hit, pair) = (savedHit, savedPair); }
            if (attack && Winner == null && !(done && Game.Of(source.Minion, source.Minion.Def.OnDestroyDofus) != null)) Emit("FIGHT_ENDED", Parent, true, ("triggerer", src));
            return done;
        }

        /// <summary>Recorded for Feline Hero: he goes back to the hand under the fall of the Dofus, then the fight ends, then the
        /// server takes him off the board once more.</summary>
        protected override bool AnswerDofus(Minion m, Func<Game, Minion, int, int, bool> does, int owner)
        {
            if (events == null) return base.AnswerDofus(m, does, owner);
            veiled = false;
            Sync();
            bool handled;
            using (fell.TryGetValue(DofusId(owner, m.Row), out int fall) ? Under(fall) : null) handled = base.AnswerDofus(m, does, owner);
            Emit("FIGHT_ENDED", Parent, true, ("triggerer", m.Uid));
            if (handled && !m.OnBoard) Removed(Parent, ("int1", m.Uid), ("bool1", false));
            return handled;
        }

        protected override void SlidePrism(Cell from, Cell to, int owner)
        {
            if (events == null) { base.SlidePrism(from, to, owner); return; }
            Sync();
            (int Object, int Instance) x;
            if (seen.Object(from) is SeenObject o) { x = (o.Object, o.Instance); seen.Objects.Remove(o); }
            else { x = seen.Prisms[(owner, from.Row)]; seen.Prisms.Remove((owner, from.Row)); }
            for (int c = from.Col, d = Math.Sign(to.Col - from.Col); c != to.Col; c += d)
                Emit("FIGHT_OBJECT_MOVED", ("int1", x.Object), ("cellCoord1", At(new Cell(c, from.Row))), ("cellCoord2", At(new Cell(c + d, from.Row))), ("movementType1", "SLIDE"));
            base.SlidePrism(from, to, owner);
            if (Objects[to] != null) seen.Objects.Add(new SeenObject { At = to, Object = x.Object, Instance = x.Instance, Name = Objects[to].Name, Owner = owner });
            else seen.Prisms[(1 - owner, to.Row)] = x;
            Sync();
        }

        public override void TurnInto(Minion m, string name, int owner, Source source = default)
        {
            Sync();
            if (events == null || seen.Minion(m.Uid) == null || Irremovable(m, source)) { base.TurnInto(m, name, owner, source); return; }
            using (Under(Emit("FIGHT_OBJECT_TRANSFORMED", ("int1", m.Uid)))) { base.TurnInto(m, name, owner, source); Sync(); }
        }

        public override void Told() => Sync();
        /// <summary>What these do with an attack stands under it.</summary>
        protected override IDisposable Besides(Minion m, Aim t)
        {
            if (events == null || !(m.Card == "Dark Vlad" || m.Card == "Pace Trese")) return null;
            Sync();
            if (!attackOf.TryGetValue(m.Uid, out int e)) return null;
            var under = Under(e);
            return new Undo(() => { Sync(); under.Dispose(); });
        }
        readonly Dictionary<int, int> attackOf = new Dictionary<int, int>();         // minion -> its last FIGHT_ATTACK
        int? lastGone;                                   // the last object that left the ground: the event
        public override IDisposable Laid(Cell at)
        {
            if (events == null) return null;
            Sync();
            if (!(seen.Object(at) is SeenObject o) || !laid.TryGetValue(o.Object, out int e)) return null;
            var under = Under(e);
            return new Undo(() => { Sync(); under.Dispose(); });
        }
        readonly Dictionary<int, int> laid = new Dictionary<int, int>();             // object on the ground -> the event that put it there
        protected override IDisposable Drew(Card c)
        {
            if (events == null) return null;
            Sync();
            if (!came.TryGetValue(c.Uid, out int e)) return null;
            var under = Under(e);
            return new Undo(() => { Sync(); under.Dispose(); });
        }
        public override void GiveKeyword(Minion m, string kw)
        {
            bool again = events != null && m.OnBoard && HasKw(m, kw) && (kw is "first_strike" or "untargetable" || kw == "shield" && m.Card == "All You Can Meat");
            base.GiveKeyword(m, kw);
            if (!again) return;
            Sync();
            Emit("PROPERTY_APPLIED", ("int1", m.Uid), ("int2", properties.First(x => x.Keyword == kw).Id));          // told again, as recorded
        }
        public override void Stun(Minion m, int walks = 1)
        {
            bool again = events != null && m.OnBoard && m.Counters.On("stun");
            base.Stun(m, walks);
            if (!again) return;
            Sync();
            Emit("PROPERTY_APPLIED", ("int1", m.Uid), ("int2", STUNNED));          // told again, as recorded
        }
        public override bool RemovePrism(int player, int row, int? by = null)
        {
            bool done = base.RemovePrism(player, row, by);
            if (done && events != null && played == null && causes.Count > 0 && Registry.NameOf(causes[causes.Count - 1]?.Trading ?? 0) is string who && (who.StartsWith("Count Harebourg") || who == "Badgoat")) Sync();
            return done;
        }

        protected override void Settle()
        {
            if (!settling)
            {
                Sync();
                if (batch == 0 && wounded.Count > 0 && lastBlow != 0 && wounded.All(u => !woundOf.TryGetValue(u, out int w) || w == 0) && Minions.Any(m => m.Uid == firstHit && (m.Life <= 0 || m.Def.OnDamage != null && !m.Silenced))) awaited = firstHit;
                else if (batch == 0 && wounded.Count > 0)
                {
                    foreach (var s in seen.Minions)
                        if (wounded.Contains(s.Uid) && s.Card == "Edass the Killjoy" && s.Props.Contains(FIRST_STRIKE) && Minions.Any(m => m.Uid == s.Uid && m.Life <= 0) && killOf.TryGetValue(s.Uid, out int e) && e != 0)
                            Emit("PROPERTY_UNAPPLIED", e, false, ("int1", s.Uid), ("int2", FIRST_STRIKE));
                    wounded.Clear();
                    released = true;
                    Sync();
                    released = false;
                }
                if (batch == 0) lastBlow = 0;
                if (batch == 0 && pair != null) LeftAlone();
            }
            base.Settle();
            if (!settling) alone.Clear();
        }

        /// <summary>Recorded: a Krobax whose last Vigilante falls in a fight is told so under the fight's first attack, before the fallen one goes.</summary>
        void LeftAlone()
        {
            if (!(pair.Attacks.Values.Where(e => e != null).Min() is int attack)) return;
            foreach (var m in Minions.Where(m => m.Card == "Krobax" && m.Life > 0 && !m.Silenced).ToList())
            {
                var mates = Minions.Where(o => o != m && o.Owner == m.Owner && HasTag(o, "vigilante")).ToList();
                if (mates.Count == 0 || mates.Any(o => o.Life > 0) || !(seen.Minion(m.Uid) is SeenMinion s)) continue;
                var goes = new[] { FIRST_STRIKE, 0 }.Where(n => s.Props.Contains(n) && !properties.Any(x => x.Id == n && (m.Carries(x.Keyword) || Lenders(m, x.Keyword).Any(o => o != m)))).ToList();
                if (goes.Count == 0) continue;
                using (Under(Emit("EFFECT_STOPPED", attack, false))) foreach (int n in goes) { Emit("PROPERTY_UNAPPLIED", ("int1", m.Uid), ("int2", n)); s.Props.Remove(n); }
                alone.Add(m.Uid);
            }
        }
        readonly HashSet<int> alone = new HashSet<int>();

        bool answersOwnDeath;
        Action outOfPile;                                // the card of a dead minion is still to be banished
        protected override void Die(Minion m)
        {
            if (events == null) { base.Die(m); return; }
            // recorded (Eniraser): straight from the board to the hand
            bool returns = HasKw(m, "returns_on_death") && Rests(m) && Players[m.Owner].Hand.Count < HAND_LIMIT && seen.Minion(m.Uid) != null;
            if (returns) (back, kept) = (new Leaving { Uid = cardOf[m.Uid] }, (cardOf[m.Uid], m.Card));
            answersOwnDeath = Game.Of(m, m.Def.OnDeath) != null;
            using (Because(causes[causes.Count - 1]))
            using (Under(seen.Minion(m.Uid) != null ? Gone(m.Uid, true, !Discarded(m)) : Parent))
            {
                var banish = outOfPile;
                outOfPile = null;
                answersOwnDeath = false;
                base.Die(m);
                Sync();
                banish?.Invoke();
                if (awaited != m.Uid) return;
                lastBlow = gone[m.Uid];
                Release();
            }
        }

        /// <summary>What the wounds change is told now.</summary>
        void Release()
        {
            awaited = 0;
            wounded.Clear();
            released = true;
            Sync();
            released = false;
            lastBlow = 0;
        }

        // ---- entering, leaving, moving -------------------------------------------------------

        protected override void Arrive(Minion m)
        {
            if (events == null) { base.Arrive(m); return; }
            // Its own abilities come after what it stepped on, but what that gives it is told at once.
            var outer = (arriving, owed, limit, stepping);
            Cell at = m.Cell;
            int under = Enumerable.Range(0, 2).Where(p => at.Col == SummonCol(p) && Prisms[p][at.Row] && seen.Prisms.ContainsKey((p, at.Row))).Select(p => seen.Prisms[(p, at.Row)].Object)
                .Concat(Objects.Has(at) && seen.Object(at) != null ? new[] { seen.Object(at).Object } : new int[0]).FirstOrDefault();
            bool enters = seen.Minion(m.Uid) == null;
            arriving = enters ? m : null;
            owed = null;
            int bound = Age(under != 0 ? under : m.Uid);
            var counting = enters && !massing ? Counting(m).Where(o => Age(o.Uid) < bound).OrderBy(o => Age(o.Uid)).ToList() : new List<Minion>();
            if (enters) limit = counting.Count > 0 ? Math.Min(bound, Age(counting[0].Uid)) : bound;
            Sync();
            if (enters && seen.Minion(m.Uid) is SeenMinion s)
            {
                owed = new[] { 0, m.Armor - s.Armor, 0, m.Resistance - s.Resistance };
                Sync();
                // what replaces it does so before or after what lies there, whichever came first
                int? came = Entry(m.Uid);
                bool two = s.First.Object != 0, now = two && Age(m.AskedBy) < bound;
                void Counted(IEnumerable<Minion> who, int? parent) { foreach (var o in who) using (Under(parent)) Count(o, m, true); }
                if (two) Counted(counting.Where(o => Age(o.Uid) < Age(m.AskedBy)), came);
                if (now)
                {
                    Become(m, s);
                    Counted(counting, Entry(m.Uid));
                    Counted(counting.Where(o => Age(o.Uid) > Age(m.AskedBy)), came);
                }
                if (!two) Counted(counting, came);
                Standing(m);                             // recorded: of those older than what it stepped on
                limit = bound;
                Sync();
            }
            using var told = new Undo(() => { limit = enters && !massing ? FirstAnswer(m) : int.MaxValue; stepping = false; if (seen.Minion(m.Uid) is SeenMinion now) Become(m, now); using (enters && seen.Minion(m.Uid) != null ? Under(Entry(m.Uid)) : null) Sync(); (arriving, owed, limit, stepping) = outer; });
            (int Owner, int Object, int Instance, int Trading)? taken = null;
            for (int p = 0; p < 2; p++)
                if (at.Col == SummonCol(p) && Prisms[p][at.Row] && seen.Prisms.TryGetValue((p, at.Row), out var prism))
                {
                    seen.Prisms.Remove((p, at.Row));
                    taken = (p, prism.Object, prism.Instance, PrismId(at.Row));
                }
            if (taken == null && Objects.Has(at) && seen.Object(at) is SeenObject o && !(o.Name == "Glyph" && o.Owner == m.Owner && !HasTag(m, "feca"))) taken = (o.Owner, o.Object, o.Instance, Registry.IdOf(o.Name));
            if (taken == null) { base.Arrive(m); return; }
            var (owner, obj, inst, tid) = taken.Value;
            bool isPrism = Registry.Trading(tid).Name.EndsWith(" Prism");
            if (isPrism) seen.Objects.RemoveAll(x => x.Object == obj);
            if (isPrism && PrismsOff(m))
            {
                using (Under(last.TryGetValue(m.Uid, out int came) ? came : Parent)) ObjectGone(owner, obj, inst, tid, true);
                base.Arrive(m);
                return;
            }
            // What these do to the minion is done by the object itself.
            bool acts = Registry.Trading(tid).Name is "Seed" or "Glyph" or "Pile of Bones" or "Bomb";
            bool first = Registry.Trading(tid).Name is "Pile of Bones" or "Kwismas Gift";              // gone before it acts
            if (first) seen.Objects.RemoveAll(x => x.Object == obj);
            using (Because(new Cause { Instance = inst, Trading = tid, Trigger = acts || Registry.Trading(tid).Name == "Kwismas Gift" ? obj : (int?)null }))
            {
                int e = Emit("A_O_E_ACTIVATED", last.TryGetValue(m.Uid, out int l) ? l : Parent, false,
                             ("triggerer", seen.Minion(m.Uid) is SeenMinion f && f.First.Object != 0 ? f.First.Object : m.Uid), ("int1", obj), ("uint1", tid), ("bool1", owner == m.Owner));
                using (Under(e))
                {
                    stepping = true;
                    if (first || isPrism && seen.Object(at) == null) ObjectGone(owner, obj, inst, tid, true);
                    if (isPrism && lastGone is int off)
                    {
                        // who counts the minions counts the newcomer now
                        recounting = true;
                        using (Under(off))
                        {
                            SyncValues();
                            foreach (var x in Minions.ToList()) if (x == m && seen.Minion(m.Uid) is SeenMinion own)
                                {
                                    int boost = m.Counters.Int("vulnerability") + Share(m, own, Stat.Vulnerability);
                                    Lasting("HIT_BOOSTED", m.Uid, own.Boost, boost);
                                    own.Boost = boost;
                                }
                                else if (x != m && x.Life > 0 && !Held(x) && seen.Minion(x.Uid) is SeenMinion shown) SyncState(x, shown);
                        }
                        recounting = false;
                    }
                    int outerTrodden = trodden;
                    if (acts) trodden = obj;
                    base.Arrive(m);
                    Sync();
                    trodden = outerTrodden;
                    SyncGround();
                }
            }
            stepping = false;
        }

        /// <summary>The oldest minion that does something because m came: what younger ones count is told after that.</summary>
        int FirstAnswer(Minion m) => Minions.Where(o => o != m && o.Alive && !o.Silenced && (o.Owner == m.Owner && o.Def.OnAllyEnter != null || o.Def.OnAnyEnter != null)).Select(o => Age(o.Uid)).DefaultIfEmpty(int.MaxValue).Min();

        protected override void Remove(Minion m)
        {
            if (events != null && (m.Life > 0 || back != null && back.Uid == cardOf[m.Uid]) && m.OnBoard && seen.Minion(m.Uid) != null)
            {
                Sync();
                if (transforming)
                {
                    int e = transformed[m.Cell] = Emit("FIGHT_OBJECT_TRANSFORMED", massBorn != 0 && born.ContainsKey(m.Uid) ? massBorn : Parent, false, ("int1", m.Uid));
                    int left;
                    using (Under(e)) left = Gone(m.Uid, false);
                    if (massing) { base.Remove(m); using (Under(left)) SyncOwn(); using (DeathOf(m)) { } return; }
                    if (single) { mourned.Add(m); base.Remove(m); return; }           // what it gave goes once its successor is there
                }
                else Gone(m.Uid, false);
                base.Remove(m);
                if (back?.Event == null) using (DeathOf(m)) { }          // what it gave to others goes with it
                return;
            }
            base.Remove(m);
        }

        public override bool Transmute(Minion m, Action into, Source source = default)
        {
            if (events == null || !m.OnBoard) return base.Transmute(m, into, source);
            bool saved = transforming;
            transforming = true;
            Sync();
            bool outer = single;
            single = mourned.Count == 0;
            var now = base.Transmute(m, () =>
            {
                transforming = saved;
                single = outer;
                int? e = transformed.TryGetValue(m.Cell, out int t) ? t : Parent;
                transformed.Remove(m.Cell);
                using (Under(e)) { into(); Sync(); }
            }, source);
            (transforming, single) = (saved, outer);
            if (mourned.Remove(m)) using (DeathOf(m)) { }          // what it gave goes once the other is there
            return now;
        }

        public override IDisposable DeathOf(Minion m)
        {
            if (events == null) return null;
            if (seen.Minion(m.Uid) != null) Sync();
            if (!gone.TryGetValue(m.Uid, out int e)) return null;
            var under = Under(e);
            return new Undo(() => { Sync(); under.Dispose(); });
        }
        readonly Dictionary<int, int> gone = new Dictionary<int, int>();             // object -> the event that removed it

        T Transforming<T>(Func<T> how)
        {
            bool saved = transforming;
            transforming = true;
            T r;
            try { r = how(); }
            finally { transforming = saved; }
            Sync();
            return r;
        }

        bool single;
        int hushed;                                      // the minion being silenced
        public override Minion Transform(Minion m, string name, int? owner = null, Source source = default) => Transforming(() =>
        {
            bool outer = single;
            single = mourned.Count == 0;
            var now = base.Transform(m, name, owner, source);
            single = outer;
            if (mourned.Remove(m)) using (DeathOf(m)) { }
            return now;
        });
        public override List<Minion> TransformMany(IEnumerable<Minion> minions, string name, int? owner = null, Source source = default) =>
            Transforming(() =>
            {
                var all = minions.ToList();
                if (events != null && owner == null)
                {
                    Sync();
                    foreach (var g in all.Where(g => g.OnBoard && !g.Silenced && g.Def.Aura != null))
                    {
                        // only what it gives to every ally alike
                        int Flat(Stat key)
                        {
                            var each = Minions.Where(o => o != g && o.Owner == g.Owner && o.Life > 0 && !IsWall(o)).Select(o => AuraShares(o, key, true).TryGetValue(g.Uid, out int v) ? v : 0).Distinct().ToList();
                            return each.Count == 1 ? each[0] : 0;
                        }
                        int attack = Flat(Stat.Attack), mp = Flat(Stat.Mp);
                        if (attack != 0 || mp != 0) givers.Add((g.Uid, g.Owner, attack, mp));
                        foreach (var (word, id) in properties)
                            for (int p = 0; p < 2; p++)
                            {
                                var others = Minions.Where(o => o != g && o.Owner == p && o.Life > 0).ToList();
                                if (others.Count > 0 && others.All(o => Lenders(o, word).Contains(g))) wordGivers.Add((g.Uid, p, id));
                            }
                    }
                }
                return base.TransformMany(all, name, owner, source);
            });

        public override void Charge(Minion m, int n, string label = null) { using (Moving("RUN")) base.Charge(m, n, label); }
        public override void Teleport(Minion m, int n) { using (Moving("TELEPORT")) base.Teleport(m, n); }
        public override void Push(Minion m, int n) { using (Moving("SLIDE")) base.Push(m, n); }
        public override bool MoveTo(Minion m, Cell cell) { using (Moving(ActingCard == "Teleglyph" ? "TELEPORT" : "SLIDE")) return base.MoveTo(m, cell); }
        public override void Swap(Minion a, Minion b) { using (Moving("TELEPORT")) base.Swap(a, b); }
        public override Minion Rally(Minion m)
        {
            using var told = new Undo(() => { running = 0; Sync(); });
            using (Moving("RALLY")) return base.Rally(m);
        }

        protected override IDisposable Merging(Minion me, Minion other, int attack, int life, int mp)
        {
            if (events == null) return null;
            Sync();
            mergedCard = ++uid;
            Emit("DYNAMIC_CARD_VALUES", ("int1", mergedCard), ("int2", me.Def.Cost), ("int3", life), ("int4", attack), ("int5", mp));
            var under = Under(Emit("PHORZERKER_TRANSFORMATION", ("int1", me.Uid), ("int2", other.Uid)));
            return new Undo(() => { Sync(); under.Dispose(); mergedCard = 0; });
        }

        /// <summary>m's card goes from the board to a hand or a deck inside.</summary>
        IDisposable GoingBack(Minion m)
        {
            if (events == null || !m.OnBoard) return null;
            Sync();
            int uid = cardOf[m.Uid], owner = m.Owner;
            back = new Leaving { Uid = uid };
            kept = (uid, m.Card);
            return new Undo(() =>
            {
                Sync();
                var b = back;
                back = null; kept = null;
                // it went nowhere: a token, or a full hand
                if (b?.Event != null) CardMoved(owner, uid, BOARD, NOWHERE, m.Card, parent: b.Event, under: true);
                using (DeathOf(m)) { }
            });
        }

        bool veiled;                                     // a Dofus just destroyed is shown once the minion that did it is gone
        public override void LeaveBoard(Minion m, bool toDeck = false)
        {
            using (GoingBack(m)) base.LeaveBoard(m, toDeck);
            veiled = false;
            Sync();
        }
        public override Card ReturnToHand(Minion m, int? toPlayer = null, Source source = default) 
        {
            toOther = (toPlayer ?? m.Owner) != m.Owner;
            try { using (GoingBack(m)) return base.ReturnToHand(m, toPlayer, source); } finally { toOther = false; }
        }
        bool toOther;                                    // a minion on its way to the other player's hand
        public override bool PutOnDeck(Minion m, Source source = default, bool top = true) { using (GoingBack(m)) return base.PutOnDeck(m, source, top); }

        // ---- cards, dice, silence ------------------------------------------------------------

        protected internal override Card NewCard(string name, int? costSet = null)
        {
            if (kept == null || kept.Value.Name != name) return base.NewCard(name, costSet);
            var c = new Card(name, kept.Value.Uid, costSet);          // the minion's own card, not a new one
            kept = null;
            return c;
        }

        public override Card AddToHand(int p, string name, int? costSet = null)
        {
            var from = events != null && kept == null ? TakenFromDeck(1 - p, name) : null;
            Sync();
            if (events != null && kept == null && from == null) from = TakenFromGrave(1 - p, name) is (int, string) g ? (g.Item1, g.Item2, GRAVE) : ((int, string, int)?)null;
            if (events != null && Players[p].Hand.Count >= HAND_LIMIT)
            {
                bool rests = Surplus(p, name);
                if (kept is (int Uid, string Name) k && back != null && back.Uid == k.Uid)
                {
                    // a minion on its way to a full hand
                    if (rests) seen.Grave[p].Add(k);
                    int? left = back.Event;
                    back = null;
                    if (from == null && rests && toOther) HandFull(p, e => CardMoved(1 - p, k.Uid, BOARD, GRAVE + 3, k.Name, parent: e, under: true), left);
                    else HandFull(p, e => CardMoved(p, k.Uid, BOARD, rests ? GRAVE : NOWHERE, k.Name, parent: e, under: true), left);
                }
                else if (giving && from == null && seen.Grave[p].FindLast(g => g.Name == name) is (int, string) own && own.Item1 != 0)
                    HandFull(p, e => CardMoved(p, own.Item1, GRAVE, GRAVE, name, parent: e, under: true));
                else if (from is (int, string, int) x && rests)
                {
                    seen.Grave[1 - p].RemoveAll(c => c.Uid == x.Item1);
                    seen.Grave[p].Add((x.Item1, name));
                    HandFull(p, e => Taken(p, x.Item1, name, x.Item3, GRAVE, e));
                }
                else if (rests)
                {
                    int lost = ++uid;                        // made for the hand, it rests in the graveyard (Baddoboss)
                    seen.Grave[p].Add((lost, name));
                    HandFull(p, e => CardMoved(p, lost, NOWHERE, GRAVE, name, null, e, true));
                }
                else HandFull(p, e => CardMoved(p, ++uid, NOWHERE, NOWHERE, null, false, e, true));
            }
            else if (events != null && kept == null)
            {
                kept = TakenFromGrave(p, name);
                if (kept == null && from != null) { taken = from; kept = (from.Value.Item1, name); }
            }
            Card c;
            try { c = base.AddToHand(p, name, costSet); }
            finally { kept = null; }
            Sync();
            taken = null;
            return c;
        }

        bool giving;                                     // a card that exists goes to a hand
        public override Card Give(int p, string name, int? costSet = null)
        {
            bool outer = giving;
            giving = true;
            try { return base.Give(p, name, costSet); } finally { giving = outer; }
        }

        (int Uid, string Name, int From)? taken;         // a card on its way from one player to the other

        /// <summary>The card `name` that has just left p's deck, which the client has not been told.</summary>
        (int, string, int)? TakenFromDeck(int p, string name)
        {
            var deck = Players[p].Deck.Select(c => c.Uid).Concat(Players[p].Hand.Select(c => c.Uid)).ToHashSet();
            foreach (int u in seen.Deck[p])
                if (!deck.Contains(u) && deckNames[p].TryGetValue(u, out string n) && n == name && !Surplus(p, name)) { seen.Deck[p].Remove(u); return (u, name, DECK); }
            return null;
        }

        /// <summary>A card of the other side comes to p. As recorded: told from the side of p when p takes it, else of the one who loses it.</summary>
        int Taken(int p, int uid, string name, int from, int to, int? parent = null)
        {
            bool shown = from == GRAVE || to == GRAVE || p == Human;
            return from == DECK || thieves.Contains(Registry.Plain(Registry.NameOf(causes[causes.Count - 1]?.Trading ?? 0))) ? CardMoved(p, uid, from + 3, to, name, shown, parent, parent != null) : CardMoved(1 - p, uid, from, to + 3, name, shown, parent, parent != null);
        }
        static readonly HashSet<string> thieves = new HashSet<string> { "Bakara", "Scoundrel" };

        protected override void CardToDeck(int p, string name, bool fromPile)
        {
            if (events != null && fromPile && seen.Grave[p].FindLastIndex(g => g.Name == name) is int i && i >= 0) kept = seen.Grave[p][i];
            using (kept != null && kept.Value.Uid == restedCard.Card ? Under(restedCard.Event) : null)
            {
                try { base.CardToDeck(p, name, fromPile); }
                finally { kept = null; }
                Sync();
            }
        }

        public override void Fuse(int p, string name, int count, string into)
        {
            if (events == null) { base.Fuse(p, name, count, into); return; }
            Sync();                                          // the client gets the last card first
            var c = Players[p].Hand.FindLast(x => x.Name == name);
            using (Because(new Cause { Instance = c.Uid, Trading = TradingId(c.Uid, name) }))
            using (Under(Emit("CARD_FUSION", came.TryGetValue(c.Uid, out int e) ? e : Parent, false, ("int1", p))))
            {
                base.Fuse(p, name, count, into);
                Sync();
            }
        }

        public override void AddSeeds(int p, int n = 1)
        {
            Sync();
            base.AddSeeds(p, n);
            Sync();
        }

        protected override Card DrawOne(int p, bool quiet = false)
        {
            Sync();
            var c = base.DrawOne(p, quiet);
            Sync();
            return c;
        }

        protected override void NoCardLeft(int p)
        {
            if (events == null || Winner != null) { base.NoCardLeft(p); return; }
            var cause = causes[causes.Count - 1];
            using (Under(Emit("NO_MORE_CARD_TO_DRAW", ("int1", p))))
            using (Because(cause == null ? null : new Cause { Instance = cause.Instance, Trading = cause.Trading }))
            {
                int? outer = drawer;
                drawer = p;
                base.NoCardLeft(p);
                Sync();
                drawer = outer;
            }
        }

        static readonly HashSet<string> stacked = new HashSet<string> { "Chafer Bow Meow", "Serval Bow Meow" };
        public override void Silence(Minion m)
        {
            Sync();
            if (events != null && m.Dead) Emit("FIGHT_OBJECT_SILENCED", ("int1", m.Uid));           // recorded: the Belgodass and its killer die together
            if (events != null && m.OnBoard && m.Silenced) Emit("FIGHT_OBJECT_SILENCED", ("int1", m.Uid));       // recorded: told each time
            if (events == null || !m.OnBoard || m.Silenced) { base.Silence(m); return; }
            if (seen.Minion(m.Uid) is SeenMinion pending) Become(m, pending);          // the client must know whom
            using (Under(Emit("FIGHT_OBJECT_SILENCED", ("int1", m.Uid))))
            {
                base.Silence(m);
                hushing = true;
                hushed = m.Uid;
                if (seen.Minion(m.Uid) is SeenMinion own)
                {
                    Unshield(own, Parent);
                    // what it came with goes first
                    if (own.Range > 1 && m.Def.Range > 1 && Math.Max(1, m.Range + Share(m, own, Stat.Range)) == 1)
                    {
                        Emit("SHOOTER_RANGE", ("int1", m.Uid), ("bool1", false), ("valueModification1", Change(1, 1)), ("valueModification2", Change(1, 1)));
                        own.Range = 1;
                    }
                    if (m.Def.Keywords.Contains("rallying") && !HasKw(m, "rallying") && own.Props.Remove(RALLYING)) Emit("PROPERTY_UNAPPLIED", ("int1", m.Uid), ("int2", RALLYING));
                    if (!PropertiesOf(m).Contains(NECRO_MINION) && own.Props.Remove(NECRO_MINION)) Emit("PROPERTY_UNAPPLIED", ("int1", m.Uid), ("int2", NECRO_MINION));
                }
                if (stacked.Contains(Registry.Plain(m.Card)) && seen.Minion(m.Uid) is SeenMinion s)
                    for (; s.Armor - m.Armor > 1; s.Armor--, s.Attack--)       // each time it counted is taken back
                    {
                        Emit("ARMOR_GAINED", ("int1", m.Uid), ("valueModification1", Change(s.Armor, s.Armor - 1)));
                        Emit("ATTACK_GAINED", ("int1", m.Uid), ("valueModification1", Change(s.Attack, s.Attack - 1)));
                    }
                Sync();
                if (m.Counters.On("spent_shield") && !HasKw(m, "shield")) Emit("PROPERTY_UNAPPLIED", ("int1", m.Uid), ("int2", 4));      // recorded: also a shield used up before
                m.Counters.Remove("spent_shield");
                hushing = false;
                EndAbilities(_ => true, m.Uid);
            }
        }

        protected override void Thrown(int value, int sides, Source source)
        {
            Sync();
            if (events == null) return;
            // Shown on the minion that throws, on the target of a spell, or on the player.
            int by = causes[causes.Count - 1]?.Trigger ?? Active;
            int obj = source.Minion != null ? source.Minion.Uid : by < 2 && aimed != null ? aimed.Value : by;
            Land();
            int e = Emit("DICE_THROW", rested.TryGetValue(obj, out int card) ? card : Parent, false, ("int1", obj), ("int2", value), ("int3", sides == 2 ? 2 : sides == 4 ? 3 : 1), ("bool1", false));
            throws.Add(e);
            parents.Add(e);                                  // what comes of it stands under it, and the client waits for the dice
        }

        /// <summary>What follows no longer comes of the last throw of the acting card.</summary>
        void Land() { while (parents.Count > Math.Max(1, scope) && Parent is int e && throws.Contains(e)) parents.RemoveAt(parents.Count - 1); }

        protected override void Resolved()
        {
            Sync();
            (actsFirst, running) = (0, 0);
            Sync();
            if (events == null) return;
            EndAbilities(char.IsLower);
            seenEntry = parents.Count > 1 && born.ContainsValue(parents[1] ?? -1) ? parents[1].Value : 0;
            Land();
            if (parents.Count > 1) parents.RemoveRange(1, parents.Count - 1);           // what answers the card stands under its play
        }

        // ---- the opening ---------------------------------------------------------------------

        Json Info(Card c) => Of(("tradingCardId", TradingId(c.Uid, c.Name)), ("cardInstanceId", c.Uid));

        /// <summary>The human may replace starting cards.</summary>
        internal void Offer() => Send(Init + "MulliganStartEvent", ("cardInfos", Players[Human].Hand.Select(Info).ToList()));

        /// <summary>Both mulligans (card instances of the human, hand indices of the bot), then the Dofus.</summary>
        internal void Exchange(IReadOnlyList<int> humanCards, List<int> botCards)
        {
            int h = Human, b = 1 - Human;
            var before = Players[h].Hand.Select(c => c.Uid).ToList();
            Mulligan(h, Enumerable.Range(0, Players[h].Hand.Count).Where(i => humanCards.Contains(Players[h].Hand[i].Uid)).ToList());
            Mulligan(b, botCards);
            var mine = Players[h].Hand;
            // Start() draws the second player's extra card, which is on top of that deck now
            var bonus = Players[1].Deck[Players[1].Deck.Count - 1];
            deckNames = new Dictionary<int, string>[2];
            for (int p = 0; p < 2; p++)
            {
                seen.Deck[p] = Players[p].Deck.Where(c => p == 0 || c != bonus).Select(c => c.Uid).ToHashSet();
                seen.Hand[p] = Players[p].Hand.Select(c => (c.Uid, c.Name)).ToList();
                deckNames[p] = Players[p].Deck.ToDictionary(c => c.Uid, c => c.Name);
            }
            seen.Hand[1].Add((bonus.Uid, bonus.Name));
            Send(Init + "MulliganDoneByOpponentEvent", ("playerIndex", b), ("cardsChangedCount", botCards.Count), ("additionalCardsCount", b),
                 ("finalCardsIds", Players[b].Hand.Select(c => c.Uid).Concat(b == 1 ? new[] { bonus.Uid } : new int[0]).ToList()));
            Send(Init + "MulliganDoneEvent",
                 ("cardRemovedIds", humanCards.Where(u => before.Contains(u) && !mine.Any(c => c.Uid == u)).ToList()),
                 ("cardAdded", mine.Where(c => !before.Contains(c.Uid)).Select(Info).ToList()),
                 ("additionalCards", h == 1 ? new List<Json> { Info(bonus) } : new List<Json>()));
            Send(Init + "DofusPlacementEvent",
                 ("myDofusesIds", Enumerable.Range(0, ROWS).Select(r => DofusId(h, r)).ToList()),
                 ("opponentDofusesIds", Enumerable.Range(0, ROWS).Select(r => DofusId(b, r)).ToList()),
                 ("myDofuses", Enumerable.Range(0, ROWS).Where(r => Dofus[h][r].Real)
                     .Select(r => Of(("dofusTradingCard", dofusType[h][r].Card), ("rowIndex", r))).ToList()));
        }

        /// <summary>Turn 1 starts: the client said that its board is ready.</summary>
        internal void Begin()
        {
            Started = true;
            Start();
        }
    }
}
