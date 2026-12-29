using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;

// A match played one command at a time against the bot. The file of a match holds the decks, the
// seed and the player's moves; every command plays it again from the start, which gives the same
// match. The state shown is what the player would see: never the opponent's hand, deck or real Dofus.
public sealed class SimPlay
{
    sealed class ChoiceNeeded : Exception
    {
        public string Prompt = "";
        public List<string> Options = new();
    }

    public sealed class Step { public string Action = ""; public List<int> Choices = new(); }

    public readonly string Id;
    Deck mine = null!, theirs = null!;
    int seed, me;
    readonly List<Step> steps = new();      // the first one is the mulligan
    public Game Game = null!;
    Bot bot = null!;
    Queue<int> answers = new();
    ChoiceNeeded? pending;

    SimPlay(string id) { Id = id; }

    public static string Folder => Path.Combine(Paths.Home, "sim");
    static string FileOf(string id) => id.Length > 0 && id.All(c => char.IsLetterOrDigit(c) || c is '-' or '_') ? Path.Combine(Folder, id + ".json")
        : throw new CliError("a match id is made of letters, digits, - and _");

    // ---- the file ----------------------------------------------------------------------------

    public static SimPlay New(string? id, Deck mine, Deck theirs, int seed, bool first, bool force)
    {
        id ??= Enumerable.Range(1, 100000).Select(n => "g" + n).First(n => !File.Exists(FileOf(n)));
        if (File.Exists(FileOf(id)) && !force) throw new CliError($"match {id} already exists (--force replaces it)");
        var m = new SimPlay(id) { mine = DeckOf(DeckJson(mine)), theirs = DeckOf(DeckJson(theirs)), seed = seed, me = first ? 0 : 1 };
        m.Replay();
        m.Save();
        return m;
    }

    public static SimPlay Load(string id)
    {
        if (!File.Exists(FileOf(id))) throw new CliError($"no match \"{id}\". Start one: krosplus sim play new <deck> --vs <deck>");
        var o = JsonNode.Parse(File.ReadAllText(FileOf(id)))!;
        var m = new SimPlay(id) { mine = DeckOf(o["mine"]!), theirs = DeckOf(o["theirs"]!), seed = (int)o["seed"]!, me = (int)o["me"]! };
        foreach (var s in (JsonArray)o["steps"]!) m.steps.Add(new Step { Action = (string)s!["action"]!, Choices = ((JsonArray)s["choices"]!).Select(c => (int)c!).ToList() });
        m.Replay();
        return m;
    }

