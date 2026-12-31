using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim;

/// <summary>How the built-in decks play: every deck against every other, both played by the bot of an offline match.
/// Several processes may each write a part; `sim styles part1.json part2.json --out sim/DeckStyles.g.cs` adds them up.</summary>
public static class SimStyles
{
    const int EARLY = 7;                                          // turns
    const int THREATS = 5, FAVOURITES = 6, COMBOS = 5;
    const double RARE = 0.12;                                     // a card drawn in fewer of the matches says too little
    const double TIMES = 1.6, TOGETHER = 0.25;                    // a combo: so many times as often as by chance, and so often at all

    /// <summary>What is added up for one deck.</summary>
    public sealed class Sum
    {
        public int Matches { get; set; }
        public double Won { get; set; }
        public double Rounds { get; set; }
        public double Early { get; set; }
        public int Turns { get; set; }
        public double Hand { get; set; }
        public double Minions { get; set; }
        public Dictionary<string, int> Drawn { get; set; } = new();      // matches in which the card was drawn
        public Dictionary<string, int> DrawnPlayed { get; set; } = new();   // and played too
        public Dictionary<string, int> Damage { get; set; } = new();
        public Dictionary<string, Dictionary<int, int>> When { get; set; } = new();     // turns in which it was played
        public Dictionary<string, int> Both { get; set; } = new();       // matches in which two cards were played
        public Dictionary<string, int> Same { get; set; } = new();       // and in the same turn

        static void Into<T>(Dictionary<T, int> to, IEnumerable<KeyValuePair<T, int>> from) where T : notnull { foreach (var (k, n) in from) to[k] = to.GetValueOrDefault(k) + n; }
        public void Add(Sum o)
        {
            Matches += o.Matches; Won += o.Won; Rounds += o.Rounds; Early += o.Early; Turns += o.Turns; Hand += o.Hand; Minions += o.Minions;
            Into(Drawn, o.Drawn); Into(DrawnPlayed, o.DrawnPlayed); Into(Damage, o.Damage); Into(Both, o.Both); Into(Same, o.Same);
            foreach (var (card, turns) in o.When) { if (!When.TryGetValue(card, out var mine)) When[card] = mine = new(); Into(mine, turns); }
        }
    }

    /// <summary>Notes what its side has when it ends a turn, and how the enemy Dofus stood before turn EARLY + 1.</summary>
    sealed class Watched : IPlayer
    {
        readonly IPlayer player;
        public int Turns, Hand, Minions;
        public int? Early;
        public Watched(IPlayer player) => this.player = player;
        public static int Taken(Game g, int p) => g.Dofus[1 - p].Sum(d => d.Destroyed ? Game.DOFUS_LIFE : Math.Max(0, Game.DOFUS_LIFE - d.Life));
        public List<int> Mulligan(Game view, int p) => player.Mulligan(view, p);
        public void NewTurn() => player.NewTurn();
        public Pick Decide(Game view, int p)
        {
            if (view.Round > EARLY) Early ??= Taken(view, p);
            int hand = view.Players[p].Hand.Count, minions = view.Minions.Count(m => m.Owner == p);
            var pick = player.Decide(view, p);
            if (pick == null) { Turns++; Hand += hand; Minions += minions; }
            return pick!;
        }
    }

