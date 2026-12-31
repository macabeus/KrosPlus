namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;
using KrosPlus.Sim.Live;
using KrosPlus.Sim.Review;
using Json = Dictionary<string, object>;

// The second half of `krosplus sim check`: the offline match does the same step from the same position, and the messages
// it would send to the game are compared with those the server sent. The game animates them one by one, so a step can end
// on the right board and still look wrong. Compared as the client reads them (its ExecutionTree): what it merges is
// merged, what it plays at the same time has no order, what it ignores is left out.
public sealed partial class SimCheck
{
    /// <summary>One thing the client plays.</summary>
    sealed record Shown(string Type, string Text, string Under)
    {
        public string Line => Under == "" ? $"{Type} {Text}" : $"{Type} {Text} < {Under}";
    }

    public sealed record MessageDifference(long Match, int Seq, int Turn, string Card, string Kind, List<string> Lines, List<string> Whole);
    public readonly List<MessageDifference> Messages = new();
    public int MessageSteps;

    // The client does nothing with these, or they say how our own costs are told.
    static readonly HashSet<string> silent = new()
    {
        "CARD_EFFECT_FAILED", "CARD_PLAYED", "FIGHT_ENDED", "LAST_DOFUS_DESTROYED", "TURN_STARTED_READY", "XELOR_CLOCK_UPDATED", "RALLIED",
        "PLAYER_CARD_COST_MODIFIED",
    };
    // Abilities a minion shows as icons: the client keeps them apart from all else, so their place among the rest is not compared.
    static readonly HashSet<string> icons = new() { "NEW_TRIGGERABLE_CAPACITY", "TRIGGERABLE_CAPACITY_ENDED" };
    static readonly HashSet<string> changes = new() { "ATTACK_GAINED", "ARMOR_GAINED", "MOVEMENT_POINT_BOOST", "LIFE_HEALED", "RESISTANCE", "HIT_BOOSTED", "DAMAGE_GAINED" };

    static readonly HashSet<string> alike = new() { "ATTACK_GAINED", "ARMOR_GAINED", "MOVEMENT_POINT_BOOST", "SHOOTER_RANGE", "PROPERTY_UNAPPLIED", "SUMMONING_CHANGED_TEAM" };

    static int cardsFrom => 102;                          // instances 2-91 are the decks, 92-101 the Dofus

    (Dictionary<int, string> Objects, HashSet<int> Cards, Dictionary<Cell, int> CardAt, Dictionary<(string, int), int> Values, Dictionary<Cell, int> WallMp, Dictionary<(bool, Cell), int> Laid) objects;