    void Save()
    {
        Directory.CreateDirectory(Folder);
        var o = new JsonObject
        {
            ["mine"] = DeckJson(mine), ["theirs"] = DeckJson(theirs), ["seed"] = seed, ["me"] = me,
            ["steps"] = new JsonArray(steps.Select(s => (JsonNode)new JsonObject { ["action"] = s.Action, ["choices"] = new JsonArray(s.Choices.Select(c => (JsonNode)c).ToArray()) }).ToArray()),
        };
        File.WriteAllText(FileOf(Id), o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    // The cards in the deck's own order: the shuffle starts from it.
    static JsonObject DeckJson(Deck d) => new() { ["name"] = d.Key ?? d.Name, ["god"] = d.God, ["cards"] = SimDecks.Strings(d.Cards), ["policy"] = d.Policy.ToString() };

    static Deck DeckOf(JsonNode o)
    {
        var d = new Deck(null, (string?)o["god"], (string)o["name"]!, ((JsonArray)o["cards"]!).Select(c => (string)c!));
        SimDecks.Apply(d.Policy, new[] { (string)o["policy"]! });
        return d;
    }

    public static IEnumerable<string> Ids => Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).OrderBy(n => n, StringComparer.Ordinal) : Array.Empty<string>();

    // ---- playing -----------------------------------------------------------------------------

    void Replay()
    {
        Game = me == 0 ? new Game(mine.Cards, theirs.Cards, (ulong)seed) : new Game(theirs.Cards, mine.Cards, (ulong)seed);
        Game.Check = true;
        Game.Choosers[me] = (game, p, options, prompt) =>
        {
            if (game.IsCopy) return null;                       // the bot's look-ahead
            if (answers.Count > 0) return answers.Dequeue();
            throw new ChoiceNeeded { Prompt = prompt, Options = options.ToList() };
        };
        bot = Planner.For(theirs.Policy.Clone());
        pending = null;
        Game.Mulligan(1 - me, bot.Mulligan(Game.SeenBy(1 - me), 1 - me));
        for (int i = 0; i < steps.Count; i++)
        {
            try { Run(steps[i]); }
            catch (ChoiceNeeded c) when (i == steps.Count - 1) { pending = c; }
            catch (IllegalPlayException e) { throw new CliError($"match {Id} cannot be played again with this version of the simulator ({steps[i].Action}: {e.Message})"); }
        }
    }

    void Run(Step s)
    {
        answers = new Queue<int>(s.Choices);
        if (s.Action.StartsWith("mulligan"))
        {
            Game.Mulligan(me, s.Action.Split(' ').Skip(1).Select(int.Parse));
            Game.Start();
        }
        else if (s.Action == "concede") Game.Concede(me);
        else Game.Act(GameAction.Parse(s.Action));
        while (Game.Phase == "play" && Game.Active != me) Runner.TakeTurn(Game, bot);
    }

    /// <summary>One move. A choice that a card asks for stops it half way; Choose() goes on from there.</summary>
    void Do(string action)
    {
        steps.Add(new Step { Action = action });
        try { Run(steps[^1]); }
        catch (ChoiceNeeded c) { pending = c; }
        catch (IllegalPlayException e) { throw new CliError(e.Message); }
        Save();
    }

    public void Mulligan(string which)
    {
        if (steps.Count > 0) throw new CliError("the mulligan is already done");
        var cards = new List<int>();
        if (which is not ("none" or "-" or ""))
            foreach (var w in which.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                cards.Add(int.TryParse(w, out int i) && i >= 0 && i < Game.Players[me].Hand.Count ? i : throw new CliError($"\"{w}\" is not a card of the starting hand (0 to {Game.Players[me].Hand.Count - 1})"));
        Do("mulligan" + string.Concat(cards.Select(c => " " + c)));
    }

    /// <summary>A number of the list, or the text of an action ("play Shesearch 8,2", "end", "reserve").</summary>
    public void Act(string typed)
    {
        NeedTurn();
        var actions = Game.LegalActions();
        if (int.TryParse(typed, out int n))
        {
            if (n < 1 || n > actions.Count) throw new CliError($"no action {n} (1 to {actions.Count})");
            Do(actions[n - 1].ToString());
            return;
        }
        static string Plain(string s) => string.Join(" ", s.ToLowerInvariant().Replace(">", " > ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        string q = Plain(typed);
        if (q is "end" or "reserve") { Act(actions, q == "end" ? GameAction.End : GameAction.Reserve); return; }
        var texts = actions.Select(a => Plain(Game.DescribeAction(a, me))).ToList();
        List<int> Where(Func<string, bool> f) => Enumerable.Range(0, texts.Count).Where(i => f(texts[i])).ToList();
        var found = Where(t => t == q);
        if (found.Count != 1) found = Where(t => t.StartsWith(q));
        if (found.Count == 0) found = Where(t => q.Split(' ').Where(w => w != ">").All(w => t.Split(' ', '@').Contains(w)));
        // The same card twice in hand gives the same texts.
        if (found.Count > 1 && found.Select(i => texts[i]).Distinct().Count() == 1) found = found.Take(1).ToList();
        if (found.Count == 0) throw new CliError($"no legal action matches \"{typed}\"");
        if (found.Count > 1) throw new CliError($"\"{typed}\" can be: " + string.Join("; ", found.Take(20).Select(i => $"{i + 1} = {texts[i]}")));
        Do(actions[found[0]].ToString());
    }

    void Act(List<GameAction> legal, GameAction a) { if (!legal.Contains(a)) throw new CliError($"\"{a}\" is not possible now"); Do(a.ToString()); }

    public void Concede() { if (steps.Count == 0) throw new CliError("do the mulligan first"); if (Game.Over) throw new CliError("the match is over"); if (pending != null) throw new CliError("answer the card's choice first: " + ChoiceText()); Do("concede"); }

    public void Choose(string typed)
    {
        if (pending == null) throw new CliError("no card is waiting for a choice");
        int i = int.TryParse(typed, out int n) ? n : pending.Options.FindIndex(o => string.Equals(Game.Names(o, me), typed, StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i >= pending.Options.Count) throw new CliError($"no option \"{typed}\". " + ChoiceText());
        steps[^1].Choices.Add(i);
        Replay();
        Save();
    }

    void NeedTurn()
    {
        if (pending != null) throw new CliError("answer the card's choice first: " + ChoiceText());
        if (Game.Phase == "mulligan") throw new CliError($"do the mulligan first: krosplus sim play mulligan {Id} <cards to replace, e.g. 0,2, or none>");
        if (Game.Over) throw new CliError("the match is over");
    }

    string ChoiceText() => $"{pending!.Prompt}: " + string.Join(", ", pending.Options.Select((o, i) => $"{i} = {Game.Names(o, me)}")) + $" (krosplus sim play choose {Id} <number>)";

    public bool Over => Game.Over;
    public bool Waiting => pending != null;

    // ---- what the player sees ------------------------------------------------------------------

    public int LogLength => pending != null ? 0 : Game.Log.Count;
    /// <summary>The log since line `from` as the player read it.</summary>
    public string NewsFrom(int from) => Game.LogText(me, from).Trim('\n');
    public string LogFrom(int from) => Game.LogText(Game.Over && from == 0 ? null : me, from);

    /// <summary>The bot's opinion of the legal plays, best first: what it would gain, by its own measure.</summary>
    public List<(string Action, double Gain)> Hint()
    {
        NeedTurn();
        var best = new List<(string, double)>();
        var adviser = new Bot(mine.Policy.Clone());
        adviser.OnDecision = (g, scored) => { if (best.Count == 0) best.AddRange(scored.OrderByDescending(s => s.Total).Take(8).Select(s => ((s.NeedsReserve ? "use reserve, then " : "") + Game.DescribeAction(s.Action, me), Math.Round(s.Total, 2)))); };
        adviser.Decide(Game.SeenBy(me), me);
        return best;
    }

    public string Text(bool allActions)
    {
        var b = new StringBuilder();
        if (Game.Phase == "mulligan")
        {
            b.AppendLine($"Match {Id}: {mine.Name} against {theirs.Name}, seed {seed}. You go {(me == 0 ? "first" : "second")}. Starting hand:");
            for (int i = 0; i < Game.Players[me].Hand.Count; i++) b.AppendLine($"  {i} = {SimCards.Line(Game.Players[me].Hand[i].Name)}");
            b.AppendLine($"Next: krosplus sim play mulligan {Id} <cards to replace, e.g. 0,2, or none>");
            return b.ToString();
        }
        if (pending != null) return "A card asks for a choice. " + ChoiceText() + "\n";
        b.AppendLine(Game.Render(me)).AppendLine();
        if (Game.Over) { b.AppendLine($"The match is over: {Winner()} ({Game.WinReason}), {Game.Round} turns."); return b.ToString(); }
        var actions = Game.LegalActions();
        b.AppendLine($"Legal actions (krosplus sim play act {Id} <number or text>...):");
        if (allActions) for (int i = 0; i < actions.Count; i++) b.AppendLine($"  {i + 1} = {Game.DescribeAction(actions[i], me)}");
        else
        {
            var groups = new List<(string Label, List<string> Items)>();
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a.Kind != ActionKind.Play) { groups.Add(($"{i + 1} = {Game.DescribeAction(a, me)}", new List<string>())); continue; }
                var card = Game.CardOf(me, a);
                string label = $"{card.Name} [{Game.CostOf(me, card)} AP]" + (a.Cell.IsNone ? "" : a.Target.IsNone ? " at" : $" at {a.Cell}, target") + (a.Cell.IsNone && !a.Target.IsNone ? " on" : "");
                string item = a.Target.IsNone ? a.Cell.IsNone ? $"{i + 1}" : $"{i + 1}={a.Cell}" : $"{i + 1}={Game.Names(Game.DescribeTarget(a.Target), me)}";
                int g = groups.FindIndex(x => x.Label == label);
                if (g < 0) { groups.Add((label, new List<string>())); g = groups.Count - 1; }
                groups[g].Items.Add(item);
            }
            foreach (var (label, items) in groups) b.AppendLine("  " + label + (items.Count > 0 ? ": " + string.Join("  ", items) : ""));
        }
        return b.ToString();
    }

    string Winner() => Game.Winner == Game.DRAW ? "draw" : Game.Winner == me ? "you won" : "the bot won";

    public JsonObject State()
    {
        var o = new JsonObject { ["id"] = Id, ["deck"] = mine.Name, ["opponent"] = theirs.Name, ["seed"] = seed, ["youGoFirst"] = me == 0, ["phase"] = pending != null ? "choice" : Game.Phase };
        if (pending != null)
        {
            o["choice"] = new JsonObject { ["prompt"] = pending.Prompt, ["options"] = SimDecks.Strings(pending.Options.Select(x => Game.Names(x, me))) };
            return o;
        }
        var pl = Game.Players[me];
        var foe = Game.Players[1 - me];
        bool play = Game.Phase == "play";
        o["turn"] = Game.Round;
        if (Game.Over) { o["result"] = Game.Winner == Game.DRAW ? "draw" : Game.Winner == me ? "victory" : "defeat"; o["reason"] = Game.WinReason; }
        o["you"] = new JsonObject
        {
            ["ap"] = pl.Ap, ["reserve"] = pl.Reserve, ["seeds"] = pl.Seeds, ["deck"] = pl.Deck.Count, ["discard"] = SimDecks.Strings(pl.Discard), ["dofus"] = DofusJson(me),
            ["hand"] = new JsonArray(pl.Hand.Select((c, i) => (JsonNode)new JsonObject { ["index"] = i, ["name"] = c.Name, ["cost"] = Game.CostOf(me, c), ["playable"] = play && Game.Playable(me, c) }).ToArray()),
        };
        o["foe"] = new JsonObject { ["reserve"] = foe.Reserve, ["seeds"] = foe.Seeds, ["hand"] = foe.Hand.Count, ["deck"] = foe.Deck.Count, ["discard"] = foe.Discard.Count, ["dofus"] = DofusJson(1 - me) };
        o["board"] = new JsonArray(Game.Minions.Select(m => (JsonNode)new JsonObject
        {
            ["owner"] = m.Owner == me ? "you" : "foe", ["name"] = m.Card, ["col"] = m.Col, ["row"] = m.Row, ["attack"] = Game.AttackOf(m), ["life"] = m.Life,
            ["armor"] = m.Armor, ["mp"] = Game.MpOf(m), ["range"] = Game.RangeOf(m), ["silenced"] = m.Silenced,
            ["keywords"] = SimDecks.Strings(m.Silenced ? Array.Empty<string>() : m.Def.Keywords.Union(m.Keywords).OrderBy(k => k, StringComparer.Ordinal)),
        }).ToArray());
        o["ground"] = new JsonArray(Game.Objects.Items().Select(x => (JsonNode)new JsonObject { ["owner"] = x.Value.Owner == me ? "you" : "foe", ["name"] = x.Value.Name, ["col"] = x.Cell.Col, ["row"] = x.Cell.Row }).ToArray());
        o["yourPrisms"] = Prisms(me);
        o["foePrisms"] = Prisms(1 - me);
        if (play) o["actions"] = new JsonArray(Game.LegalActions().Select((a, i) => (JsonNode)new JsonObject { ["n"] = i + 1, ["text"] = Game.DescribeAction(a, me) }).ToArray());
        return o;
    }

    JsonArray Prisms(int p) => SimDecks.Strings(Enumerable.Range(0, Game.ROWS).Where(r => Game.Prisms[p][r]).Select(r => $"{r}: {Game.PRISM_ROWS[r]}"));

    JsonArray DofusJson(int owner) => new(Game.Dofus[owner].Select(d => (JsonNode)new JsonObject
    {
        ["life"] = d.Life, ["destroyed"] = d.Destroyed, ["real"] = owner == me || d.Revealed || d.Destroyed || Game.Over ? d.Real : null,
    }).ToArray());
}
