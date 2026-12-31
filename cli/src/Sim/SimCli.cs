using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;

// krosplus sim ...: the simulator from a terminal, for people and for coding agents.
public static class SimCli
{
    public const string Usage = """
krosplus sim - Krosmaga matches without the game: bot against bot, or you against the bot

Look things up:
  sim decks                          The built-in decks (23, by Rafuu of krosmaga.tools), and
                                     the decks saved in your game
  sim deck <deck>                    Its cards, what is wrong with it, what is not simulated
  sim cards <name>...                Cards by name or part of it: stats, text, how it is simulated
  sim policy                         The settings of the bot's play (--policy)

Measure:
  sim run <deck> [--vs <decks>]      Many matches: win rate with its 95% interval, turns, what won
                                     and lost, and numbers for every card
  sim compare <deck> [<other deck>]  Is the other deck better? Both meet the same shuffles. Without
              [--vs <decks>]         another deck: the same one with --swap and --policy applied
  sim arena <bot> <bot>...           Which bot plays better? Pairs of matches with the same decks and
                                     shuffles, sides swapped. Three or more bots: a rating for each
  sim styles [--games <n>]           How the built-in decks play: cautious or aggressive, how long, with
                                     which cards; --out sim/DeckStyles.g.cs is what the game shows
  sim game <deck> --vs <deck>        One match, turn by turn; --decisions adds what the bot weighed

  sim check [match ids]              Plays the matches you recorded again and lists where the simulator
                                     differs from the game, on the board and in the messages it
                                     would animate (--card <name>, --verbose, --limit <n>)

  sim review [latest|match ids]      How good were your plays? The chance to win at each decision, the
                                     mistakes and the brilliant plays with better ideas and reasons,
                                     and the luck; only from what you could know then. About 10 seconds
                                     per match. --limit <n> last matches, --verbose every decision,
                                     --save keeps it for the replay in the game, --force does it again

Play it yourself against the bot, one command at a time:
  sim play new <deck> --vs <deck>    Start; prints the match's id (or name it with --id)
  sim play mulligan <id> 0,2         Replace starting cards 0 and 2 (none: keep all)
  sim play show <id>                 The board, your hand and the numbered legal actions
  sim play act <id> <action>...      By number ("3"; numbers change after each action) or by text
                                     ("play Shesearch 8,2" "reserve" "end"). --end ends the turn after
  sim play choose <id> <n>           Answer a card that asks you to choose
  sim play hint <id>                 The plays the bot would consider in your place
  sim play log <id> | concede <id> | list

A <deck> is a built-in key (iop_tofu), a JSON file, match:<id> or match:latest (the deck you played,
from the match history) or saved:<name> (a deck of your game). <decks>: several with commas, or all.

A <bot> is quick (one card ahead), thinker (whole turns), offline (as in an offline match), rusher or
defender (attackers with one-sided styles) or pass. Settings follow a colon: thinker:horizon=8,beam=10.
+hand lets it see the other hand, +deck know the other deck list, to measure what that is worth.

Options:
  --vs <decks>          The opponents (default: all, the built-in decks)
  --swap "Out=In"       Change one card of the deck; repeat for more
  --policy k=v          Change how the deck is played; repeat for more (sim policy lists them)
  --vs-policy k=v       The same for the opponents
  --games <n>           Matches per opponent (default 100; compare: 200)
  --seed <n>            The first match's seed (default 1); the same seed gives the same match
  --first <who>         alternate (default), deck or opponent (play: me, bot or random)
  --jobs <n>            Matches at once (default: the processor's threads less 2)
  --time-limit <s>      Start no new match after this many seconds, and report what was played
  --pairs <n>           arena: pairs of matches per couple of bots (default 200; with --test at most 5000)
  --test <points>       arena: play until it is clear whether the first bot wins that many points above 50%
  --decks <decks>       arena: the decks they play (default: all, the built-in decks)
  --known-decks         arena: thinkers may guess the very deck they meet; else it is taken out of their book
  --pair <n>            arena: show both matches of pair n, with what the bots thought
  --logs <folder>       run: write match logs there; --log-games <n> per opponent (default 5)
  --out <file>          run, compare: also write the JSON result to this file
  --all                 play: one line per legal action
  --json                Print the result as JSON (progress goes to stderr)

docs/simulator.md in the repository tells how to read the numbers, what the simulator leaves out,
and how to change cards or the bot.
""";

