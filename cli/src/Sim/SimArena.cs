using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;

/// <summary>A bot that enters the arena: a base, changes to its settings, and what it is allowed to see.
/// Written base[:knob=value,...][+hand][+deck], for example thinker:horizon=8 or thinker+hand.</summary>
public sealed class Contestant
{
    public static readonly (string Name, string Help, string Settings)[] Bases =
    {
        ("quick", "looks one card ahead", "think=0"),
        ("thinker", "plans whole turns (think=60)", "think=60"),
        ("offline", "the opponent of an offline match, without its time limit: like thinker, but a neural network judges the positions", ""),
        ("rusher", "attacker: a thinker that cares for the enemy Dofus above all", "think=60,aggression=2.5,curse_policy=asap,reserve_policy=asap"),
        ("defender", "attacker: a thinker that cares for its own side above all", "think=60,aggression=0.4"),
        ("pass", "ends every turn at once", ""),
    };

    public readonly string Name;
    readonly string kind;
    readonly List<string> settings = new();
    public readonly bool SeesHand, KnowsDeck;

    public Contestant(string text)
    {
        Name = text;
        var parts = text.Split('+');
        foreach (var sight in parts.Skip(1))
            switch (sight)
            {
                case "hand": SeesHand = true; break;
                case "deck": KnowsDeck = true; break;
                default: throw new CliError($"\"{text}\": after a + comes hand (sees the other hand) or deck (knows the other deck list), not \"{sight}\"");
            }
        int colon = parts[0].IndexOf(':');
        kind = colon < 0 ? parts[0] : parts[0][..colon];
        var found = Bases.FirstOrDefault(b => b.Name == kind);
        if (found.Name == null) throw new CliError($"no bot \"{kind}\": {string.Join(", ", Bases.Select(b => b.Name))}, with settings after a colon (thinker:horizon=8)");
        settings.Add(found.Settings);
        if (colon >= 0) settings.Add(parts[0][(colon + 1)..]);
        if (kind == "pass" && (colon >= 0 || parts.Length > 1)) throw new CliError("pass takes no settings");
        SimDecks.Apply(new Policy(), settings);                    // complain now, not in the middle
    }

    /// <summary>The bot at the table with this deck. It knows the book, its guesses for the other deck.</summary>
    public IPlayer Sit(Deck deck, Deck other, bool bookHasOther)
    {
        if (kind == "pass") return new PassPlayer();
        var policy = kind == "offline" ? Planner.Strong(deck.Policy) : deck.Policy.Clone();
        SimDecks.Apply(policy, settings);
        var bot = Planner.For(policy);
        if (bot is Planner planner)
            planner.Book = KnowsDeck ? new[] { other } : bookHasOther ? Deck.BuiltIn.Where(d => !Same(d, other)).Append(other).ToList() : Deck.BuiltIn.Where(d => !Same(d, other)).ToList();
        return bot;
    }

    static bool Same(Deck a, Deck b) => a.Cards.OrderBy(c => c, StringComparer.Ordinal).SequenceEqual(b.Cards.OrderBy(c => c, StringComparer.Ordinal));
}

/// <summary>Measures how long a player thinks.</summary>
public sealed class Timed : IPlayer
{
    readonly IPlayer player;
    public int Decisions;
    public double Seconds;
    public Timed(IPlayer player) => this.player = player;
    public List<int> Mulligan(Game view, int p) => player.Mulligan(view, p);
    public void NewTurn() => player.NewTurn();
    public Pick Decide(Game view, int p)
    {
        long at = Stopwatch.GetTimestamp();
        var pick = player.Decide(view, p);
        Seconds += (Stopwatch.GetTimestamp() - at) / (double)Stopwatch.Frequency;
        Decisions++;
        return pick;
    }
}

/// <summary>Two matches from the same shuffles, seats and decks: A plays one side, then the other.</summary>
public sealed class ArenaPair
{
    public int Index;
    /// <summary>1 won, 0.5 drawn, 0 lost, for A; first with the first deck, then with the other.</summary>
    public double WithFirst, WithSecond;
    public int DeckFirst, DeckSecond, Turns;
    public string? Error;
    public double SecondsA, SecondsB;
    public int DecisionsA, DecisionsB, RefusedA, RefusedB;
    public double Score => (WithFirst + WithSecond) / 2;
    /// <summary>What A does better than B with the same cards against the same shuffles, -1 to 1.</summary>
    public double Edge => 2 * Score - 1;
}