    /// <summary>The names of everything on the recorded board, by object, and of every card there is, by instance.</summary>
    (Dictionary<int, string> Objects, HashSet<int> Cards, Dictionary<Cell, int> CardAt, Dictionary<(string, int), int> Values, Dictionary<Cell, int> WallMp, Dictionary<(bool, Cell), int> Laid) RecordedObjects()
    {
        var objects = rec.Ground.ToDictionary(o => o.Key, o => LiveGame.ObjectName(o.Value.Owner, o.Value.Name, o.Value.At));
        foreach (var m in rec.Minions.Values) objects[m.Id] = LiveGame.ObjectName(m.Owner, m.Card, new Cell(m.Col, m.Row));
        var values = new Dictionary<(string, int), int>();
        foreach (var m in rec.Minions.Values)
            (values[("ATTACK_GAINED", m.Id)], values[("ARMOR_GAINED", m.Id)], values[("MOVEMENT_POINT_BOOST", m.Id)], values[("HIT_BOOSTED", m.Id)], values[("SHOOTER_RANGE", m.Id)]) = (m.Attack, m.Armor, m.Mp, m.Boost, m.Range);
        var cards = new HashSet<int>(rec.Hand.Concat(rec.Deck).Concat(rec.Minions.Values.Select(m => new List<int> { m.Inst })).SelectMany(x => x));
        return (objects, cards, rec.Minions.Values.GroupBy(m => new Cell(m.Col, m.Row)).ToDictionary(g => g.Key, g => g.First().Inst), values,
            rec.Minions.Values.GroupBy(m => new Cell(m.Col, m.Row)).ToDictionary(g => g.Key, g => g.First().Mp),
            rec.Minions.Values.Select(m => ((true, new Cell(m.Col, m.Row)), m.Id)).Concat(rec.Ground.Select(o => ((false, o.Value.At), o.Key))).GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.First().Item2));
    }

    void CheckMessages(Game before, List<Step> part, string card, Action<Game> act, (Dictionary<int, string> Objects, HashSet<int> Cards, Dictionary<Cell, int> CardAt, Dictionary<(string, int), int> Values, Dictionary<Cell, int> WallMp, Dictionary<(bool, Cell), int> Laid) known, ulong seed)
    {
        MessageSteps++;
        var whole = new List<string>();
        void Differs(string kind, params string[] lines) => Messages.Add(new MessageDifference(id, part[0].Seq, part[0].Turn, card, kind, lines.ToList(), whole));
        LiveGame live;
        var boosts = before.Minions.ToDictionary(m => ("HIT_BOOSTED", m.Uid), m => before.HitBoost(m));
        Dictionary<int, string> ourObjects;
        try
        {
            live = new LiveGame(before, seed, me, before.Minions.Where(m => known.CardAt.ContainsKey(m.Cell)).ToDictionary(m => m.Uid, m => known.CardAt[m.Cell]),
                before.Minions.Where(m => known.WallMp.ContainsKey(m.Cell)).ToDictionary(m => m.Uid, m => known.WallMp[m.Cell]),
                before.Minions.Where(m => known.Laid.ContainsKey((true, m.Cell))).ToDictionary(m => m.Uid, m => known.Laid[(true, m.Cell)]),
                known.Laid.Where(x => !x.Key.Item1).ToDictionary(x => x.Key.Item2, x => x.Value));
            ourObjects = live.ObjectNames();
            act(live);
        }
        catch (Exception e) when (e is not CliError) { Differs("crash", e.GetType().Name + " " + e.Message + e.StackTrace?.Split('\n')[0]); return; }
        var board = live.Phase == "play" ? live.ClientProblems() : new List<string>();
        if (board.Count > 0) { Differs("client's board", board.ToArray()); return; }
        // the AP a turn starts with; the board, compared before, has the recorded ones
        if (live.Phase == "play" && live.Outbox.LastOrDefault(m => m.Type.EndsWith("StartOfTurnEvent")).Body is Json turn && Convert.ToInt32(turn["realActionPoints"]) is var told
            && told != live.Players[Convert.ToInt32(turn["playerIndex"])].Ap) Differs("AP at the start of the turn", $"told {told}");
        var ours = live.Outbox.Where(m => m.Type.EndsWith("GameEventsEvent"))
            .SelectMany(m => Read(((List<object>)m.Body["events"]).Cast<Json>().Select(j => new Told(j)).ToList(), ourObjects, known.Cards, boosts)).ToList();
        // one message may hold several steps, and one step several messages: each has its own numbering
        var theirs = part.SelectMany(s => Read(s.Events.Select(e => new Told(e)).ToList(), known.Objects, known.Cards, known.Values)).ToList();
        // what card was fetched from a deck is not always known, and then it is not found here
        for (int p = 0; p < 2; p++)
            if (unseen[p]) foreach (var x in Without(theirs, ours).Where(x => x.Type == "CARD_MOVED" && x.Text.StartsWith("P" + p) && x.Text.Contains(" hidden deck->"))) theirs.Remove(x);
        CheckCosts(live, Differs);
        if (ours.SequenceEqual(theirs)) return;
        whole = SideBySide(theirs, ours);
        var (extra, missing) = (Without(ours, theirs), Without(theirs, ours));
        foreach (var x in missing) Differs("not sent: " + x.Type + Beneath(x), x.Line);
        foreach (var x in extra) Differs("never sent by the server: " + x.Type + Beneath(x), x.Line);
        if (extra.Count + missing.Count > 0) return;
        for (int i = 0; i < ours.Count; i++)
            if (ours[i] != theirs[i]) { Differs($"order: {theirs[i].Type} before {ours[i].Type}", "the server first: " + theirs[i].Line, "here first:       " + ours[i].Line); return; }
    }

    // ---- the costs shown in the hand ---------------------------------------------------------------

    readonly List<(int Id, int By, bool Set, bool Last, JsonItem Filter)> costs = new();       // what the server told of the player's cards
    readonly HashSet<int> offCost = new();                 // cards whose cost already differed: told once
    public int CostsCompared;

    /// <summary>As the client keeps them (Fighter.AddCardCostModifier).</summary>
    void TakeCosts(List<Step> part)
    {
        foreach (var s in part)
        {
            var stopped = s.Events.Where(e => Type(e) == "EFFECT_STOPPED").Select(e => I(e, "id")).ToHashSet();
            foreach (var e in s.Events)
            {
                if (Type(e) != "PLAYER_CARD_COST_MODIFIED" || I(e, "int1") != me) continue;
                if (e.TryGetProperty("parentId", out var up) && stopped.Contains(up.GetInt32())) { if (I(e, "sint1") == 0) costs.RemoveAll(c => c.Id == I(e, "int2")); }
                else costs.Add((I(e, "int2"), I(e, "sint1"), e.TryGetProperty("bool1", out var set) && set.ValueKind == JsonKind.True,
                    e.TryGetProperty("bool2", out var last) && last.ValueKind == JsonKind.True, JsonItem.Parse(e.GetProperty("string1").GetString()!)));
            }
        }
    }

    /// <summary>The filters that ever came, by the game's own numbers. Null: one that is not known here.</summary>
    static bool? Accepts(JsonItem filter, int inst, CardDef d)
    {
        bool minion = d.IsMinion;
        string name = Registry.Plain(d.Name);
        bool? Named(int data) => named.TryGetValue(data, out var n) ? n == name : null;
        switch (filter.GetProperty("$type").GetString()!.Split('.')[^1])
        {
            case "AllCardsFilter": return true;
            case "CardInstanceFilter": return I(filter, "instanceId") == inst;
            case "NegateCardsFilter": return !Accepts(filter.GetProperty("filter"), inst, d);
            case "SummonCardsFilter": return minion && (I(filter, "summonFamily") is 0 || d.Tags.Any(t => LiveGame.Families.TryGetValue(t, out int f) && f == I(filter, "summonFamily")));
            case "SpellCardsFilter": return minion ? false : I(filter, "spellType") switch { 0 => true, 4 => name is "Orb" or "Golden Orb", 6 => d.Tags.Contains("glyph"), _ => null };
            case "SpecificCardsFilter": return Named(I(filter, "cardDataId"));
            case "MultipleSpecificCardsFilter": bool? any = false; foreach (var x in filter.GetProperty("cardDataId").EnumerateArray()) any |= Named(x.GetInt32()); return any;
            default: return null;
        }
    }
    static readonly Dictionary<int, string> named = new()
    {
        [944] = "Shovel", [798] = "Elixir of Life", [1252] = "Antique Draw", [1137] = "Gobbowl Ball", [56] = "Crobak", [1413] = "Curse",
        [671] = "Activated Explosive Trap", [681] = "Activated Lethal Trap", [950] = "Activated Unsettling Trap",
    };

    /// <summary>What the game shows on each card of the player's hand (Fighter.GetActionPointCostFor).</summary>
    int? CostShown(int inst, string card)
    {
        int cost = Registry.Trading(Registry.IdOf(card)).Cost, printed = cost;
        foreach (var c in costs)
        {
            if (Accepts(c.Filter, inst, Registry.Get(card)) is not bool yes) return null;
            if (!yes) continue;
            if (c.Set && c.Last) return c.By;
            cost = c.Set ? c.By : cost + c.By;
        }
        return Math.Max(0, cost);
    }

    void CheckCosts(LiveGame live, Action<string, string[]> differs)
    {
        if (live.Phase != "play") return;
        foreach (var c in live.Players[me].Hand)
        {
            if (!rec.Hand[me].Contains(c.Uid) || NameOf(c.Uid) != c.Name || CostShown(c.Uid, c.Name) is not int cost) continue;
            CostsCompared++;
            int ours = live.CostOf(me, c);
            if (ours == cost) offCost.Remove(c.Uid);
            else if (offCost.Add(c.Uid)) differs("cost shown", new[] { $"card {c.Uid} {c.Name}: the server {cost}, here {ours}" });
        }
    }

    /// <summary>"-" only the server says it, "+" only the offline match does.</summary>
    static List<string> SideBySide(List<Shown> theirs, List<Shown> ours)
    {
        var same = new int[theirs.Count + 1, ours.Count + 1];
        for (int a = theirs.Count - 1; a >= 0; a--)
            for (int b = ours.Count - 1; b >= 0; b--)
                same[a, b] = theirs[a] == ours[b] ? same[a + 1, b + 1] + 1 : Math.Max(same[a + 1, b], same[a, b + 1]);
        var lines = new List<string>();
        int i = 0, j = 0;
        while (i < theirs.Count || j < ours.Count)
            if (i < theirs.Count && j < ours.Count && theirs[i] == ours[j]) { lines.Add("  " + theirs[i++].Line); j++; }
            else if (j >= ours.Count || i < theirs.Count && same[i + 1, j] >= same[i, j + 1]) lines.Add("- " + theirs[i++].Line);
            else lines.Add("+ " + ours[j++].Line);
        return lines;
    }

    static string Beneath(Shown x) => x.Under == "" ? "" : " < " + x.Under.Split(' ')[0];

    static List<Shown> Without(List<Shown> all, List<Shown> those)
    {
        var left = those.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        return all.Where(x => !left.TryGetValue(x, out int n) || (left[x] = n - 1) < 0).ToList();
    }

    /// <summary>One event, from the recording or from the offline match.</summary>
    sealed class Told
    {
        readonly JsonItem? theirs;
        readonly Json? ours;
        public Told(JsonItem e) { theirs = e; }
        public Told(Json e) { ours = e; }
        object? Get(string k) => ours!.TryGetValue(k, out var v) ? v : null;
        public string Type => theirs is JsonItem e ? e.GetProperty("eventType").GetString()! : (string)ours!["eventType"];
        public bool Has(string k) => theirs is JsonItem e ? e.TryGetProperty(k, out _) : Get(k) != null;
        public int Int(string k) => theirs is JsonItem e ? I(e, k) : Get(k) is object v ? Convert.ToInt32(v) : 0;
        public bool Bool(string k) => theirs is JsonItem e ? e.TryGetProperty(k, out var b) && b.ValueKind == JsonKind.True : Get(k) is true;
        public string Text(string k) => theirs is JsonItem e ? e.TryGetProperty(k, out var t) && t.ValueKind == JsonKind.String ? t.GetString()! : "" : Get(k) as string ?? "";
        public (int Before, int After) Change(string k) =>
            theirs is JsonItem e ? e.TryGetProperty(k, out var c) ? (I(c, "valueBefore"), I(c, "valueAfter")) : (0, 0)
            : Get(k) is Json j ? ((int)j["valueBefore"], (int)j["valueAfter"]) : (0, 0);
        public JsonItem? Json(string k) =>
            theirs is JsonItem e ? e.TryGetProperty(k, out var o) && o.ValueKind == JsonKind.Object ? o : (JsonItem?)null : Get(k) is Json j ? JsonItem.Parse(JsonItem.Write(j)) : (JsonItem?)null;
        public string At(string k) =>
            theirs is JsonItem e ? e.TryGetProperty(k, out var c) ? $"{I(c, "x")},{I(c, "y")}" : "" : Get(k) is Json j ? $"{j["x"]},{j["y"]}" : "";
    }

    /// <summary>Where a card is played, or what it points at.</summary>
    static string Place(Told e, string k)
    {
        if (e.Json(k) is not JsonItem l) return "";
        string kind = l.GetProperty("locType").GetString() ?? "";
        return kind == "CELL" ? $"{I(l.GetProperty("cell"), "x")},{I(l.GetProperty("cell"), "y")}" : kind == "ROW" ? "row " + I(l, "rowIndex") : kind == "COLUMN" ? "column " + I(l, "columnIndex") : kind;
    }

    /// <summary>A spell on a row: the server's own opponent (Training) names the cell of a minion on it, a player the row.</summary>
    static string RowOf(Told e)
    {
        string at = Place(e, "location1");
        return at.Split(',') is { Length: 2 } cell ? "row " + cell[1] : at;
    }

    /// <summary>What the client plays for these events, in words that are the same for both sides.</summary>
    List<Shown> Read(List<Told> events, Dictionary<int, string> objects, HashSet<int> cards, Dictionary<(string, int), int> values)
    {
        var all = new List<(Shown Shown, string Group, string Concerned)>();
        var shownIcons = new List<Shown>();
        var ended = new HashSet<int>();
        var byId = new Dictionary<int, (Told E, string Label)>();
        // objects are named by where they were when the step began; the new ones by where they came
        string Object(int o) => o < 2 ? "P" + o : o is >= 92 and <= 101 ? $"Dofus P{(o - 92) / 5} {(o - 92) % 5}" : objects.TryGetValue(o, out var n) ? n : "?";
        string Card(int inst, int trading, int from = 0) => from is 3 or 6 ? "card " + (trading == 0 ? "hidden" : Registry.Plain(Registry.NameOf(trading) ?? "?")) : (inst < cardsFrom || cards.Contains(inst) ? "card " + inst : "new card") + (trading == 0 ? " hidden" : " " + Registry.Plain(Registry.NameOf(trading) ?? "?").Replace(" Token", ""));
        foreach (var e in events)
        {
            string t = e.Type;
            // the end of an effect: the client undoes what stands under it
            bool stopped = false;
            var change = e.Change("valueModification1");
            string under = "";
            for (int? up = e.Has("parentId") ? e.Int("parentId") : null; up is int u && byId.TryGetValue(u, out var parent); up = parent.E.Has("parentId") ? parent.E.Int("parentId") : null)
            {
                if (parent.E.Type == "EFFECT_STOPPED") { stopped |= up == e.Int("parentId"); continue; }
                if (silent.Contains(parent.E.Type)) continue;
                under = parent.Label;
                break;
            }
            int o = e.Int("int1");
            string text;
            switch (t)
            {
                case "NEW_SUMMON":
                    objects[o] = LiveGame.ObjectName(e.Int("int2"), Registry.NameOf(e.Int("uint1")) ?? "?", CellOf(e.At("cellCoord1")));
                    text = objects[o] + (e.Bool("bool1") ? " new" : "");
                    objects[o] = "new " + objects[o];
                    break;
                case "NEW_A_O_E":
                    text = objects[o] = LiveGame.ObjectName(e.Int("int2"), Registry.Trading(e.Int("uint1"))?.Name ?? "?", CellOf(e.At("cellCoord1")));
                    objects[o] = "new " + text;
                    break;
                case "CARD_TO_BE_PLAYED": text = $"P{e.Int("int2")} {Registry.Plain(Registry.NameOf(e.Int("uint1")) ?? "?")} on {(Registry.Known(Registry.NameOf(e.Int("uint1")) ?? "") && Registry.Get(Registry.NameOf(e.Int("uint1"))).Target == "row" ? RowOf(e) : Place(e, "location1"))} {Place(e, "location2")}".TrimEnd(); break;
                case "CARD_MOVED": text = $"P{o} {Card(e.Int("int2"), e.Int("uint1"), e.Int("int3"))} {Zone(e.Int("int3"))}->{Zone(e.Int("int4"))}"; break;
                case "BANISHED_CARD_EVENT": text = $"P{o}"; break;
                case "DAMAGE":
                    values[("ARMOR_GAINED", o)] = e.Change("valueModification2").After;
                    text = $"{Object(o)} {e.Change("valueModification1")} {e.Change("valueModification2")} from {Object(e.Int("int2"))}"; break;
                case "FIGHT_STARTED": text = $"{Object(o)} with {Object(e.Int("int2"))}{(e.Bool("bool1") ? " both" : "")}"; break;
                case "FIGHT_ATTACK": case "PHORZERKER_TRANSFORMATION": text = $"{Object(o)} -> {Object(e.Int("int2"))}"; break;
                case "FIGHT_OBJECT_MOVED": text = $"{Object(o)} {e.At("cellCoord1")} -> {e.At("cellCoord2")} {e.Text("movementType1")}".TrimEnd(); break;
                case "FIGHT_OBJECT_REMOVED": text = $"{Object(o)} {(e.Bool("bool1") ? "destroyed" : "taken away")}"; break;
                case "A_O_E_ACTIVATED": text = $"{Object(o)} by {Object(e.Int("triggerer"))}"; break;
                case "DOFUS_REVEALED": text = $"{Object(o)} {(e.Int("int2") > 0 ? "real" : "fake")}"; break;
                case "DICE_THROW": text = $"{Object(o)} {e.Int("int2")} kind {e.Int("int3")}"; break;
                case "SHOOTER_RANGE": text = $"{Object(o)} {(e.Bool("bool1") ? "range " + e.Change("valueModification2").After : "no range")}"; break;
                case "PROPERTY_APPLIED": case "PROPERTY_UNAPPLIED": text = $"{Object(o)} property {e.Int("int2")}"; break;
                case "SUMMON_FAMILIES_MODIFIED": text = $"{Object(o)} family {e.Int("int2")}"; break;
                case "PERSISTENT_FX": text = $"{Object(o)} fx {e.Int("int2")} {e.Bool("bool1")}"; break;
                case "SUMMONING_CHANGED_TEAM": text = $"{Object(o)} to P{e.Int("int2")}"; break;
                case "CARD_COUNTER_CREATED": text = $"{Counted(o)} {e.Int("int2")}"; break;
                case "CARD_COUNTER_CHANGED": text = $"{Counted(o)} {e.Change("valueModification1")}"; break;
                case "DYNAMIC_CARD_VALUES": text = $"{e.Int("int2")} {e.Int("int3")} {e.Int("int4")} {e.Int("int5")}"; break;
                case "NEW_TRIGGERABLE_CAPACITY": text = $"{Object(o)} {e.Text("triggerableCapacityType1")}"; break;
                case "TURN_STARTED": case "TURN_ENDED": case "MOVEMENT_PHASE_STARTED": case "A_P_RESERVE_USED": text = $"P{e.Int("int2")}"; break;
                default: text = Object(o) + (e.Has("valueModification1") ? " " + e.Change("valueModification1") : ""); break;
            }
            string Counted(int inst) => inst < cardsFrom || cards.Contains(inst) ? "card " + inst : "new card";
            byId[e.Int("id")] = (e, t + " " + text);
            if (t == "EFFECT_STOPPED" || silent.Contains(t)) continue;
            if (t == "TRIGGERABLE_CAPACITY_ENDED" && !ended.Add(e.Int("int2"))) continue;           // some are told up to five times
            if (icons.Contains(t)) { shownIcons.Add(new Shown(t, text, under)); continue; }
            // It does the same to undo these as to do them, but the server then gives only the new value.
            if (stopped && t == "ACTION_POINTS_GAINED") continue;
            bool undone = stopped;
            if (alike.Contains(t)) stopped = false;
            if (t == "SHOOTER_RANGE")
            {
                // the server tells the same range again when what it depends on is counted again
                int range = e.Bool("bool1") ? e.Change("valueModification2").After : 1;
                if (values.TryGetValue((t, o), out int reach) && reach == range) continue;
                values[(t, o)] = range;
            }
            string type = stopped ? t + " (undone)" : t, concerned = o.ToString();
            if (changes.Contains(t))
            {
                if (undone && values.TryGetValue((t, o), out int had)) change.Before = had;
                values[(t, o)] = change.After;
            }
            if (changes.Contains(t))
            {
                // the client adds up what happens to one minion in a row
                if (all.Count > 0 && all[^1].Concerned == concerned && all[^1].Shown.Type == type && merging is var (from, to) && to == change.Before)
                {
                    change.Before = from;
                    all.RemoveAt(all.Count - 1);
                    merging = change;
                }
                if (change.Before == change.After) continue;                 // and shows nothing when nothing changes
                merging = change;
                text = $"{Object(o)} {change}";
            }
            if (t == "FIGHT_OBJECT_MOVED")
            {
                if (all.Count > 0 && all[^1].Concerned == concerned && all[^1].Shown.Type == type && all[^1].Shown.Text.Split(" -> ") is var way && way[1] == e.At("cellCoord1") + " " + e.Text("movementType1"))
                {
                    under = all[^1].Shown.Under;
                    all.RemoveAt(all.Count - 1);
                    text = $"{way[0]} -> {e.At("cellCoord2")} {e.Text("movementType1")}";
                }
            }
            string group = t == "CARD_MOVED" ? type + e.Int("int3") + e.Int("int4") : type + under;
            all.Add((new Shown(type, text, under), group, concerned));
        }
        // neighbours of one kind play at the same time
        var sorted = new List<Shown>();
        for (int i = 0; i < all.Count;)
        {
            int n = i + 1;
            while (n < all.Count && all[n].Group == all[i].Group) n++;
            sorted.AddRange(all.GetRange(i, n - i).Select(x => x.Shown).OrderBy(x => x.Line, StringComparer.Ordinal));
            i = n;
        }
        sorted.AddRange(shownIcons.OrderBy(x => x.Line, StringComparer.Ordinal));
        return sorted;
    }

    (int From, int To) merging;

    static Cell CellOf(string at) { var x = at.Split(','); return at == "" ? new Cell(0, 0) : new Cell(int.Parse(x[0]), int.Parse(x[1])); }
    static string Zone(int z) => z switch { 0 => "nowhere", 1 => "hand", 2 => "deck", 3 => "graveyard", 4 => "other hand", 5 => "other deck", 6 => "other graveyard", 7 => "board", _ => "?" };
}
