using System.Diagnostics;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;

// Many matches of bot against bot, in parallel, and their statistics.
public sealed class GameResult
{
    public int Seed;
    public bool DeckFirst;
    public double Score;            // 1 won, 0.5 drawn, 0 lost, for the deck under test
    public int Turns;
    public string Reason = "";
    public string? Error;
    public PlayerStats Mine = new(), Theirs = new();
    public List<string> HandLeft = new();
}

public sealed class BatchSettings
{
    public int Games = 100, Seed = 1, Jobs = DefaultJobs, TimeLimit;       // TimeLimit in seconds, 0: none
    public string First = "alternate";                                     // alternate, deck, opponent
    public bool Check = true;                                              // the invariants after every action
    public string? Logs;
    public int LogGames;
    public static int DefaultJobs => Math.Max(1, Environment.ProcessorCount - 2);
}

public static class SimBatch
{
    public static GameResult PlayOne(Deck deck, Deck opponent, int index, BatchSettings s, string logPrefix = "game")
    {
        int seed = s.Seed + index;
        bool deckFirst = s.First == "alternate" ? index % 2 == 0 : s.First == "deck";
        int me = deckFirst ? 0 : 1;
        var r = new GameResult { Seed = seed, DeckFirst = deckFirst };
        var game = deckFirst ? new Game(deck.Cards, opponent.Cards, (ulong)seed) : new Game(opponent.Cards, deck.Cards, (ulong)seed);
        try
        {
            var mine = Planner.For(deck.Policy.Clone());
            var theirs = Planner.For(opponent.Policy.Clone());
            Runner.Play(game, deckFirst ? mine : theirs, deckFirst ? theirs : mine, s.Check);
            if (!game.Over) r.Error = $"the match did not end (round {game.Round})";
        }
        catch (Exception e) { r.Error = $"{e.GetType().Name}: {e.Message}{Environment.NewLine}{e.StackTrace}"; }
        r.Score = game.Winner == me ? 1 : game.Winner == Game.DRAW ? 0.5 : 0;
        r.Turns = game.Round;
        r.Reason = game.WinReason ?? "";
        r.Mine = game.Stats[me];
        r.Theirs = game.Stats[1 - me];
        r.HandLeft = game.Players[me].Hand.Select(c => c.Name).ToList();
        if (s.Logs != null && (index < s.LogGames || r.Error != null))
        {
            Directory.CreateDirectory(s.Logs);
            File.WriteAllText(Path.Combine(s.Logs, $"{logPrefix}-{seed}.log"), $"seed {seed}: {deck.Name} is P{me}, {opponent.Name} is P{1 - me}\n{game.LogText()}\n" + (r.Error == null ? "" : r.Error + "\n"));
        }
        return r;
    }