public static class SimArena
{
    // The sequential test looks at the results every so many pairs, from the first MIN on.
    const int EVERY = 32, MIN = 64;

    /// <summary>
    /// The decks of each pair, the first player's before the other's: every couple of gods once in a random order, then again,
    /// so that a god with many decks does not count more. A deck meets itself only when there is no other. The same for all bots.
    /// </summary>
    public static List<(int First, int Second)> Schedule(IReadOnlyList<Deck> decks, int pairs, int seed)
    {
        var gods = Enumerable.Range(0, decks.Count).GroupBy(d => decks[d].God ?? "").Select(g => g.ToList()).ToList();
        var couples = (from a in gods from b in gods where a != b || a.Count > 1 || decks.Count == 1 select (a, b)).ToList();
        var rng = new Rng((ulong)seed);
        var plan = new List<(int, int)>();
        while (plan.Count < pairs)
        {
            rng.Shuffle(couples);
            foreach (var (a, b) in couples)
            {
                int first = rng.Choice(a);
                plan.Add((first, a == b && a.Count > 1 ? rng.Choice(b.Where(d => d != first).ToList()) : rng.Choice(b)));
            }
        }
        return plan.Take(pairs).ToList();
    }

    public static ArenaPair PlayPair(Contestant a, Contestant b, IReadOnlyList<Deck> decks, (int First, int Second) on, int index, int seed, bool bookHasOther, Action<string, Game>? done = null, bool thoughts = false)
    {
        var r = new ArenaPair { Index = index, DeckFirst = on.First, DeckSecond = on.Second };
        for (int side = 0; side < 2; side++)
        {
            var deck = new[] { decks[on.First], decks[on.Second] };
            var game = new Game(deck[0].Cards, deck[1].Cards, (ulong)seed + (ulong)index);
            var who = side == 0 ? new[] { a, b } : new[] { b, a };
            try
            {
                var sit = Enumerable.Range(0, 2).Select(p => who[p].Sit(deck[p], deck[1 - p], bookHasOther)).ToArray();
                if (thoughts) for (int p = 0; p < 2; p++) SimCli.TellThoughts(game, sit[p], p);
                var timed = sit.Select(x => new Timed(x)).ToArray();
                Runner.Play(game, timed[0], timed[1], true, who.Select(w => w.SeesHand).ToArray());
                if (!game.Over) r.Error = $"the match did not end (round {game.Round})";
                r.SecondsA += timed[side].Seconds; r.SecondsB += timed[1 - side].Seconds;
                r.DecisionsA += timed[side].Decisions; r.DecisionsB += timed[1 - side].Decisions;
                r.RefusedA += game.Stats[side].Refused; r.RefusedB += game.Stats[1 - side].Refused;
            }
            catch (Exception e) { r.Error = $"{e.GetType().Name}: {e.Message}{Environment.NewLine}{e.StackTrace}"; }
            double score = game.Winner == side ? 1 : game.Winner == Game.DRAW ? 0.5 : 0;
            if (side == 0) r.WithFirst = score; else r.WithSecond = score;
            r.Turns += game.Round;
            done?.Invoke($"{who[0].Name} ({deck[0].Key ?? deck[0].Name}) is P0, {who[1].Name} ({deck[1].Key ?? deck[1].Name}) is P1", game);
        }
        return r;
    }

    // ---- statistics ------------------------------------------------------------------------------

    /// <summary>A's share of the wins and its 95% interval. The pair counts, not the match: the two matches of a pair share their luck.</summary>
    public static (double Rate, double Low, double High) Rate(IReadOnlyCollection<ArenaPair> pairs)
    {
        if (pairs.Count == 0) return (0.5, 0, 1);
        var (mean, low, high) = SimBatch.Paired(pairs.Select(p => p.Edge).ToList());
        return (Math.Round((1 + mean) / 2, 4), Math.Round((1 + low) / 2, 4), Math.Round((1 + high) / 2, 4));
    }

    /// <summary>
    /// The sequential test of chess engines (SPRT): how much likelier the results are if A wins 50% + margin than if it
    /// wins 50%, as a logarithm. Above +2.94 A is better, below -2.94 it is not, each wrong about 1 time in 20. Unlike
    /// a look at the interval, it may be asked again and again while the matches go on.
    /// </summary>
    public static double Evidence(IReadOnlyCollection<double> scores, double margin)
    {
        int n = scores.Count + 2;                                 // one more pair won by each side, as in Paired
        double mean = (scores.Sum() + 1) / n, variance = (scores.Sum(s => s * s) + 1) / n - mean * mean;
        return n * margin * (mean - 0.5 - margin / 2) / Math.Max(variance, 1e-6);
    }
    public static readonly double Enough = Math.Log(0.95 / 0.05);

