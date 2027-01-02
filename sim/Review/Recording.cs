#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using KrosPlus.Sim.Live;

namespace KrosPlus.Sim.Review
{
/// <summary>
/// A recorded match, played again by the simulator from the messages the server sent. After each step (a play, an end of
/// turn) the simulated match is put back on the recorded one, but keeps what the events do not tell (counters, temporary
/// bonuses, changed costs). `krosplus sim check` compares the steps (SimCheck); the match review looks at the turns.
/// </summary>
public class Recording
{
    public const string UNKNOWN = "Comen Goe@2452";             // stands for a card nobody ever saw; the number keeps it apart from the real one
    const int HAND = 1, DECK = 2, GRAVE = 3, BOARD = 7;

    // ---- what the events tell ----------------------------------------------------------------------

    protected sealed class RecMinion
    {
        public int Id, Inst, Owner, Col, Row, Attack, Life, Armor, Mp, Range = 1, Resistance, Boost;
        public string Card = "";
        public bool Silenced, New = true;
        public RecMinion Copy() => (RecMinion)MemberwiseClone();
    }

    protected sealed class Recorded
    {
        public readonly Dictionary<int, RecMinion> Minions = new();
        public readonly Dictionary<int, (string Name, int Owner, Cell At, int Inst)> Ground = new();
        /// <summary>TURN_STARTED (its int1) -> the AP the player really has: what Cactana takes is told nowhere else.</summary>
        public readonly Dictionary<int, int> StartAp = new();
        int started;
        public readonly (int Player, int Row)[] DofusAt = Enumerable.Range(0, 10).Select(i => (i / 5, i % 5)).ToArray();
        public readonly int[] DofusLife = Enumerable.Repeat(5, 10).ToArray();
        public readonly bool[] Destroyed = new bool[10], Shield = new bool[10], Revealed = new bool[10];
        public readonly bool?[] Real = new bool?[10];
        public readonly List<int>[] Hand = { new(), new() }, Deck = { new(), new() }, Grave = { new(), new() };
        public readonly int[] Ap = new int[2], Reserve = new int[2], Seeds = new int[2];
        public bool Over;
        readonly Dictionary<int, (int Attack, int Life, int Mp)> dynamic = new();     // merged minions, by instance