    /// <summary>play(0) to play(count - 1) on several threads; stops handing out new ones at the time limit.
    /// Returns what was played, in order. enough: asked after every so many results, all those before included; once it
    /// says yes the later ones are left out, so that the answer does not depend on the threads.</summary>
    public static List<T> Many<T>(int count, BatchSettings s, Func<int, T> play, (int Every, Func<List<T>, bool> Ask)? enough = null) where T : class
    {
        Registry.Known("");                                     // the card table, once
        // A simulation should not slow down a running game.
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException) { }
        var results = new T?[count];
        var clock = Stopwatch.StartNew();
        int next = -1, done = 0, checkedTo = 0, end = count;
        long told = 0;
        var threads = Enumerable.Range(0, Math.Max(1, Math.Min(s.Jobs, count))).Select(_ => new Thread(() =>
        {
            while (s.TimeLimit == 0 || clock.Elapsed.TotalSeconds < s.TimeLimit)
            {
                int i = Interlocked.Increment(ref next);
                if (i >= Volatile.Read(ref end)) return;
                results[i] = play(i);
                if (enough is var (every, ask))
                    lock (results)
                        while (end == count && checkedTo + every <= count && Enumerable.Range(checkedTo, every).All(k => results[k] != null))
                        {
                            checkedTo += every;
                            if (ask(results.Take(checkedTo).Select(r => r!).ToList())) Volatile.Write(ref end, checkedTo);
                        }
                int n = Interlocked.Increment(ref done);
                long now = clock.ElapsedMilliseconds, last = Interlocked.Read(ref told);
                if (now - last > 10000 && Interlocked.CompareExchange(ref told, now, last) == last) Console.Error.WriteLine($"  {n} of {count} after {now / 1000}s");
            }
        }, 16 * 1024 * 1024)).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        return results.Take(end).Where(r => r != null).Select(r => r!).ToList();
    }

    /// <summary>The 95% interval of a proportion (Wilson).</summary>
    public static (double Low, double High) Wilson(double wins, int n)
    {
        if (n == 0) return (0, 1);
        const double z = 1.96;
        double p = wins / n, den = 1 + z * z / n, mid = (p + z * z / (2 * n)) / den;
        double half = z * Math.Sqrt(p * (1 - p) / n + z * z / (4.0 * n * n)) / den;
        return (Math.Max(0, mid - half), Math.Min(1, mid + half));
    }

    public static JsonObject Rate(IReadOnlyCollection<GameResult> games)
    {
        double wins = games.Sum(g => g.Score);
        var (low, high) = Wilson(wins, games.Count);
        return new JsonObject { ["games"] = games.Count, ["winRate"] = games.Count == 0 ? null : R(wins / games.Count), ["low"] = R(low), ["high"] = R(high) };
    }

    static double R(double x, int digits = 4) => Math.Round(x, digits);

    /// <summary>The statistics of a deck over its matches, for reading by a program.</summary>
    public static JsonObject Summary(List<GameResult> all, IReadOnlyCollection<string> deck, bool cards = true)
    {
        var games = all.Where(g => g.Error == null).ToList();
        var o = Rate(games);
        var errors = all.Where(g => g.Error != null).ToList();
        if (errors.Count > 0) o["errors"] = new JsonArray(errors.Take(10).Select(e => (JsonNode)new JsonObject { ["seed"] = e.Seed, ["error"] = e.Error }).ToArray());
        if (games.Count == 0) return o;
        o["draws"] = games.Count(g => g.Score == 0.5);
        o["goingFirst"] = Rate(games.Where(g => g.DeckFirst).ToList());
        o["goingSecond"] = Rate(games.Where(g => !g.DeckFirst).ToList());
        var turns = games.Select(g => g.Turns).OrderBy(t => t).ToList();
        o["turns"] = new JsonObject { ["mean"] = R(turns.Average(), 1), ["median"] = turns[turns.Count / 2], ["min"] = turns[0], ["max"] = turns[^1] };
        var ends = new JsonObject();
        foreach (var g in games.GroupBy(g => g.Reason).OrderByDescending(g => g.Count())) ends[g.Key] = g.Count();
        o["endedBy"] = ends;
        double Per(Func<GameResult, double> f) => R(games.Average(f), 2);
        o["perGame"] = new JsonObject
        {
            ["apSpent"] = Per(g => g.Mine.ApSpent), ["apWasted"] = Per(g => g.Mine.ApWasted), ["cardsPlayed"] = Per(g => g.Mine.Played.Count),
            ["cardsLostToFullHand"] = Per(g => g.Mine.Overflow), ["cardsLeftInHand"] = Per(g => g.HandLeft.Count), ["prisms"] = Per(g => g.Mine.Prisms),
            ["opponentPrisms"] = Per(g => g.Theirs.Prisms), ["minionsKilled"] = Per(g => g.Mine.MinionsKilled), ["minionsLost"] = Per(g => g.Mine.MinionsLost),
            ["dofusDamageDealt"] = Per(g => g.Mine.DofusDamage.Values.Sum()), ["dofusDamageTaken"] = Per(g => g.Theirs.DofusDamage.Values.Sum()),
        };
        o["realDofusDestroyedBy"] = Kills(games.Where(g => g.Score == 1).Select(g => g.Mine));
        o["realDofusLostTo"] = Kills(games.Where(g => g.Score == 0).Select(g => g.Theirs));
        if (cards) o["cards"] = Cards(games, deck);
        return o;
    }

    static JsonObject Kills(IEnumerable<PlayerStats> stats)
    {
        var o = new JsonObject();
        foreach (var g in stats.SelectMany(s => s.DofusKills).Where(k => k.Real).GroupBy(k => k.By).OrderByDescending(g => g.Count()).Take(12)) o[g.Key] = g.Count();
        return o;
    }

    static JsonArray Cards(List<GameResult> games, IReadOnlyCollection<string> deck)
    {
        var rows = new JsonArray();
        var drawn = games.Select(g => g.Mine.Drawn.Select(d => d.Card).ToHashSet()).ToList();
        foreach (var name in deck.Concat(games.SelectMany(g => g.Mine.Played.Select(p => p.Card))).Distinct().OrderBy(n => n, StringComparer.Ordinal))
        {
            var with = games.Where((_, i) => drawn[i].Contains(name)).ToList();
            var without = games.Where((_, i) => !drawn[i].Contains(name)).ToList();
            var played = games.Where(g => g.Mine.Played.Any(p => p.Card == name)).ToList();
            var plays = games.SelectMany(g => g.Mine.Played.Where(p => p.Card == name)).ToList();
            JsonNode? Win(List<GameResult> g) => g.Count == 0 ? null : R(g.Average(x => x.Score), 3);
            rows.Add((JsonNode)new JsonObject
            {
                ["name"] = name, ["copies"] = deck.Count(n => n == name), ["gamesDrawn"] = with.Count, ["timesPlayed"] = plays.Count,
                ["meanTurnPlayed"] = plays.Count == 0 ? null : R(plays.Average(p => p.Round), 1), ["winRateDrawn"] = Win(with),
                ["winRateNotDrawn"] = Win(without), ["winRatePlayed"] = Win(played), ["leftInHand"] = games.Sum(g => g.HandLeft.Count(n => n == name)),
            });
        }
        return rows;
    }

    /// <summary>The mean of paired differences and its 95% interval. The interval counts one more pair won
    /// by each side, so that a few pairs that all went the same way do not look certain.</summary>
    public static (double Mean, double Low, double High) Paired(IReadOnlyCollection<double> differences)
    {
        int n = differences.Count + 2;
        double middle = differences.Sum() / n;
        double half = 1.96 * Math.Sqrt((differences.Sum(d => d * d) + 2) / n - middle * middle) / Math.Sqrt(n);
        return (differences.Count == 0 ? 0 : R(differences.Average()), R(Math.Max(-1, middle - half)), R(Math.Min(1, middle + half)));
    }
}