    public static bool Decided(IReadOnlyCollection<double> scores, double margin) => scores.Count >= MIN && Math.Abs(Evidence(scores, margin)) >= Enough;

    /// <summary>
    /// Ratings like in chess from the results of every couple of bots: 200 points more win 76% of the matches.
    /// The first bot has 1000. wins[i, j]: of i against j.
    /// </summary>
    public static double[] Ratings(double[,] wins)
    {
        int n = wins.GetLength(0);
        var strength = Enumerable.Repeat(1.0, n).ToArray();
        for (int round = 0; round < 2000; round++)
        {
            for (int i = 0; i < n; i++)
            {
                double won = 0, played = 0;
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    won += wins[i, j] + 0.5;                      // half a win each: nobody is infinitely better
                    played += (wins[i, j] + wins[j, i] + 1) / (strength[i] + strength[j]);
                }
                strength[i] = won / played;
            }
            double mean = Math.Exp(strength.Average(Math.Log));
            for (int i = 0; i < n; i++) strength[i] /= mean;
        }
        return strength.Select(s => 1000 + 400 * Math.Log10(s / strength[0])).ToArray();
    }

    // ---- the command -----------------------------------------------------------------------------

    public static readonly string[] Options = { "--pairs", "--decks", "--seed", "--jobs", "--time-limit", "--test", "--known-decks", "--pair", "--out" };

    public static (JsonObject Result, Action Text) Run(SimArgs a)
    {
        a.Only("arena", Options);
        var bots = a.From(1).Select(t => new Contestant(t)).ToList();
        if (bots.Count < 2) throw new CliError("name at least two bots, for example: krosplus sim arena thinker quick. Bots: " + string.Join(", ", Contestant.Bases.Select(b => b.Name)));
        if (bots.Select(b => b.Name).Distinct().Count() < bots.Count && bots.Count > 2) throw new CliError("the same bot is named twice");
        var decks = SimDecks.ResolveMany(a.Get("--decks") ?? "all");
        if (decks.Count == 0) throw new CliError("--decks names no deck");
        var warnings = SimCli.Warnings(decks);
        int seed = a.Int("--seed", 1), margin = a.Int("--test", 0, 1);
        bool book = a.Has("--known-decks");
        if (margin > 0 && bots.Count > 2) throw new CliError("--test compares two bots");
        if (margin > 30) throw new CliError("--test is a number of points, 1 to 30");
        int pairs = a.Int("--pairs", margin > 0 ? 5000 : 200, 1);
        if (a.Has("--pair")) return OnePair(bots, decks, a.Int("--pair", 0), seed, book);
        var plan = Schedule(decks, pairs, seed);
        var couples = (from i in Enumerable.Range(0, bots.Count) from j in Enumerable.Range(i + 1, bots.Count - i - 1) select (I: i, J: j)).ToList();
        var s = new BatchSettings { Jobs = a.Int("--jobs", BatchSettings.DefaultJobs, 1), TimeLimit = a.Int("--time-limit", 0, 1) };
        var clock = Stopwatch.StartNew();
        // Pair by pair over the couples, so that a time limit leaves every couple about as many.
        var played = SimBatch.Many(pairs * couples.Count, s, n =>
        {
            var (i, j) = couples[n % couples.Count];
            return new { Couple = n % couples.Count, Pair = PlayPair(bots[i], bots[j], decks, plan[n / couples.Count], n / couples.Count, seed, book) };
        }, margin == 0 ? null : (EVERY, sofar => Decided(sofar.Where(p => p.Pair.Error == null).Select(p => p.Pair.Score).ToList(), margin / 100.0)));
        var failed = played.Where(p => p.Pair.Error != null).ToList();
        var by = couples.Select((_, c) => played.Where(p => p.Couple == c && p.Pair.Error == null).Select(p => p.Pair).ToList()).ToList();

        var o = new JsonObject { ["bots"] = SimDecks.Strings(bots.Select(b => b.Name)), ["decks"] = decks.Count, ["seed"] = seed, ["seconds"] = Math.Round(clock.Elapsed.TotalSeconds, 1), ["warnings"] = SimDecks.Strings(warnings) };
        var duels = new JsonArray();
        for (int c = 0; c < couples.Count; c++) duels.Add((JsonNode)Duel(bots[couples[c].I], bots[couples[c].J], by[c], decks, margin));
        if (bots.Count > 2) o["ratings"] = Table(bots, couples, by);
        o["duels"] = duels;
        if (failed.Count > 0) o["errors"] = new JsonArray(failed.Take(10).Select(p => (JsonNode)new JsonObject { ["pair"] = p.Pair.Index, ["bots"] = bots[couples[p.Couple].I].Name + " " + bots[couples[p.Couple].J].Name, ["error"] = p.Pair.Error }).ToArray());
        o["failedPairs"] = failed.Count;
        return (o, () => Print(o));
    }

    static JsonObject Duel(Contestant a, Contestant b, List<ArenaPair> pairs, List<Deck> decks, int margin)
    {
        var (rate, low, high) = Rate(pairs);
        string verdict = low > 0.5 ? $"{a.Name} is better" : high < 0.5 ? $"{b.Name} is better" : "no clear difference";
        var o = new JsonObject { ["a"] = a.Name, ["b"] = b.Name, ["pairs"] = pairs.Count, ["games"] = 2 * pairs.Count, ["winRateA"] = pairs.Count == 0 ? null : rate, ["low"] = low, ["high"] = high };
        if (margin > 0)
        {
            var scores = pairs.Select(p => p.Score).ToList();
            double evidence = Evidence(scores, margin / 100.0);
            bool sure = Decided(scores, margin / 100.0);
            verdict = !sure ? "undecided: more pairs are needed" : evidence > 0 ? $"{a.Name} is better" : $"{a.Name} is not {margin} points better";
            o["test"] = new JsonObject { ["points"] = margin, ["evidence"] = Math.Round(evidence, 2), ["needed"] = Math.Round(Enough, 2), ["decided"] = sure };
        }
        o["verdict"] = verdict;
        if (pairs.Count == 0) return o;
        o["turns"] = Math.Round(pairs.Average(p => p.Turns / 2.0), 1);
        double Think(double seconds, int decisions) => Math.Round(1000 * seconds / Math.Max(1, decisions), 1);
        o["msPerDecision"] = new JsonObject { ["a"] = Think(pairs.Sum(p => p.SecondsA), pairs.Sum(p => p.DecisionsA)), ["b"] = Think(pairs.Sum(p => p.SecondsB), pairs.Sum(p => p.DecisionsB)) };
        o["refusedPlays"] = new JsonObject { ["a"] = pairs.Sum(p => p.RefusedA), ["b"] = pairs.Sum(p => p.RefusedB) };
        var gods = new JsonArray();
        // With the cards of a god: A against B holding the same cards in the same seat.
        foreach (var g in pairs.SelectMany(p => new[] { p.DeckFirst, p.DeckSecond }.Select(d => decks[d].God ?? "none").Distinct().Select(god => (God: god, Pair: p))).GroupBy(x => x.God).OrderBy(g => g.Average(x => x.Pair.Edge)))
        {
            var (r, l, h) = Rate(g.Select(x => x.Pair).ToList());
            gods.Add((JsonNode)new JsonObject { ["god"] = g.Key, ["pairs"] = g.Count(), ["winRateA"] = r, ["low"] = l, ["high"] = h });
        }
        o["matchesWithGod"] = gods;
        o["lostPairs"] = new JsonArray(pairs.Where(p => p.Score == 0).Take(20).Select(p => (JsonNode)p.Index).ToArray());
        return o;
    }

    static JsonArray Table(List<Contestant> bots, List<(int I, int J)> couples, List<List<ArenaPair>> by)
    {
        double[] Fit(Func<List<ArenaPair>, IEnumerable<ArenaPair>> pick)
        {
            var wins = new double[bots.Count, bots.Count];
            for (int c = 0; c < couples.Count; c++) foreach (var p in pick(by[c])) { wins[couples[c].I, couples[c].J] += 2 * p.Score; wins[couples[c].J, couples[c].I] += 2 - 2 * p.Score; }
            return Ratings(wins);
        }
        var rating = Fit(p => p);
        // The interval: the ratings of 200 other tournaments, dealt from the pairs of this one.
        var rng = Rng.Light(1);
        var again = Enumerable.Range(0, 200).Select(_ => Fit(p => Enumerable.Range(0, p.Count).Select(_ => p[rng.Randrange(p.Count)]).ToList())).ToList();
        var rows = new JsonArray();
        foreach (int i in Enumerable.Range(0, bots.Count).OrderByDescending(i => rating[i]))
        {
            var spread = again.Select(r => r[i]).OrderBy(x => x).ToList();
            var mine = couples.Select((c, k) => (c, k)).Where(x => x.c.I == i || x.c.J == i).SelectMany(x => by[x.k].Select(p => x.c.I == i ? p.Score : 1 - p.Score)).ToList();
            rows.Add((JsonNode)new JsonObject { ["bot"] = bots[i].Name, ["rating"] = Math.Round(rating[i]), ["low"] = Math.Round(spread[5]), ["high"] = Math.Round(spread[194]), ["winRate"] = mine.Count == 0 ? null : Math.Round(mine.Average(), 4) });
        }
        return rows;
    }

    // Both matches of one pair with what the bots thought, to see why one was lost.
    static (JsonObject, Action) OnePair(List<Contestant> bots, List<Deck> decks, int index, int seed, bool book)
    {
        if (bots.Count != 2) throw new CliError("--pair shows one pair of two bots");
        var games = new List<(string Who, Game Game)>();
        var r = PlayPair(bots[0], bots[1], decks, Schedule(decks, index + 1, seed)[index], index, seed, book, (who, g) => games.Add((who, g)), true);
        var o = new JsonObject { ["pair"] = index, ["seed"] = seed, ["scoreA"] = r.Score, ["error"] = r.Error,
            ["matches"] = new JsonArray(games.Select(g => (JsonNode)new JsonObject { ["players"] = g.Who, ["winner"] = g.Game.Winner == Game.DRAW ? "draw" : "P" + g.Game.Winner, ["log"] = SimDecks.Strings(g.Game.LogText().Split('\n')) }).ToArray()) };
        return (o, () =>
        {
            foreach (var (who, g) in games) Console.WriteLine($"==== pair {index}, seed {seed + index}: {who}\n{g.LogText()}\n");
            if (r.Error != null) Console.WriteLine("ERROR: " + r.Error);
        });
    }

    static string Pct(JsonNode? x) => x == null ? "-" : ((double)x * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    static void Print(JsonObject o)
    {
        if (o["ratings"] is JsonArray table)
        {
            int w = Math.Max(4, table.Max(r => ((string)r!["bot"]!).Length));
            Console.WriteLine($"{"bot".PadRight(w)} {"rating",7} {"95% interval",14} {"won",7}");
            foreach (var r in table) Console.WriteLine($"{((string)r!["bot"]!).PadRight(w)} {r["rating"],7} {r["low"] + " - " + r["high"],14} {Pct(r["winRate"]),7}");
            Console.WriteLine();
        }
        var duels = (JsonArray)o["duels"]!;
        foreach (var d in duels)
        {
            Console.WriteLine($"{(string)d!["a"]!} against {(string)d["b"]!}: {Pct(d["winRateA"])} won (95% interval {Pct(d["low"])} to {Pct(d["high"])}), {d["pairs"]} pairs of matches: {(string)d["verdict"]!}");
            if (d["test"] is JsonObject t) Console.WriteLine($"  test for {t["points"]} points: evidence {t["evidence"]}, decided at +{t["needed"]} or -{t["needed"]}");
            if (d["msPerDecision"] is JsonObject ms) Console.WriteLine($"  thinking per decision: {ms["a"]} ms against {ms["b"]} ms; {d["turns"]} turns per match" + ((int)d["refusedPlays"]!["a"]! + (int)d["refusedPlays"]!["b"]! > 0 ? $"; plays refused: {d["refusedPlays"]!["a"]} and {d["refusedPlays"]!["b"]}" : ""));
            if (duels.Count > 1 || d["matchesWithGod"] is not JsonArray gods) continue;
            Console.WriteLine($"\n{"matches with",-14} {"won",7} {"95% interval",18} {"pairs",6}");
            foreach (var g in gods) Console.WriteLine($"{(string)g!["god"]!,-14} {Pct(g["winRateA"]),7} {Pct(g["low"]) + " - " + Pct(g["high"]),18} {g["pairs"],6}");
            if (d["lostPairs"] is JsonArray { Count: > 0 } lost) Console.WriteLine($"\nLost both matches of the pairs {string.Join(", ", lost.Take(10))}. To read one: the same command with --pair <n>");
        }
        foreach (var n in (JsonArray)o["warnings"]!) Console.WriteLine("Note: " + n);
        if (o["errors"] is JsonArray errors) { Console.WriteLine($"{o["failedPairs"]} pairs FAILED and are not counted:"); foreach (var e in errors.Take(3)) Console.WriteLine($"  pair {e!["pair"]}, {e["bots"]}: {e["error"]}"); }
    }
}