        static int I(JsonItem e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonKind.Number ? v.GetInt32() : 0;
        static bool B(JsonItem e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonKind.True;
        static int After(JsonItem e, int n) => e.TryGetProperty("valueModification" + n, out var v) ? I(v, "valueAfter") : 0;
        static Cell At(JsonItem e, string k) => e.TryGetProperty(k, out var v) ? new Cell(I(v, "x"), I(v, "y")) : new Cell(0, 0);

        List<int> Zone(int p, int where) => where switch { HAND => Hand[p], DECK => Deck[p], GRAVE => Grave[p], 4 => Hand[1 - p], 5 => Deck[1 - p], 6 => Grave[1 - p], _ => null };

        public void Take(JsonItem e)
        {
            string t = e.GetProperty("eventType").GetString();
            int o = I(e, "int1");
            Minions.TryGetValue(o, out var m);
            bool dofus = o >= 92 && o <= 101 && m == null;
            switch (t)
            {
                case "NEW_SUMMON":
                    var c = Registry.Trading(I(e, "uint1"));
                    var at = At(e, "cellCoord1");
                    Minions[o] = new RecMinion { Id = o, Inst = I(e, "int3"), Owner = I(e, "int2"), Card = Registry.NameOf(I(e, "uint1")) ?? "?", Col = at.Col, Row = at.Row, Attack = c?.Attack ?? 0, Life = c?.Life ?? 1, Mp = c?.Mp ?? 0 };
                    if (dynamic.TryGetValue(I(e, "int3"), out var own)) (Minions[o].Attack, Minions[o].Life, Minions[o].Mp) = own;
                    break;
                case "DYNAMIC_CARD_VALUES": dynamic[o] = (I(e, "int4"), I(e, "int3"), I(e, "int5")); break;
                case "FIGHT_OBJECT_MOVED":
                    var to = At(e, "cellCoord2");
                    if (m != null) (m.Col, m.Row) = (to.Col, to.Row);
                    else if (Ground.TryGetValue(o, out var slid)) Ground[o] = (slid.Name, slid.Owner, to, slid.Inst);
                    else if (dofus) DofusAt[o - 92] = (DofusAt[o - 92].Player, to.Row);
                    break;
                case "FIGHT_OBJECT_REMOVED":
                    if (dofus) { Destroyed[o - 92] = true; DofusLife[o - 92] = 0; }
                    Minions.Remove(o);
                    Ground.Remove(o);
                    break;
                case "SUMMONING_CHANGED_TEAM": if (m != null) m.Owner = I(e, "int2"); break;
                case "DAMAGE":
                    if (m != null) (m.Life, m.Armor) = (After(e, 1), After(e, 2)); else if (dofus) DofusLife[o - 92] = After(e, 1);
                    break;
                case "LIFE_HEALED": if (m != null) m.Life = After(e, 1); else if (dofus) DofusLife[o - 92] = After(e, 1); break;
                case "ARMOR_GAINED": if (m != null) m.Armor = After(e, 1); break;
                case "ATTACK_GAINED": if (m != null) m.Attack = After(e, 1); break;
                case "MOVEMENT_POINT_BOOST": if (m != null) m.Mp = After(e, 1); break;
                case "RESISTANCE": if (m != null) m.Resistance = After(e, 1); break;
                case "PROPERTY_APPLIED": if (dofus && I(e, "int2") == 4) Shield[o - 92] = true; break;
                case "PROPERTY_UNAPPLIED": if (dofus && I(e, "int2") == 4) Shield[o - 92] = false; break;
                case "HIT_BOOSTED": if (m != null) m.Boost = After(e, 1); break;
                case "SHOOTER_RANGE": if (m != null) m.Range = B(e, "bool1") ? After(e, 2) : 1; break;
                case "FIGHT_OBJECT_SILENCED": if (m != null) m.Silenced = true; break;
                case "ACTION_POINTS_USED": case "ACTION_POINTS_GAINED": case "ACTION_POINTS_LOST": Ap[o] = After(e, 1); break;
                case "TURN_STARTED": started = o; break;
                case "ACTION_POINTS_GAINED_FOR_TURN": Ap[o] = StartAp.TryGetValue(started, out int real) ? real : After(e, 1); break;
                case "A_P_RESERVE_MODIFIED": Reserve[o] = After(e, 1); break;
                case "SEED_RESERVE_MODIFIED": Seeds[o] = After(e, 1); break;
                case "NEW_A_O_E": Ground[o] = (Registry.Trading(I(e, "uint1"))?.Name ?? "?", I(e, "int2"), At(e, "cellCoord1"), I(e, "int3")); break;
                case "DOFUS_REVEALED": if (dofus) { Revealed[o - 92] = true; Real[o - 92] = I(e, "int2") > 0; } break;
                case "A_P_RESERVE_USED": Reserve[I(e, "int2")] = 0; break;
                case "LAST_DOFUS_DESTROYED": Over = true; break;
                case "CARD_MOVED":
                    int inst = I(e, "int2");
                    if (o is 0 or 1)
                    {
                        for (int p = 0; p < 2; p++) { Hand[p].Remove(inst); Deck[p].Remove(inst); Grave[p].Remove(inst); }
                        Zone(o, I(e, "int4"))?.Add(inst);
                    }
                    break;
            }
        }
    }

    protected sealed class Step { public int Seq, Turn; public List<JsonItem> Events = new(); public JsonItem Root => Events[0]; }

    // ---- one match ---------------------------------------------------------------------------------

    readonly Dictionary<int, string> names = new();        // card instance -> name, from the whole recording
    readonly Dictionary<int, string> orbs = new();         // cards that merged, and what came of it
    protected readonly Recorded rec = new();
    protected readonly int me;
    protected Game sim;
    public Recording(int me) { this.me = me; }
    protected readonly bool[] unseen = new bool[2];

    protected static int I(JsonItem e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonKind.Number ? v.GetInt32() : 0;
    protected static string Type(JsonItem e) => e.GetProperty("eventType").GetString();
    static int After(JsonItem e) => e.TryGetProperty("valueModification1", out var v) ? I(v, "valueAfter") : 0;
    protected string NameOf(int inst) => names.TryGetValue(inst, out var n) ? n : UNKNOWN;

    void Learn(int inst, int trading) { if (inst != 0 && trading != 0 && Registry.NameOf(trading) is string n) names[inst] = n; }

    /// <summary>Plays the recorded messages again: their number, turn, class name and JSON, in order.</summary>
    public void Follow(IEnumerable<(int Seq, int Turn, string Type, string Json)> messages)
    {
        var steps = new List<Step>();
        int? realAp = null;
        foreach (var r in messages)
        {
            var body = JsonItem.Parse(r.Json);
            string type = r.Type.Substring(r.Type.LastIndexOf('.') + 1);
            if (type == "StartOfTurnEvent") realAp = I(body, "realActionPoints");
            if (body.TryGetProperty("events", out var events))
            {
                var all = events.EnumerateArray();
                // one message may tell several steps: a client that fell behind gets a whole turn at once
                bool first = true;
                foreach (var e in all)
                {
                    if (first || !e.TryGetProperty("parentId", out _) && roots.Contains(Type(e))) steps.Add(new Step { Seq = r.Seq, Turn = r.Turn });
                    steps[steps.Count - 1].Events.Add(e);
                    if (Type(e) == "TURN_STARTED" && realAp is int real) { rec.StartAp[I(e, "int1")] = real; realAp = null; }
                    first = false;
                }
                var fused = new HashSet<int>(all.Where(e => Type(e) == "CARD_FUSION").Select(e => I(e, "id")));
                foreach (var e in all)
                {
                    if (Type(e) == "CARD_MOVED" && fused.Contains(I(e, "parentId")) && Registry.NameOf(I(e, "relatedTradingCardId")) is string orb)
                        orbs[I(e, "int2")] = I(e, "int4") == 0 ? orb : orb == "Orb" ? "Golden Orb" : "Necronomigore";
                    // Eternity puts spells back: whatever they are, they are not minions
                    if (Type(e) == "CARD_MOVED" && I(e, "int2") <= 91 && I(e, "int3") is HAND or 4 && I(e, "int4") is DECK or 5 && Registry.NameOf(I(e, "relatedTradingCardId")) == "Eternity") names.TryAdd(I(e, "int2"), "Eternity");
                    if (Type(e) is "CARD_MOVED") Learn(I(e, "int2"), I(e, "uint1"));
                    if (Type(e) is "NEW_SUMMON" or "CARD_TO_BE_PLAYED") Learn(I(e, "int3"), I(e, "uint1"));
                    if (e.TryGetProperty("relatedCardInstance", out _)) { int i = I(e, "relatedCardInstance"); if (!names.ContainsKey(i)) Learn(i, I(e, "relatedTradingCardId")); }
                }
            }
            else Setup(r.Seq, type, body, me);
        }
        foreach (var o in orbs) names.TryAdd(o.Key, o.Value);
        Play(steps);
    }

    static readonly HashSet<string> roots = new() { "CARD_TO_BE_PLAYED", "A_P_RESERVE_USED", "TURN_ENDED", "MOVEMENT_PHASE_STARTED", "TURN_STARTED" };

    // by godId
    static readonly string[] godNames = { null, "Iop", "Cra", "Eniripsa", "Ecaflip", "Enutrof", "Sram", "Xelor", "Sacrieur", "Feca", "Sadida" };
    readonly string[] gods = new string[2];

    void Setup(int seq, string type, JsonItem body, int me)
    {
        if (type == "GameStartedEvent")
            foreach (var p in body.List("players"))
                if (I(p, "index") is 0 or 1 && I(p, "godId") is int god && god > 0 && god < godNames.Length) gods[I(p, "index")] = godNames[god];
        void Cards(string k, List<int> to, bool add)
        {
            if (!body.TryGetProperty(k, out var list)) return;
            foreach (var x in list.EnumerateArray()) { int i = I(x, "cardInstanceId"); Learn(i, I(x, "tradingCardId")); if (add) to.Add(i); }
        }
        switch (type)
        {
            case "MulliganStartEvent":
                Cards("cardInfos", rec.Hand[me], true);
                Start = new Opening { Gods = gods, Hand = rec.Hand[me].Select(NameOf).ToList(), Seq = seq, End = seq };
                break;
            case "MulliganChoiceCmd": if (Start != null && !Start.Chosen) (Start.Seq, Start.End, Start.Chosen) = (seq, seq, true); break;
            case "MulliganDoneEvent":
                if (Start != null)
                {
                    if (!Start.Chosen) Start.Seq = Start.End = seq;
                    var dealt = rec.Hand[me].ToList();
                    Start.Swapped = body.List("cardRemovedIds").Select(x => dealt.IndexOf(x.GetInt32())).Where(i => i >= 0).OrderBy(i => i).ToList();
                    Start.Drawn = body.List("cardAdded").Concat(body.List("additionalCards")).Select(x => Registry.NameOf(I(x, "tradingCardId"))).Where(n => n != null).ToList();
                }
                if (body.TryGetProperty("cardRemovedIds", out var gone)) foreach (var x in gone.EnumerateArray()) rec.Hand[me].Remove(x.GetInt32());
                Cards("cardAdded", rec.Hand[me], true); Cards("additionalCards", rec.Hand[me], true);
                break;
            case "MulliganDoneByOpponentEvent": rec.Hand[1 - me].AddRange(body.GetProperty("finalCardsIds").EnumerateArray().Select(x => x.GetInt32())); break;
            case "DofusPlacementEvent":
                for (int r = 0; r < 5; r++) rec.Real[me * 5 + r] = false;
                foreach (var d in body.GetProperty("myDofuses").EnumerateArray()) rec.Real[me * 5 + I(d, "rowIndex")] = true;
                break;
        }
    }

    // A real or fake Dofus nobody saw: any choice that leaves 3 real ones.
    bool[] RealOnes(int p)
    {
        var all = Enumerable.Range(p * 5, 5).Select(i => rec.Real[i]).ToArray();
        int left = 3 - all.Count(x => x == true);
        return all.Select(x => x ?? left-- > 0).ToArray();
    }

    void Play(List<Step> steps)
    {
        // the reveals to come are known from the start, so that the simulator deals the right Dofus
        foreach (var e in steps.SelectMany(s => s.Events)) if (Type(e) == "DOFUS_REVEALED" && I(e, "int1") is >= 92 and <= 101) rec.Real[I(e, "int1") - 92] = I(e, "int2") > 0;
        int first = steps.FindIndex(s => Type(s.Root) == "TURN_STARTED");
        if (first < 0) return;
        // the decks: 45 instances each, numbered in order
        rec.Reserve[1] = 1;
        for (int i = 0; i <= first; i++) foreach (var e in steps[i].Events) rec.Take(e);
        for (int p = 0; p < 2; p++) for (int i = 2 + p * 45; i <= 46 + p * 45; i++) if (!rec.Hand[p].Contains(i) && !rec.Hand[1 - p].Contains(i) && !rec.Deck[p].Contains(i)) rec.Deck[p].Add(i);
        var none = Enumerable.Repeat(UNKNOWN, 45).ToList();
        sim = new Game(none, none, 1) { Phase = "play", Round = 1, TurnId = 1, Active = I(steps[first].Root, "int2"), uid = 1000000, Log = null, Stats = null };
        sim.Gods = gods;                                 // the unknown cards would all be taken for Ecaflip's
        for (int p = 0; p < 2; p++) { var real = RealOnes(p); for (int r = 0; r < 5; r++) sim.Dofus[p][r].Real = real[r]; }
        Repair(sim);
        for (int i = first + 1; i < steps.Count && !rec.Over; i++)
        {
            string root = Type(steps[i].Root);
            var part = new List<Step> { steps[i] };
            void WholeEnd() { while (Type(part[part.Count - 1].Root) != "TURN_STARTED" && i + 1 < steps.Count && Type(steps[i + 1].Root) is "TURN_ENDED" or "MOVEMENT_PHASE_STARTED" or "TURN_STARTED") part.Add(steps[++i]); }
            if (root == "TURN_ENDED" || root == "MOVEMENT_PHASE_STARTED") 
            {
                WholeEnd();
                if (Type(part[part.Count - 1].Root) != "TURN_STARTED" && !part.SelectMany(s => s.Events).Any(e => Type(e) == "LAST_DOFUS_DESTROYED")) return;      // someone gave up
                bool mine = sim.Active == me;
                if (mine) CloseTurn(part[0].Turn, part[0].Seq, true);
                var end = TurnEnd(part);
                Do(part, "end of turn", g => g.Act(GameAction.End));
                if (end == null) continue;
                Done(end);
                if (!mine) came = end; else if (Decisions.Count > 0) Decisions[Decisions.Count - 1].Ended = end;
            }
            else if (root == "A_P_RESERVE_USED")
            {
                if (I(steps[i].Root, "int2") == me) Note(null, -1, null, null, part);
                Do(part, "reserve", g => g.Act(GameAction.Reserve));
            }
            else if (root == "CARD_TO_BE_PLAYED")
            {
                if (i + 1 < steps.Count && Type(steps[i + 1].Root) == "TURN_ENDED" && NameOf(I(steps[i].Root, "int3")) is string n && EndsTurn(n)) WholeEnd();
                PlayCard(part);
                if (sim.Active != me || rec.Over) CloseTurn(part[0].Turn, part[0].Seq, false);      // a card ended the turn, or the match
            }
            else { foreach (var e in steps[i].Events) rec.Take(e); Repair(sim); }
        }
    }

    // ---- the turns, for the match review --------------------------------------------------------------

    /// <summary>One play of the recording. Card null: the reserve was used.</summary>
    public sealed class Noted
    {
        public string Card;
        public int Uid = -1, Seq, Turn;                  // Uid -1: a Seed
        public Place A, B;
        public Game Before, After;
        public Action<Game> Act;
        public int[] Choices;
        /// <summary>It threw a die, or told its player something new: a card drawn, a Dofus shown, what luck decided.</summary>
        public bool Dice, News;
        /// <summary>For the end of a turn: what was thrown, the cards that threw it, and the enemy's Dofus that it showed, by row.</summary>
        public int[] Thrown;
        public List<string> Throwers;
        public List<(int Row, bool Real)> Showed;
    }

    /// <summary>What the player did between two moments of learning something: a whole turn, or a part of it.</summary>
    public sealed class Decision
    {
        public int Turn, Part, Parts, Seq, End;          // Seq: the message of its first play, End: of its last
        public Game Start;
        public readonly List<Noted> Did = new List<Noted>();
        public bool Last;                                // the turn ended here
        public int Drawn = -1;                           // the card drawn as the turn started
        public Noted Came, Ended;                        // the end of the enemy's turn before it, and of this one, when dice were thrown there
    }

    /// <summary>The mulligan: the cards dealt, which of them were replaced (by place), and what came for them, with the second player's additional card last.</summary>
    public sealed class Opening
    {
        public string[] Gods;
        public List<string> Hand, Drawn = new List<string>(), Deck = new List<string>();      // Deck: all cards of the player, filled in by the review
        public List<int> Swapped;                        // null: the recording does not tell
        public int Seq, End;                             // the message with the choice
        internal bool Chosen;
    }
    public Opening Start;

    /// <summary>Collect Decisions and EnemyDice; `sim check` does not need them.</summary>
    public bool Keep;
    public readonly List<Decision> Decisions = new List<Decision>();
    public readonly List<Noted> EnemyDice = new List<Noted>();
    /// <summary>What happened to the match in the end, as the simulator saw it.</summary>
    public Game End => sim;
    /// <summary>The end of an enemy turn with dice after which the player had no turn any more.</summary>
    public Noted LastEnd => came;
    readonly List<Noted> turn = new List<Noted>();
    int drawn = -1;
    Noted came;

    // Minions walk and fight as a turn ends, and "end of turn" and "start of turn" effects work: null without dice.
    Noted TurnEnd(List<Step> part)
    {
        if (!Keep) return null;
        var events = part.SelectMany(s => s.Events).ToList();
        var dice = events.Where(e => Type(e) == "DICE_THROW").ToList();
        if (dice.Count == 0) return null;
        var n = new Noted { Before = sim.Clone(3), Seq = part[0].Seq, Turn = part[0].Turn, Dice = true, Thrown = dice.Select(e => I(e, "int2")).ToArray(), Showed = new List<(int, bool)>() };
        n.Throwers = dice.Select(e => Registry.NameOf(I(e, "relatedTradingCardId"))).Where(x => x != null).Select(x => Registry.Plain(x).Replace(" Token", "")).Distinct().ToList();
        foreach (var e in events)
            if (Type(e) == "DOFUS_REVEALED" && I(e, "int1") is >= 92 and <= 101 && rec.DofusAt[I(e, "int1") - 92] is var at && at.Player != me) n.Showed.Add((at.Row, I(e, "int2") > 0));
        return n;
    }

    readonly HashSet<int> thrown = new();                // from the own deck to the discard pile, this turn
    void Note(string card, int uid, Place a, Place b, List<Step> part)
    {
        if (!Keep) return;
        var events = part.SelectMany(s => s.Events).ToList();
        // A card of the own deck that is thrown away and comes back in the same turn (Second Wind, twice) is as good as drawn.
        bool back = false;
        foreach (var e in events.Where(e => Type(e) == "CARD_MOVED" && I(e, "int1") == me))
            if (I(e, "int3") == DECK && I(e, "int4") == GRAVE) thrown.Add(I(e, "int2"));
            else if (I(e, "int3") == GRAVE && I(e, "int4") == HAND && thrown.Contains(I(e, "int2"))) back = true;
        turn.Add(new Noted
        {
            Card = card, Uid = uid, A = a, B = b, Before = sim.Clone(3), Seq = part[0].Seq, Turn = part[0].Turn, Dice = events.Any(e => Type(e) == "DICE_THROW"),
            News = back || events.Any(e => Type(e) == "DICE_THROW" || Type(e) == "DOFUS_REVEALED" || Type(e) == "CARD_MOVED" && I(e, "int1") == me && I(e, "int3") == DECK && I(e, "int4") == HAND),
        });
    }

    void CloseTurn(int number, int seq, bool ended)
    {
        if (!Keep || !ended && turn.Count == 0) return;
        var parts = new List<Decision>();
        var now = new Decision();
        foreach (var n in turn)
        {
            if (now.Did.Count == 0) (now.Start, now.Seq) = (n.Before, n.Seq);
            now.Did.Add(n);
            now.End = n.Seq;
            if (n.News) { parts.Add(now); now = new Decision(); }
        }
        if (now.Did.Count == 0 && ended) (now.Start, now.Seq) = (sim.Clone(3), seq);
        if (now.Start != null) { now.Last = true; now.End = seq; parts.Add(now); }
        for (int i = 0; i < parts.Count; i++) (parts[i].Turn, parts[i].Part, parts[i].Parts) = (number, i + 1, parts.Count);
        if (parts.Count > 0) { (parts[0].Drawn, parts[0].Came) = (drawn, came); came = null; }
        Decisions.AddRange(parts);
        turn.Clear();
        thrown.Clear();
    }

    // Cards after which "your turn ends".
    static bool EndsTurn(string card) => card is "Hour of Glory" or "Time Theft" ? false : ends.Contains(Registry.Plain(card));
    static readonly HashSet<string> ends = new() { "Quiver" };

    static Place PlaceOf(JsonItem e, string k) => !e.TryGetProperty(k, out var l) || l.ValueKind != JsonKind.Object ? null : new Place
    {
        Kind = l.GetProperty("locType").GetString(), Row = I(l, "rowIndex"), Y = l.TryGetProperty("cell", out var c) ? I(c, "y") : 0,
        X = l.TryGetProperty("cell", out c) ? I(c, "x") : I(l, "columnIndex"),
    };

    void PlayCard(List<Step> part)
    {
        var e = part[0].Root;
        int p = I(e, "int2"), inst = I(e, "int3");
        string card = Registry.NameOf(I(e, "uint1")) ?? "?";
        var (a, b) = (PlaceOf(e, "location1"), PlaceOf(e, "location2"));
        bool seed = card == "Seed";
        int paid = part[0].Events.Where(x => Type(x) == "ACTION_POINTS_USED").Select(x => rec.Ap[p] - After(x)).FirstOrDefault();
        // after Eternal Rest the price is what leaves the discard pile
        if (sim.PaysWithPile(p) && Registry.Known(card)) paid = part[0].Events.TakeWhile(x => Type(x) != "NEW_SUMMON").Count(x => Type(x) == "CARD_MOVED" && I(x, "int1") == p && I(x, "int3") == GRAVE && I(x, "int4") == 0 && I(x, "parentId") == 0) - Registry.Get(card).Banishes;
        var extra = new List<string>();
        if (!seed)
        {
            int i = sim.Players[p].Hand.FindIndex(c => c.Uid == inst);
            if (i < 0) { sim.Players[p].Hand.Add(new Card(card, inst)); i = sim.Players[p].Hand.Count - 1; }
            var c = sim.Players[p].Hand[i];
            if (c.Name != card) c.Name = card;
            int cost = sim.CostOf(p, c);
            if (cost != paid) { extra.Add($"cost: paid {paid}, simulated {cost}"); c.CostSet = null; c.CostDelta = 0; c.CostDelta = paid - sim.CostOf(p, c); }
        }
        if (card == "Eternity")
        {
            // fewer minions came than spells went back: no minion is left in the deck
            var moved = part[0].Events.Where(x => Type(x) == "CARD_MOVED" && I(x, "int1") == p).ToList();
            var came = moved.Where(x => I(x, "int3") == DECK && I(x, "int4") == HAND).Select(x => I(x, "int2")).ToHashSet();
            if (came.Count < moved.Count(x => I(x, "int3") == HAND && I(x, "int4") == DECK))
                foreach (var c in sim.Players[p].Deck) if (c.Name == UNKNOWN && !came.Contains(c.Uid)) { c.Name = "Eternity"; names.TryAdd(c.Uid, "Eternity"); }
        }
        bool mine = p == me, dice = !mine && Keep && part.SelectMany(s => s.Events).Any(x => Type(x) == "DICE_THROW");
        if (mine) Note(card, seed ? -1 : inst, a, b, part);
        else if (dice && !seed)
        {
            var before = sim.Clone(3);
            before.Players[p].Hand.First(c => c.Uid == inst).Shown = true;       // it was played: no guess may replace it
            EnemyDice.Add(new Noted { Card = card, Uid = inst, Before = before, Seq = part[0].Seq, Turn = part[0].Turn, Dice = true });
        }
        Do(part, card, g =>
        {
            g.TargetOptional = true;
            try
            {
                int i = g.Players[p].Hand.FindIndex(c => c.Uid == inst);
                g.Act(seed ? GameAction.Plant(Target.At(new Cell(a!.X, a.Y))) : LiveMatch.ActionOf(g, p, i, a, b), g.LoadedChoices);
            }
            finally { g.TargetOptional = false; g.Pointed = default; }
        }, extra);
        if (mine && turn.Count > 0) { var n = turn[turn.Count - 1]; Done(n); n.News = n.News || ByLuck(n.Before, me, n.Act, n.Choices); }
        else if (dice && !seed) Done(EnemyDice[EnemyDice.Count - 1]);
    }

    /// <summary>Did luck decide something that the player then saw? The same play with other dice: the board, the Dofus or the own hand come out otherwise.</summary>
    public static bool ByLuck(Game before, int me, Action<Game> act, int[] choices = null)
    {
        string first = null;
        for (ulong k = 1; k <= 12; k++)
        {
            var g = before.Clone(k);
            g.LoadedChoices = choices;
            g.Choosers = new Func<Game, int, IReadOnlyList<string>, string, int?>[] { (_, _, _, _) => 0, (_, _, _, _) => 0 };        // a choice is no luck
            try { act(g); } catch (IllegalPlayException) { return false; }
            string now = Seen(g, me);
            if (first != null && now != first) return true;
            first = now;
        }
        return false;
    }

    static string Seen(Game g, int me) => string.Join("|", g.Minions.Select(m => $"{m.Owner} {m.Card} {m.Cell} {m.Attack} {m.Life} {m.Armor} {m.Mp}").OrderBy(x => x, StringComparer.Ordinal))
        + "/" + string.Join("|", g.Objects.Items().Select(o => $"{o.Cell} {o.Value.Name}").OrderBy(x => x, StringComparer.Ordinal))
        + "/" + string.Join("|", g.Dofus.SelectMany(side => side).Select(d => $"{d.Life} {d.Revealed}"))
        + "/" + string.Join("|", g.Players[me].Hand.Select(c => c.Name).OrderBy(x => x, StringComparer.Ordinal));

    void Done(Noted n) => (n.Act, n.Choices, n.After) = (did, chosen, sim.Clone(3));
    Action<Game> did;                                    // the last step, and the choices in it that fit the recording
    int[] chosen;

    void Do(List<Step> part, string card, Action<Game> act, List<string> extra = null)
    {
        var events = part.SelectMany(s => s.Events).ToList();
        var dice = events.Where(e => Type(e) == "DICE_THROW").Select(e => I(e, "int2")).ToList();
        // cards that an effect took out of a deck, from wherever it found them
        var fetched = events.Where(e => Type(e) == "CARD_MOVED" && I(e, "relatedTradingCardId") != 0).Select(e => I(e, "int2")).ToHashSet();
        // the cards that left each deck, in order
        var left = new[] { 0, 1 }.Select(p => events.Where(e => Type(e) == "CARD_MOVED" && (I(e, "int1") == p && I(e, "int3") == DECK || I(e, "int1") != p && I(e, "int3") == 5)).Select(e => I(e, "int2")).ToList()).ToArray();
        // what went from a discard pile onto the deck and was drawn again was not there before
        var laid = events.Where(e => Type(e) == "CARD_MOVED" && I(e, "int3") == 3 && I(e, "int4") == DECK).Select(e => I(e, "int2")).ToHashSet();
        foreach (var l in left) l.RemoveAll(laid.Contains);
        for (int p = 0; p < 2; p++) unseen[p] = card != "reserve" && left[p].Any(i => NameOf(i) == UNKNOWN) && (part.Count == 1 || left[p].Count > 1);
        var before = sim;
        int newFrom = events.Where(e => Type(e) == "CARD_MOVED" && I(e, "int3") == 0).Select(e => I(e, "int2")).DefaultIfEmpty(int.MaxValue).Min();
        foreach (var m in rec.Minions.Values) m.New = false;
        Before();
        foreach (var e in events) rec.Take(e);
        hardened = new HashSet<int>(events.Where(e => Type(e) == "RESISTANCE").Select(e => I(e, "int1")));
        Taken(part);
        Game best = null;
        List<string> bad = null;
        int with = 0;                                    // the k that came out best
        void Load(Game g, int k)
        {
            for (int p = 0; p < 2; p++)
            {
                var deck = before.Players[p].Deck.Select(c => c.Clone()).ToList();
                foreach (int inst in Enumerable.Reverse(left[p]))
                {
                    int i = deck.FindIndex(c => c.Uid == inst);
                    var c = i >= 0 ? deck[i] : new Card(NameOf(inst), inst);
                    if (i >= 0) deck.RemoveAt(i);
                    if (k / 24 % 2 == 1 && fetched.Contains(inst)) deck.Insert(0, c); else deck.Add(c);
                }
                g.Players[p].Deck = deck;
            }
            g.LoadedDice = new Queue<int>(dice);
            g.LoadedCells = card == "Kwismas Queen" ? new Queue<Cell>(events.Where(e => Type(e) == "NEW_A_O_E").Select(e => new Cell(I(e.GetProperty("cellCoord1"), "x"), I(e.GetProperty("cellCoord1"), "y")))) : null;
            g.LoadedChoices = k % 4 == 0 ? null : new[] { k % 4, k / 4 % 6 };
        }
        for (int k = 0; k < 200 && (bad == null || bad.Count > 0); k++)
        {
            var g = before.Clone((ulong)(k + 1));
            Load(g, k);
            List<string> now;
            try { act(g); now = Compare(g, newFrom); }
            catch (IllegalPlayException e) { now = new List<string> { "refused: " + e.Message, "", "", "", "", "", "" }; }
            catch (Exception e) { now = new List<string> { "crash: " + e.GetType().Name + " " + e.Message + e.StackTrace?.Split('\n')[0], "", "", "", "", "" }; }
            if (bad == null || now.Count < bad.Count) (best, bad, with) = (g, now, k);
        }
        if (bad.Count == 0) Exact(before, part, card, g => { Load(g, with); act(g); }, (ulong)(with + 1));
        bad.RemoveAll(x => x == "");
        if (extra != null) bad.AddRange(extra);
        Checked(part, card, bad);
        sim = bad.Any(b => b.StartsWith("refused") || b.StartsWith("crash")) ? before : best;
        sim.LoadedDice = null; sim.LoadedCells = null;
        (did, chosen) = (act, with % 4 == 0 ? null : new[] { with % 4, with / 4 % 6 });
        var turn = events.LastOrDefault(e => Type(e) == "TURN_STARTED");
        if (turn.ValueKind != JsonKind.Undefined && sim.Active != I(turn, "int2")) { sim.Active = I(turn, "int2"); sim.TurnId++; if (sim.Active == 0) sim.Round++; }
        foreach (var m in rec.Minions.Values) if (sim.MinionAt(m.Col, m.Row) is Minion s && Faded(m, s, sim)) m.Resistance = sim.ResistanceOf(s);
        if (!rec.Over) Repair(sim);
        CheaperOnes(events, before);
        if (Keep && Type(part[part.Count - 1].Root) == "TURN_STARTED" && sim.Active == me)
        {
            var came = part[part.Count - 1].Events.Where(e => Type(e) == "CARD_MOVED" && I(e, "int1") == me && I(e, "int3") == DECK && I(e, "int4") == HAND).ToList();
            drawn = came.Count == 1 && sim.Players[me].Hand.Any(c => c.Uid == I(came[0], "int2")) ? I(came[0], "int2") : -1;
        }
    }

    /// <summary>A cost change names its card, also one nobody has seen; the simulator may have picked another.</summary>
    void CheaperOnes(List<JsonItem> events, Game before)
    {
        var named = events.Where(e => Type(e) == "PLAYER_CARD_COST_MODIFIED" && e.TryGetProperty("string1", out var f) && f.GetString().Contains("instanceId"))
            .Select(e => (Inst: I(JsonItem.Parse(e.GetProperty("string1").GetString()), "instanceId"), By: I(e, "sint1"))).Where(n => n.By != 0).ToList();
        if (named.Count == 0 || named.Select(n => n.Inst).Distinct().Count() != named.Count) return;
        var had = before.Players.SelectMany(p => p.Hand.Concat(p.Deck)).ToDictionary(c => c.Uid, c => c.CostDelta);
        var now = sim.Players.SelectMany(p => p.Hand.Concat(p.Deck)).ToDictionary(c => c.Uid);
        var changed = now.Values.Where(c => had.TryGetValue(c.Uid, out int was) && was != c.CostDelta).ToList();
        // as many cards by as much, only not the same ones
        if (!changed.Select(c => c.CostDelta - had[c.Uid]).OrderBy(x => x).SequenceEqual(named.Select(n => n.By).OrderBy(x => x)) || !named.All(n => now.ContainsKey(n.Inst))) return;
        foreach (var c in changed) c.CostDelta = had[c.Uid];
        foreach (var (inst, by) in named) now[inst].CostDelta += by;
    }

    /// <summary>For SimCheck: a step is about to be taken from the recording; it was taken; it came out exactly as recorded; how each one came out.</summary>
    protected virtual void Before() { }
    protected virtual void Taken(List<Step> part) { }
    protected virtual void Exact(Game before, List<Step> part, string card, Action<Game> act, ulong seed) { }
    protected virtual void Checked(List<Step> part, string card, List<string> differences) { }

    // ---- simulated against recorded ------------------------------------------------------------------

    static string Show(string card, int owner, int col, int row) => $"P{owner} {card}@{col},{row}";

    HashSet<int> hardened = new();        // the minions whose RESISTANCE the message tells
    /// <summary>What a minion has only next to others (Poo) goes with them, and the server does not say so.</summary>
    bool Faded(RecMinion m, Minion s, Game g) => s.Def.SelfAura != null && !hardened.Contains(m.Id) && g.ResistanceOf(s) < m.Resistance;

    List<string> Compare(Game g, int newFrom)
    {
        var bad = new List<string>();
        foreach (var m in rec.Minions.Values)
        {
            var s = g.MinionAt(m.Col, m.Row);
            string who = Show(m.Card, m.Owner, m.Col, m.Row);
            if (s == null || Registry.Plain(s.Card).Replace(" Token", "") != Registry.Plain(m.Card) || s.Owner != m.Owner) { bad.Add($"{who} recorded, simulated {(s == null ? "nothing" : Show(s.Card, s.Owner, s.Col, s.Row))}"); bad.Add(""); continue; }
            void Same(string what, int recorded, int simulated) { if (recorded != simulated) bad.Add($"{who} {what}: recorded {recorded}, simulated {simulated}"); }
            if (!rec.Over) Same("attack", m.Attack, g.AttackOf(s));          // once it is decided nothing tells what auras take back
            Same("life", m.Life, s.Life);
            Same("armor", m.Armor, s.Armor);
            if (!g.IsWall(s) && !rec.Over) Same("mp", m.Mp, g.MpOf(s));
            Same("range", m.Range, g.RangeOf(s));
            if (!Faded(m, s, g)) Same("resistance", m.Resistance, g.ResistanceOf(s));
            if (m.Silenced != s.Silenced) bad.Add($"{who} silenced: recorded {m.Silenced}");
        }
        foreach (var s in g.Minions) if (!rec.Minions.Values.Any(m => m.Col == s.Col && m.Row == s.Row)) { bad.Add($"{Show(s.Card, s.Owner, s.Col, s.Row)} simulated, recorded nothing"); bad.Add(""); }
        for (int i = 0; i < 10; i++)
        {
            var (p, r) = rec.DofusAt[i];
            if (rec.DofusLife[i] != g.Dofus[p][r].Life) bad.Add($"P{p} Dofus {r}: recorded {rec.DofusLife[i]}, simulated {g.Dofus[p][r].Life}");
            if (rec.Revealed[i] != g.Dofus[p][r].Revealed && !rec.Destroyed[i] && !rec.Over) bad.Add($"P{p} Dofus {r} shown: recorded {rec.Revealed[i]}");
        }
        if (rec.Over || g.Phase != "play") { if (rec.Over != (g.Phase == "over")) bad.Add(rec.Over ? "the match ended" : "simulated: the match ended"); return bad; }
        for (int p = 0; p < 2; p++)
        {
            var pl = g.Players[p];
            if (p == g.Active && rec.Ap[p] != pl.Ap) bad.Add($"P{p} AP: recorded {rec.Ap[p]}, simulated {pl.Ap}");
            if (rec.Reserve[p] != pl.Reserve) bad.Add($"P{p} reserve: recorded {rec.Reserve[p]}, simulated {pl.Reserve}");
            if (rec.Seeds[p] != pl.Seeds) bad.Add($"P{p} seeds: recorded {rec.Seeds[p]}, simulated {pl.Seeds}");
            // a card nobody ever saw came out of the deck, perhaps because of what it is
            if (unseen[p]) continue;
            if (rec.Hand[p].Count != pl.Hand.Count) bad.Add($"P{p} hand: recorded {rec.Hand[p].Count}, simulated {pl.Hand.Count} ({string.Join(", ", pl.Hand.Where(c => !rec.Hand[p].Contains(c.Uid)))})");
            else
            {
                // the cards new to the hand, where the recording names them
                var made = pl.Hand.Where(c => !rec.Hand[p].Contains(c.Uid)).Select(c => Registry.Plain(c.Name)).ToList();
                foreach (int inst in rec.Hand[p].Where(i => pl.Hand.All(c => c.Uid != i)))
                    if (NameOf(inst) is var n && n != UNKNOWN && pl.Hand.All(c => c.Name != UNKNOWN || rec.Hand[p].Contains(c.Uid)) && !made.Remove(Registry.Plain(n))) bad.Add($"P{p} hand: recorded {n}, simulated {string.Join(", ", pl.Hand.Where(c => !rec.Hand[p].Contains(c.Uid)))}");
            }
            if (rec.Deck[p].Count != pl.Deck.Count) bad.Add($"P{p} deck: recorded {rec.Deck[p].Count}, simulated {pl.Deck.Count}");
            int grave = rec.Grave[p].Count, mine = pl.Discard.Count(n => !g.Def(n).Token);
            if (grave != mine) bad.Add($"P{p} graveyard: recorded {grave}, simulated {mine}");
        }
        var there = rec.Ground.Values.Where(o => !AtHome(o.Name, o.At)).Select(o => $"{o.Name} of P{o.Owner} at {o.At}").ToHashSet();
        var have = g.Objects.Items().Select(o => $"{o.Value.Name} of P{o.Value.Owner} at {o.Cell}").ToHashSet();
        foreach (var x in there.Except(have)) bad.Add(x + " recorded");
        foreach (var x in have.Except(there)) bad.Add(x + " simulated");
        for (int p = 0; p < 2; p++) for (int r = 0; r < 5; r++)
            if (g.Prisms[p][r] != rec.Ground.Values.Any(o => AtHome(o.Name, o.At) && o.At.Col == Game.SummonCol(p) && o.At.Row == r)) bad.Add($"P{p} prism {r}: simulated {g.Prisms[p][r]}");
        return bad;
    }

    /// <summary>A prism on a summoning column; Attraction leaves others in between.</summary>
    protected static bool AtHome(string name, Cell at) => name.EndsWith(" Prism") && (at.Col == Game.SummonCol(0) || at.Col == Game.SummonCol(1));

    int IdAt(Minion m) => rec.Minions.Values.FirstOrDefault(r => r.Col == m.Col && r.Row == m.Row)?.Id ?? int.MaxValue;

    /// <summary>Puts the simulated match on the recorded position.</summary>
    void Repair(Game g)
    {
        foreach (var s in g.Minions.ToList())
            if (!rec.Minions.Values.Any(m => m.Col == s.Col && m.Row == s.Row && m.Owner == s.Owner && m.Card == s.Card.Replace(" Token", ""))) { g.Minions.Remove(s); if (g.Grid[s.Cell] == s) g.Grid.Remove(s.Cell); s.OnBoard = false; }
        foreach (var m in rec.Minions.Values)
        {
            if (g.MinionAt(m.Col, m.Row) != null) continue;
            var s = new Minion(++g.uid, m.Card, m.Owner, m.Col, m.Row, m.New ? g.TurnId : g.TurnId - 1);
            g.Minions.Add(s);
            g.Grid.Put(s.Cell, s);
        }
        foreach (var m in rec.Minions.Values) { var s = g.MinionAt(m.Col, m.Row); s.Silenced = m.Silenced; s.Life = m.Life; s.MaxLife = Math.Max(s.MaxLife, m.Life); s.Armor = m.Armor; }
        // the server lets them act in the order they came
        g.Minions.Sort((a, b) => IdAt(a).CompareTo(IdAt(b)));
        for (int k = 0; k < 2; k++)
            foreach (var m in rec.Minions.Values)
            {
                var s = g.MinionAt(m.Col, m.Row);
                s.Attack += m.Attack - g.AttackOf(s);
                if (!g.IsWall(s)) s.Mp += m.Mp - g.MpOf(s);
                if (m.Range != g.RangeOf(s)) s.Range += m.Range - g.RangeOf(s);
                s.Resistance += m.Resistance - g.ResistanceOf(s);
            }
        for (int i = 0; i < 10; i++)
        {
            var (p, r) = rec.DofusAt[i];
            var d = g.Dofus[p][r];
            d.Life = rec.DofusLife[i];
            if (rec.Shield[i] != d.Counters.On("shield")) d.Counters["shield"] = rec.Shield[i] ? 1 : 0;
            if (rec.Destroyed[i] != d.Destroyed) d.Destroyed = rec.Destroyed[i];
            d.Revealed = rec.Revealed[i] || rec.Destroyed[i];
            if (rec.Real[i] is bool real && d.Real != real) d.Real = real;
        }
        for (int p = 0; p < 2; p++)
        {
            var pl = g.Players[p];
            pl.Ap = rec.Ap[p]; pl.Reserve = rec.Reserve[p]; pl.Seeds = rec.Seeds[p];
            var pool = pl.Hand.Concat(pl.Deck).ToList();
            List<Card> Zone(List<int> want, List<Card> had, bool ordered)
            {
                var all = new List<Card>();
                // a card made by an effect and never named: what the simulator made there
                foreach (int inst in want.Where(i => i > 101 && !names.ContainsKey(i) && pool.All(x => x.Uid != i)))
                    if (had.FirstOrDefault(x => x.Uid >= 1000000 && pool.Contains(x) && x.Name != UNKNOWN && !want.Any(i => NameOf(i) == x.Name && pool.All(y => y.Uid != i))) is Card made) { made.Uid = inst; names[inst] = made.Name; }
                foreach (int inst in want)
                {
                    var c = pool.FirstOrDefault(x => x.Uid == inst) ?? had.FirstOrDefault(x => x.Uid >= 1000000 && x.Name == NameOf(inst) && pool.Contains(x));
                    if (c != null) { pool.Remove(c); c.Uid = inst; if (NameOf(inst) != UNKNOWN && c.Name != NameOf(inst)) c.Name = NameOf(inst); } else c = new Card(NameOf(inst), inst);
                    all.Add(c);
                }
                return ordered ? all.OrderBy(c => had.IndexOf(c)).ToList() : all;
            }
            var (hand, deck) = (pl.Hand.ToList(), pl.Deck.ToList());
            pl.Hand = Zone(rec.Hand[p], hand, false);
            pl.Deck = Zone(rec.Deck[p], deck, true);
            pl.Discard.Clear(); pl.Discard.AddRange(rec.Grave[p].Select(NameOf).ToList());
        }
        foreach (var (at, _) in g.Objects.Items()) g.Objects.Remove(at);
        g.Prisms = new[] { new bool[5], new bool[5] };
        foreach (var (_, o) in rec.Ground.OrderBy(x => x.Key))               // the oldest first: Crail's Glyphs strike in that order
            if (AtHome(o.Name, o.At)) { for (int p = 0; p < 2; p++) if (o.At.Col == Game.SummonCol(p)) g.Prisms[p][o.At.Row] = true; }
            else g.Objects.Put(o.At, new GroundObject(o.Name, o.Owner));
        g.Phase = "play"; g.Winner = null;
    }

}
}