    static (Sum First, Sum Second) Play(Deck a, Deck b, int seed)
    {
        var game = new Game(a.Cards, b.Cards, (ulong)seed);
        var who = new[] { a, b }.Select(d => new Watched(new Planner(Planner.Strong(d.Policy)))).ToArray();
        Runner.Play(game, who[0], who[1]);
        Sum Of(int p, Deck deck)
        {
            var own = deck.Cards.ToHashSet();
            var s = new Sum { Matches = 1, Won = game.Winner == p ? 1 : game.Winner == Game.DRAW ? 0.5 : 0, Rounds = game.Round, Early = who[p].Early ?? Watched.Taken(game, p), Turns = who[p].Turns, Hand = who[p].Hand, Minions = who[p].Minions };
            var played = game.Stats[p].Played.Where(x => own.Contains(x.Card)).GroupBy(x => x.Card).ToDictionary(g => g.Key, g => g.Select(x => x.Round).ToHashSet());
            foreach (var card in game.Stats[p].Drawn.Select(x => x.Card).Where(own.Contains).Concat(played.Keys).Distinct()) { s.Drawn[card] = 1; if (played.ContainsKey(card)) s.DrawnPlayed[card] = 1; }
            foreach (var (card, n) in game.Stats[p].DofusDamage) s.Damage[card] = n;
            foreach (var (card, turns) in played) s.When[card] = turns.ToDictionary(t => t, _ => 1);
            var names = played.Keys.OrderBy(n => n, StringComparer.Ordinal).ToList();
            for (int i = 0; i < names.Count; i++)
                for (int j = i + 1; j < names.Count; j++)
                {
                    string both = names[i] + "+" + names[j];
                    s.Both[both] = 1;
                    if (played[names[i]].Overlaps(played[names[j]])) s.Same[both] = 1;
                }
            return s;
        }
        return (Of(0, a), Of(1, b));
    }