    static readonly (string Knob, string Help)[] PolicyHelp =
    {
        ("curse_policy", "hold: Curses only to destroy a Dofus this turn. spare: when nothing better uses the AP. asap: first, every turn"),
        ("focus_rows", "1 to 5: how many enemy Dofus rows count in full, the most damaged first; the others count 45%"),
        ("combo_patience", "none: combo cards are like any other. partial: never alone, but as soon as two pieces fit in a turn. full: only a whole combo"),
        ("combo_deadline", "the turn from which combo pieces may be played alone anyway"),
        ("hand_cap", "the bot wants fewer cards than this after its turn"),
        ("aggression", "damage to enemy Dofus against board and defence: 1.5 races, 0.7 defends"),
        ("reserve_policy", "smart: the AP reserve when a play gains more than it costs. asap: every turn. never"),
        ("max_cells", "cells tried per minion card"),
        ("max_targets", "targets tried per card"),
        ("samples", "repetitions of the look-ahead for random cards"),
        ("mulligan_max_cost", "starting cards that cost more are replaced"),
        ("starting_hand", "the deck whose own rules choose the starting cards (sim/StartingHand.cs), or none: by cost alone"),
        ("min_gain", "a play must gain at least this"),
        ("depth2", "for how many of its best plays the bot also looks at the next card. 0: about 3 times faster, weaker"),
        ("think", "playouts per decision: the bot plays whole turns forward against guesses of the hidden cards. 0: off, and some 50 times faster"),
        ("beam", "think: sequences of plays kept at each step of the search"),
        ("lines", "think: sequences that are played forward"),
        ("horizon", "think: turns, of both players, a playout goes on"),
        ("scale", "think: how fast a better position counts as a sure win; higher is slower"),
        ("judged_by", "think: who judges where a playout ends: formula or network (a small neural network)"),
        ("wide", "think: how many sequences first get a quick look; the best of them (lines) are played forward; 0: none"),
        ("wide_worlds", "think: in how many guesses of the hidden cards that quick look is taken"),
        ("ideas", "think: so many ways to play each card that the formula passes over are added by the network; 0: none"),
        ("sooner", "think: how much less a win is worth (0 to 1) for each turn it takes"),
        ("push", "think, network, style: what each life taken from the enemy Dofus adds to the chance to win (0.02: a more aggressive deck)"),
        ("guard", "think, network, style: what each life lost on its own Dofus takes off"),
        ("hoard", "think, network, style: what each card still in hand adds"),
        ("reply", "think, network: among how many plays the network chooses inside a playout; 0: the formula alone"),
    };

    static bool json;

    public static int Run(List<string> args)
    {
        json = args.Contains("--json");
        try
        {
            if (args.All(a => a == "--json") || args.Any(a => a is "help" or "--help" or "-h")) { Console.WriteLine(Usage); return 0; }
            var a = new SimArgs(args);
            switch (a.Need(0, "a command"))
            {
                case "decks": a.Only("decks"); Decks(); break;
                case "deck": a.Only("deck", "--swap", "--policy"); ShowDeck(TheDeck(a, a.Need(1, "a deck"))); break;
                case "cards": case "card": a.Only("cards", "--god", "--limit", "--missing"); Cards(a); break;
                case "policy": a.Only("policy"); PolicyList(); break;
                case "run": return RunDeck(a);
                case "compare": return Compare(a);
                case "arena": var (result, text) = SimArena.Run(a); return Finish(a, result, text);
                case "styles": var (styles, table) = SimStyles.Run(a); if (json) Print(styles); else table(); break;
                case "game": return OneGame(a);
                case "play": Play(a); break;
                case "check": a.Only("check", "--card", "--limit", "--verbose", "--jobs"); SimCheck.Run(a); break;
                case "review": var (review, told) = SimReview.Run(a); if (json) Print(review); else Console.Write(told); break;
                default: throw new CliError($"unknown command: sim {a.Word(0)}. Run: krosplus sim help");
            }
            return 0;
        }
        catch (Exception e) when (e is CliError or IOException or UnauthorizedAccessException)
        {
            if (json) Print(new JsonObject { ["ok"] = false, ["error"] = e.Message });
            else Console.Error.WriteLine("krosplus: " + e.Message);
            return 1;
        }
    }