    public static DeckStyle Measure(string key, Sum s)
    {
        var known = s.Drawn.Where(c => c.Value >= RARE * s.Matches).ToList();
        double taken = Math.Max(1, s.Damage.Values.Sum());
        var style = new DeckStyle { Key = key, Matches = s.Matches, WinRate = s.Won / s.Matches, Turns = s.Rounds / s.Matches, Early = s.Early / s.Matches, Hand = s.Hand / s.Turns, Minions = s.Minions / s.Turns };
        // The Prisms give every deck its Curses: they say nothing about one of them.
        style.Threats = s.Damage.Where(c => c.Key != "Curse").OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal).Take(THREATS).Select(c => (c.Key, c.Value / taken)).ToList();
        style.Favourites = known.Select(c => (Card: c.Key, Share: s.DrawnPlayed.GetValueOrDefault(c.Key) / (double)c.Value)).OrderByDescending(c => c.Share).ThenBy(c => c.Card, StringComparer.Ordinal).Take(FAVOURITES).ToList();
        // By chance: both on some turn each, as the matches have it, but one knowing nothing of the other.
        double Chance(string a, string b)
        {
            double On(string card, int t) => Math.Min(1, s.When[card].GetValueOrDefault(t) / (double)s.DrawnPlayed[card]);
            return 1 - s.When[a].Keys.Aggregate(1.0, (none, t) => none * (1 - On(a, t) * On(b, t)));
        }
        style.Combos = s.Same.Where(x => s.Both[x.Key] >= Math.Max(15, 0.08 * s.Matches)).Select(x =>
            {
                var c = x.Key.Split('+');
                double share = x.Value / (double)s.Both[x.Key];
                return (c[0], c[1], Share: share, Times: share / Math.Max(1e-6, Chance(c[0], c[1])));
            }).Where(c => c.Times >= TIMES && c.Share >= TOGETHER).OrderByDescending(c => c.Times * Math.Sqrt(c.Share)).Take(COMBOS).ToList();
        return style;
    }

    public static (JsonObject Result, Action Text) Run(SimArgs a)
    {
        a.Only("styles", "--games", "--seed", "--jobs", "--time-limit", "--out");
        var decks = Deck.BuiltIn;
        var all = decks.ToDictionary(d => d.Key, _ => new Sum());
        var files = a.From(1).ToList();
        var clock = Stopwatch.StartNew();
        string? to = a.Get("--out");
        foreach (var file in files)
            foreach (var (key, sum) in JsonSerializer.Deserialize<Dictionary<string, Sum>>(File.ReadAllText(file))!)
                if (all.TryGetValue(key, out var mine)) mine.Add(sum);
        if (files.Count == 0)
        {
            // Every couple once with each going first, in an order of the seed, then again.
            int games = a.Int("--games", 506, 1), seed = a.Int("--seed", 1);
            var couples = (from i in Enumerable.Range(0, decks.Count) from j in Enumerable.Range(0, decks.Count) where i != j select (i, j)).ToList();
            var rng = new Rng((ulong)seed);
            var plan = new List<(int I, int J)>();
            while (plan.Count < games) { rng.Shuffle(couples); plan.AddRange(couples); }
            var s = new BatchSettings { Jobs = a.Int("--jobs", BatchSettings.DefaultJobs, 1), TimeLimit = a.Int("--time-limit", 0, 1) };
            foreach (var x in SimBatch.Many(games, s, n => new { plan[n].I, plan[n].J, Sums = Play(decks[plan[n].I], decks[plan[n].J], seed + n) }))
            {
                all[decks[x.I].Key].Add(x.Sums.First);
                all[decks[x.J].Key].Add(x.Sums.Second);
            }
        }
        var styles = decks.Where(d => all[d.Key].Matches > 0).Select(d => Measure(d.Key, all[d.Key])).OrderBy(s => s.Early).ToList();
        if (to != null)
            File.WriteAllText(to, to.EndsWith(".cs")
                ? "// Written by `krosplus sim styles`.\n#nullable disable\nnamespace KrosPlus.Sim\n{\n    public sealed partial class DeckStyle\n    {\n        const string measured = @\"\n" + string.Concat(styles.Select(s => s + "\n")) + "\";\n    }\n}\n"
                : JsonSerializer.Serialize(all));
        string P(double x) => (100 * x).ToString("0", CultureInfo.InvariantCulture) + "%";
        string D(double x) => x.ToString("0.0", CultureInfo.InvariantCulture);
        var o = new JsonObject { ["seconds"] = Math.Round(clock.Elapsed.TotalSeconds, 1), ["decks"] = new JsonArray(styles.Select(s => (JsonNode)new JsonObject
        {
            ["deck"] = s.Key, ["matches"] = s.Matches, ["winRate"] = Math.Round(s.WinRate, 3), ["turns"] = Math.Round(s.Turns, 1), ["dofusLifeTakenEarly"] = Math.Round(s.Early, 2), ["cardsInHand"] = Math.Round(s.Hand, 2), ["minions"] = Math.Round(s.Minions, 2),
            ["dofusDamageBy"] = SimDecks.Strings(s.Threats.Select(c => $"{c.Card} {P(c.Share)}")), ["playedMost"] = SimDecks.Strings(s.Favourites.Select(c => $"{c.Card} {P(c.Share)}")),
            ["playedTogether"] = SimDecks.Strings(s.Combos.Select(c => $"{c.First} + {c.Second} {P(c.Share)}, {D(c.Times)} times chance")),
        }).ToArray()) };
        return (o, () =>
        {
            Console.WriteLine($"From cautious to aggressive (the life taken from the enemy Dofus in the first {EARLY} turns):");
            foreach (var s in styles)
            {
                Console.WriteLine($"\n{s.Key,-20} taken {D(s.Early)}  won {P(s.WinRate)} of {s.Matches}  {D(s.Turns)} turns  {D(s.Hand)} cards in hand  {D(s.Minions)} minions");
                Console.WriteLine("  Dofus damage by:  " + string.Join(", ", s.Threats.Select(c => $"{c.Card} {P(c.Share)}")));
                Console.WriteLine("  played most:      " + string.Join(", ", s.Favourites.Select(c => $"{c.Card} {P(c.Share)}")));
                Console.WriteLine("  played together:  " + string.Join(", ", s.Combos.Select(c => $"{c.First} + {c.Second} {P(c.Share)} ({D(c.Times)}x)")));
            }
        });
    }
}