    static void Print(JsonNode node) => Console.WriteLine(ToText(node));
    static string ToText(JsonNode node) => node.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    static string Pct(JsonNode? x) => x == null ? "-" : ((double)x * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    static string Num(JsonNode? x) => x == null ? "-" : ((double)x).ToString("0.##", CultureInfo.InvariantCulture);

    static Deck TheDeck(SimArgs a, string reference)
    {
        var deck = SimDecks.Swap(SimDecks.Resolve(reference), a.All("--swap"));
        SimDecks.Apply(deck.Policy, a.All("--policy"));
        return deck;
    }

    static List<Deck> Opponents(SimArgs a)
    {
        var decks = SimDecks.ResolveMany(a.Get("--vs") ?? "all");
        if (decks.Count == 0) throw new CliError("--vs names no deck");
        foreach (var d in decks) SimDecks.Apply(d.Policy, a.All("--vs-policy"));
        return decks;
    }

    static string Label(Deck d) => d.Key ?? d.Name;
    public static string Title(Deck d) => d.Key != null ? $"{d.Key} ({d.God}, {d.Name})" : d.God != null ? $"{d.Name} ({d.God})" : d.Name;

    // A deck the game would refuse still plays; a card that does not exist cannot.
    static void MustPlay(Deck d)
    {
        var unknown = d.Cards.Where(n => !Registry.Known(n)).Distinct().ToList();
        if (unknown.Count > 0) throw new CliError($"{d.Name}: unknown cards {string.Join(", ", unknown)}");
        if (d.Cards.Count < 10) throw new CliError($"{d.Name} has only {d.Cards.Count} cards");
    }

    public static List<string> Warnings(IEnumerable<Deck> decks)
    {
        var all = new List<string>();
        foreach (var d in decks)
        {
            MustPlay(d);
            all.AddRange(d.Problems().Select(p => $"{Label(d)}: {p}"));
            if (d.NotSimulated() is { Count: > 0 } n) all.Add($"{Label(d)}: effect not simulated: {string.Join(", ", n)}");
        }
        return all.Distinct().ToList();
    }

    // ---- looking things up ---------------------------------------------------------------------

    static void Decks()
    {
        var saved = SimDecks.SavedOrNone();
        if (json)
        {
            JsonNode Row(string reference, Deck d) => new JsonObject { ["deck"] = reference, ["god"] = d.God, ["name"] = d.Name };
            Print(new JsonObject { ["builtIn"] = new JsonArray(Deck.BuiltIn.Select(d => Row(d.Key, d)).ToArray()), ["saved"] = new JsonArray(saved.Select(d => Row("saved:" + d.Name, d)).ToArray()) });
            return;
        }
        Console.WriteLine("Built-in decks:");
        foreach (var d in Deck.BuiltIn) Console.WriteLine($"  {d.Key,-18} {d.God}, {d.Name}");
        if (saved.Count > 0) Console.WriteLine("Saved in your game at the last login:");
        foreach (var d in saved) Console.WriteLine($"  \"saved:{d.Name}\"  {d.God}");
    }

    static void ShowDeck(Deck d)
    {
        var o = SimDecks.ToJson(d);
        o["problems"] = SimDecks.Strings(d.Problems());
        o["notSimulated"] = SimDecks.Strings(d.NotSimulated());
        if (json) { Print(o); return; }
        Console.WriteLine($"{Title(d)}, {d.Cards.Count} cards");
        foreach (var (name, copies) in (JsonObject)o["cards"]!) Console.WriteLine($"  {copies} x {(Registry.Known(name) ? SimCards.Line(name) : name)}");
        Console.WriteLine("Policy: " + d.Policy);
        foreach (var p in d.Problems()) Console.WriteLine("Problem: " + p);
    }

    static void Cards(SimArgs a)
    {
        string? god = a.Get("--god");
        bool missing = a.Has("--missing");
        if (a.Count < 2 && god == null && !missing) throw new CliError("name a card, or part of one, or --god <god>, or --missing");
        var names = SimDecks.AllNames();
        var found = a.Count < 2 ? names : a.From(1).SelectMany(q => names.Any(n => Is(n, q)) ? names.Where(n => Is(n, q))
            : names.Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
        if (god != null) found = found.Where(n => string.Equals(Registry.Get(n).God, god, StringComparison.OrdinalIgnoreCase)).ToList();
        if (missing) found = found.Where(n => Registry.Get(n).EffectIgnored).ToList();
        if (found.Count == 0 && missing && !json) { Console.WriteLine("None: every card asked about has its effect."); return; }
        static bool Is(string name, string typed) => string.Equals(name, typed, StringComparison.OrdinalIgnoreCase) || string.Equals(Registry.Plain(name), typed, StringComparison.OrdinalIgnoreCase);   // every star level
        if (found.Count == 0 && !missing) throw new CliError($"no card matches {string.Join(" ", a.From(1))}");
        int limit = a.Int("--limit", 40, 1);
        if (json) Print(new JsonObject { ["found"] = found.Count, ["cards"] = new JsonArray(found.Take(limit).Select(n => (JsonNode)SimCards.ToJson(n)).ToArray()) });
        else foreach (var n in found.Take(limit)) Console.WriteLine(found.Count > 8 ? SimCards.Line(n) : SimCards.Text(n));
        if (found.Count > limit) Console.Error.WriteLine($"{found.Count - limit} more (--limit)");
    }

    static void PolicyList()
    {
        var usual = SimDecks.Knobs(new Policy()).ToDictionary(k => k.Knob, k => k.Value);
        if (json) { Print(new JsonObject { ["policy"] = new JsonArray(PolicyHelp.Select(p => (JsonNode)new JsonObject { ["knob"] = p.Knob, ["default"] = usual[p.Knob], ["help"] = p.Help }).ToArray()) }); return; }
        foreach (var (knob, help) in PolicyHelp) Console.WriteLine($"{knob + "=" + usual[knob],-26} {help}");
    }

    public static IEnumerable<string> DocumentedKnobs => PolicyHelp.Select(p => p.Knob);

    // ---- measuring -----------------------------------------------------------------------------

    static readonly string[] BatchOptions = { "--vs", "--games", "--seed", "--policy", "--vs-policy", "--swap", "--first", "--jobs", "--time-limit", "--no-check", "--out" };

    static BatchSettings Settings(SimArgs a, int games)
    {
        string first = a.Get("--first") ?? "alternate";
        if (first is not ("alternate" or "deck" or "opponent")) throw new CliError("--first is alternate, deck or opponent");
        return new BatchSettings
        {
            Games = a.Int("--games", games, 1), Seed = a.Int("--seed", 1), Jobs = a.Int("--jobs", BatchSettings.DefaultJobs, 1), TimeLimit = a.Int("--time-limit", 0, 1),
            First = first, Check = !a.Has("--no-check"), Logs = a.Get("--logs"), LogGames = a.Int("--log-games", a.Has("--logs") ? 5 : 0),
        };
    }

    static int Finish(SimArgs a, JsonObject o, Action text)
    {
        if (a.Get("--out") is string file) File.WriteAllText(file, ToText(o) + "\n");
        if (json) Print(o); else text();
        return 0;
    }

    static int RunDeck(SimArgs a)
    {
        a.Only("run", BatchOptions.Concat(new[] { "--logs", "--log-games" }).ToArray());
        var deck = TheDeck(a, a.Need(1, "a deck"));
        var opponents = Opponents(a);
        var s = Settings(a, 100);
        var warnings = Warnings(opponents.Prepend(deck));
        // Match by match over the opponents, so that a time limit leaves every opponent about as many.
        var played = SimBatch.Many(s.Games * opponents.Count, s, i => new { Vs = i % opponents.Count, Game = SimBatch.PlayOne(deck, opponents[i % opponents.Count], i / opponents.Count, s, "vs-" + Label(opponents[i % opponents.Count])) });
        var all = played.Select(p => p.Game).ToList();
        var o = new JsonObject { ["deck"] = Label(deck), ["seed"] = s.Seed, ["warnings"] = SimDecks.Strings(warnings) };
        foreach (var (k, v) in SimBatch.Summary(all, deck.Cards).ToList()) o[k] = v?.DeepCopy();
        var rows = new JsonArray();
        for (int i = 0; i < opponents.Count; i++)
        {
            var row = SimBatch.Summary(played.Where(p => p.Vs == i).Select(p => p.Game).ToList(), deck.Cards, cards: false);
            var named = new JsonObject { ["deck"] = Label(opponents[i]), ["god"] = opponents[i].God };
            foreach (var (k, v) in row.ToList()) named[k] = v?.DeepCopy();
            rows.Add((JsonNode)named);
        }
        o["opponents"] = rows;
        return Finish(a, o, () =>
        {
            Console.WriteLine($"{Title(deck)}: {Pct(o["winRate"])} of {o["games"]} matches won (95% interval {Pct(o["low"])} to {Pct(o["high"])})");
            if (all.All(g => g.Error != null)) { foreach (var e in all.Take(3)) Console.WriteLine($"  error, seed {e.Seed}: {e.Error}"); return; }
            Console.WriteLine($"  going first {Pct(o["goingFirst"]!["winRate"])}, second {Pct(o["goingSecond"]!["winRate"])}; {Num(o["turns"]!["mean"])} turns on average; {Num(o["perGame"]!["apWasted"])} AP unused per match");
            Console.WriteLine("  real Dofus destroyed by: " + string.Join(", ", ((JsonObject)o["realDofusDestroyedBy"]!).Take(6).Select(k => $"{k.Key} {k.Value}")));
            Console.WriteLine("  real Dofus lost to: " + string.Join(", ", ((JsonObject)o["realDofusLostTo"]!).Take(6).Select(k => $"{k.Key} {k.Value}")));
            if (rows.Count > 1)
            {
                Console.WriteLine($"\n{"against",-20} {"won",6} {"95% interval",18} {"matches",8} {"turns",6}");
                foreach (var r in rows) Console.WriteLine($"{(string)r!["deck"]!,-20} {Pct(r["winRate"]),6} {Pct(r["low"]) + " - " + Pct(r["high"]),18} {r["games"],8} {Num(r["turns"]?["mean"]),6}");
            }
            Console.WriteLine($"\n{"card",-28} {"copies",6} {"drawn",6} {"played",6} {"turn",5} {"win drawn",9} {"not drawn",9} {"left in hand",12}");
            foreach (var c in ((JsonArray)o["cards"]!).Where(c => (int)c!["copies"]! > 0))
                Console.WriteLine($"{(string)c!["name"]!,-28} {c["copies"],6} {c["gamesDrawn"],6} {c["timesPlayed"],6} {Num(c["meanTurnPlayed"]),5} {Pct(c["winRateDrawn"]),9} {Pct(c["winRateNotDrawn"]),9} {c["leftInHand"],12}");
            var made = ((JsonArray)o["cards"]!).Where(c => (int)c!["copies"]! == 0).OrderByDescending(c => (int)c!["timesPlayed"]!).Select(c => $"{(string)c!["name"]!} {c["timesPlayed"]}").ToList();
            if (made.Count > 0) Console.WriteLine("Played but not of the deck: " + string.Join(", ", made.Take(12)));
            foreach (var w in warnings) Console.WriteLine("Note: " + w);
            foreach (var e in all.Where(g => g.Error != null).Take(3)) Console.WriteLine($"ERROR, seed {e.Seed}: {e.Error}");
        });
    }

    static int Compare(SimArgs a)
    {
        a.Only("compare", BatchOptions);
        var deck = SimDecks.Resolve(a.Need(1, "a deck"));
        bool same = a.Word(2) == null;
        if (same && !a.Has("--swap") && !a.Has("--policy")) throw new CliError("name another deck, or change this one with --swap \"Out=In\" or --policy k=v");
        var other = TheDeck(a, a.Word(2) ?? a.Word(1)!);
        var opponents = Opponents(a);
        var s = Settings(a, 200);
        var warnings = Warnings(opponents.Prepend(other).Prepend(deck));
        var pairs = SimBatch.Many(s.Games * opponents.Count, s, i =>
        {
            int vs = i % opponents.Count;
            return new { Vs = vs, A = SimBatch.PlayOne(deck, opponents[vs], i / opponents.Count, s), B = SimBatch.PlayOne(other, opponents[vs], i / opponents.Count, s) };
        });
        var failed = pairs.Where(p => p.A.Error != null || p.B.Error != null).ToList();
        pairs = pairs.Except(failed).ToList();
        JsonObject Row(IReadOnlyCollection<(GameResult A, GameResult B)> of)
        {
            var (mean, low, high) = SimBatch.Paired(of.Select(p => p.B.Score - p.A.Score).ToList());
            return new JsonObject
            {
                ["games"] = of.Count, ["deckWinRate"] = SimBatch.Rate(of.Select(p => p.A).ToList())["winRate"]?.DeepCopy(), ["otherWinRate"] = SimBatch.Rate(of.Select(p => p.B).ToList())["winRate"]?.DeepCopy(),
                ["difference"] = mean, ["low"] = low, ["high"] = high,
            };
        }
        var o = Row(pairs.Select(p => (p.A, p.B)).ToList());
        double lowAll = (double)o["low"]!, highAll = (double)o["high"]!;
        string verdict = lowAll > 0 ? "the other deck is better" : highAll < 0 ? "the first deck is better" : "no clear difference";
        var all = new JsonObject { ["deck"] = Label(deck), ["other"] = Label(other) + (a.Has("--policy") ? " playing " + string.Join(" ", a.All("--policy")) : ""), ["seed"] = s.Seed, ["warnings"] = SimDecks.Strings(warnings), ["verdict"] = verdict };
        foreach (var (k, v) in o.ToList()) all[k] = v?.DeepCopy();
        if (failed.Count > 0) all["errors"] = new JsonArray(failed.Take(10).Select(p => (JsonNode)new JsonObject { ["seed"] = p.A.Seed, ["error"] = p.A.Error ?? p.B.Error }).ToArray());
        var rows = new JsonArray();
        for (int i = 0; i < opponents.Count; i++)
        {
            var row = new JsonObject { ["deck"] = Label(opponents[i]) };
            foreach (var (k, v) in Row(pairs.Where(p => p.Vs == i).Select(p => (p.A, p.B)).ToList()).ToList()) row[k] = v?.DeepCopy();
            rows.Add((JsonNode)row);
        }
        all["opponents"] = rows;
        static string Points(JsonNode? x) => x == null ? "-" : ((double)x * 100).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
        return Finish(a, all, () =>
        {
            Console.WriteLine($"A: {Title(deck)}  {Pct(all["deckWinRate"])}\nB: {(string)all["other"]!}  {Pct(all["otherWinRate"])}");
            Console.WriteLine($"B - A: {Points(all["difference"])} points (95% interval {Points(all["low"])} to {Points(all["high"])}) over {all["games"]} pairs: {verdict}");
            if (rows.Count > 1)
            {
                Console.WriteLine($"\n{"against",-20} {"A",6} {"B",6} {"B - A",6} {"95% interval",16} {"pairs",6}");
                foreach (var r in rows) Console.WriteLine($"{(string)r!["deck"]!,-20} {Pct(r["deckWinRate"]),6} {Pct(r["otherWinRate"]),6} {Points(r["difference"]),6} {Points(r["low"]) + " - " + Points(r["high"]),16} {r["games"],6}");
            }
            foreach (var w in warnings) Console.WriteLine("Note: " + w);
            foreach (var p in failed.Take(3)) Console.WriteLine($"ERROR, seed {p.A.Seed}: {p.A.Error ?? p.B.Error}");
        });
    }

    static int OneGame(SimArgs a)
    {
        a.Only("game", "--vs", "--seed", "--policy", "--vs-policy", "--swap", "--first", "--decisions");
        var deck = TheDeck(a, a.Need(1, "a deck"));
        if (!a.Has("--vs")) throw new CliError("name the opponent: --vs <deck>");
        var opponent = Opponents(a)[0];
        MustPlay(deck); MustPlay(opponent);
        int seed = a.Int("--seed", 1);
        int me = (a.Get("--first") ?? "deck") switch { "deck" => 0, "opponent" => 1, _ => throw new CliError("--first is deck or opponent") };
        var game = me == 0 ? new Game(deck.Cards, opponent.Cards, (ulong)seed) : new Game(opponent.Cards, deck.Cards, (ulong)seed);
        var mine = Planner.For(deck.Policy.Clone());
        var theirs = Planner.For(opponent.Policy.Clone());
        if (a.Has("--decisions"))
            foreach (var (bot, p) in new[] { (mine, me), (theirs, 1 - me) }) TellThoughts(game, bot, p);
        Runner.Play(game, me == 0 ? mine : theirs, me == 0 ? theirs : mine, true);
        string result = game.Winner == Game.DRAW ? "draw" : game.Winner == me ? "victory" : "defeat";
        if (json) Print(new JsonObject { ["deck"] = Label(deck), ["opponent"] = Label(opponent), ["seed"] = seed, ["deckIs"] = "P" + me, ["result"] = result, ["reason"] = game.WinReason, ["turns"] = game.Round, ["log"] = SimDecks.Strings(game.LogText().Split('\n')) });
        else Console.WriteLine($"seed {seed}: {Title(deck)} is P{me}, {Title(opponent)} is P{1 - me}\n{game.LogText()}");
        return 0;
    }

    /// <summary>What the bot weighs goes into the match's log.</summary>
    public static void TellThoughts(Game game, IPlayer player, int p)
    {
        if (player is not Bot bot) return;
        if (bot is Planner planner)
            planner.OnPlan = (g, lines) => game.Ev("      ? " + string.Join(" | ", lines.Take(4).Select(l => $"{l.Plays} {l.Result.ToString("0%", CultureInfo.InvariantCulture)}")));
        bot.OnDecision = (g, scored) => game.Ev("      ? " + (scored.Count == 0 ? "nothing worth playing" : string.Join(" | ", scored.OrderByDescending(s => s.Total).Take(4)
            .Select(s => $"{(s.NeedsReserve ? "reserve, " : "")}{g.DescribeAction(s.Action, p)} {s.Total.ToString("0.00", CultureInfo.InvariantCulture)}"))));
    }

    // ---- playing -------------------------------------------------------------------------------

    static void Play(SimArgs a)
    {
        string what = a.Need(1, "what to do: new, mulligan, show, act, choose, hint, log, concede or list");
        if (what == "list")
        {
            a.Only("play list");
            if (json) Print(new JsonObject { ["matches"] = SimDecks.Strings(SimPlay.Ids), ["folder"] = SimPlay.Folder });
            else Console.WriteLine(SimPlay.Ids.Any() ? string.Join("\n", SimPlay.Ids) : "no match yet: krosplus sim play new <deck> --vs <deck>");
            return;
        }
        if (what == "new")
        {
            a.Only("play new", "--vs", "--seed", "--policy", "--vs-policy", "--swap", "--first", "--id", "--force");
            var deck = TheDeck(a, a.Need(2, "your deck"));
            if (!a.Has("--vs")) throw new CliError("name the bot's deck: --vs <deck>");
            var opponent = Opponents(a)[0];
            var notes = Warnings(new[] { deck, opponent });
            int seed = a.Int("--seed", Random.Shared.Next());
            bool first = (a.Get("--first") ?? "random") switch { "me" => true, "bot" => false, "random" => Random.Shared.Next(2) == 0, _ => throw new CliError("--first is me, bot or random") };
            var m = SimPlay.New(a.Get("--id"), deck, opponent, seed, first, a.Has("--force"));
            if (!json) foreach (var n in notes) Console.WriteLine("Note: " + n);
            Show(m, 0, a, notes);
            return;
        }
        var match = SimPlay.Load(a.Need(2, "the match (krosplus sim play list)"));
        int before = match.LogLength;
        switch (what)
        {
            case "mulligan": a.Only("play mulligan"); match.Mulligan(string.Join(",", a.From(3).DefaultIfEmpty(""))); Show(match, 0, a); break;
            case "show": a.Only("play show", "--all"); Show(match, before, a); break;
            case "choose": a.Only("play choose"); match.Choose(a.Need(3, "the option")); Show(match, 0, a); break;
            case "concede": a.Only("play concede"); match.Concede(); Show(match, before, a); break;
            case "act":
            {
                a.Only("play act", "--end", "--all");
                var actions = a.From(3).ToList();
                if (a.Has("--end")) actions.Add("end");
                if (actions.Count == 0) throw new CliError("name an action: its number, or its text");
                for (int i = 0; i < actions.Count; i++)
                {
                    try { match.Act(actions[i]); }
                    catch (CliError e) when (i > 0) { throw new CliError($"{e.Message}. The {i} before it were played: krosplus sim play show {match.Id}"); }
                    if ((match.Over || match.Waiting) && i + 1 < actions.Count) { if (match.Waiting) Console.Error.WriteLine($"not played yet: {string.Join(", ", actions.Skip(i + 1))}"); break; }
                }
                Show(match, before, a);
                break;
            }
            case "hint":
            {
                a.Only("play hint");
                var hints = match.Hint();
                if (json) Print(new JsonObject { ["plays"] = new JsonArray(hints.Select(h => (JsonNode)new JsonObject { ["text"] = h.Action, ["gain"] = h.Gain }).ToArray()) });
                else Console.WriteLine(hints.Count == 0 ? "The bot would end the turn." : string.Join("\n", hints.Select(h => $"{h.Gain.ToString("0.00", CultureInfo.InvariantCulture),7}  {h.Action}")));
                break;
            }
            case "log":
                a.Only("play log");
                if (json) Print(new JsonObject { ["id"] = match.Id, ["log"] = SimDecks.Strings(match.LogFrom(0).Split('\n')) });
                else Console.WriteLine(match.LogFrom(0));
                break;
            default: throw new CliError($"unknown command: sim play {what}. Run: krosplus sim help");
        }
    }

    // What happened since `from`, then the state.
    static void Show(SimPlay m, int from, SimArgs a, List<string>? notes = null)
    {
        string news = m.Waiting ? "" : m.NewsFrom(from);
        if (json)
        {
            var o = m.State();
            o["log"] = SimDecks.Strings(news.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            if (notes != null) o["warnings"] = SimDecks.Strings(notes);
            Print(o);
            return;
        }
        if (news != "") Console.WriteLine(news + "\n");
        Console.Write(m.Text(a.Has("--all")));
    }
}
