using System.Text.Json.Nodes;
using KrosPlus.Cli.Simulator;
using KrosPlus.Sim;
using Xunit;

// The arena: bots that see only what they may, and numbers that can be trusted.
public class SimArenaTests
{
    // A match some turns in, and the player to move.
    static Game Middle(int n, int turns)
    {
        var decks = Deck.BuiltIn;
        var g = new Game(decks[n % decks.Count].Cards, decks[(n * 7 + 3) % decks.Count].Cards, (ulong)n);
        var bots = new[] { new Bot(new Policy { Depth2 = 0 }), new Bot(new Policy { Depth2 = 0 }) };
        for (int p = 0; p < 2; p++) g.Mulligan(p, bots[p].Mulligan(g.SeenBy(p), p));
        g.Start();
        for (int t = 0; t < turns && g.Phase == "play"; t++) Runner.TakeTurn(g, bots[g.Active]);
        return g;
    }

    // Everything a player holds in hands when it decides.
    static string Picture(Game v)
    {
        string Card(Card c) => $"{c.Name}#{c.Uid} {c.CostSet} {c.CostDelta} {c.DearerBy} {c.FreeOn} {c.Held} {c.Shown}";
        return string.Join("\n", v.Players.Select(p => $"{p.Ap} {p.Reserve} {p.Seeds} | {string.Join(", ", p.Hand.Select(Card))} | {string.Join(", ", p.Deck.Select(Card))} | {string.Join(", ", p.Discard)}"))
            + "\n" + string.Join(", ", v.Minions) + "\n" + string.Join(" | ", v.Dofus.Select(s => string.Join(", ", s.Select(d => $"{d.Life} {d.Real} {d.Revealed}")))) + "\n" + v.Seed + " " + v.Rng.Bits();
    }

    // Another match that looks the same to p: other cards in the other hand and deck, other real Dofus, another order of p's own deck.
    static Game Elsewhere(Game g, int p)
    {
        var x = g.Clone(99);
        var them = x.Players[1 - p];
        var others = Registry.Defined.Where(d => !d.Token).Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        foreach (var c in them.Hand.Concat(them.Deck).Where(c => !c.Shown)) { c.Name = x.Rng.Choice(others); c.CostDelta = x.Rng.Randrange(3); c.Uid += 5000; }
        var hidden = x.Dofus[1 - p].Where(d => !d.Revealed && !d.Destroyed).ToList();
        var real = hidden.Select(d => d.Real).Reverse().ToList();
        for (int i = 0; i < hidden.Count; i++) hidden[i].Real = real[i];
        return x;
    }

    [Fact]
    public void A_player_cannot_see_what_is_hidden()
    {
        int moved = 0;
        for (int n = 0; n < 48; n++)
        {
            var g = Middle(n, n % 12);
            if (g.Phase != "play") continue;
            for (int p = 0; p < 2; p++)
            {
                var x = Elsewhere(g, p);
                if (Picture(x) != Picture(g)) moved++;
                Assert.Equal(Picture(g.SeenBy(p)), Picture(x.SeenBy(p)));
                Assert.All(g.SeenBy(p).Players[1 - p].Hand.Zip(g.Players[1 - p].Hand), c => Assert.True(c.Second.Shown ? c.First.Name == c.Second.Name : c.First.Name == "Comen Goe"));
                Assert.Equal(g.Players[p].Hand.Select(c => c.Name), g.SeenBy(p).Players[p].Hand.Select(c => c.Name));
                Assert.Equal(g.Players[p].Deck.Select(c => c.Name).OrderBy(c => c), g.SeenBy(p).Players[p].Deck.Select(c => c.Name).OrderBy(c => c));
            }
        }
        Assert.True(moved > 60);                                   // the other matches really were others
    }

    [Theory]
    [InlineData("quick")]
    [InlineData("thinker:think=16")]
    [InlineData("rusher:think=16")]
    [InlineData("defender:think=16")]
    [InlineData("offline")]
    public void No_bot_decides_by_what_is_hidden(string bot)
    {
        for (int n = 1; n < 24; n += 3)
        {
            var g = Middle(n, 3 + n % 6);
            if (g.Phase != "play") continue;
            int p = g.Active;
            string Choice(Game on)
            {
                var pick = new Contestant(bot).Sit(Deck.BuiltIn[0], Deck.BuiltIn[1], false).Decide(on.SeenBy(p), p);
                return pick == null ? "end" : pick.UseReserve + " " + pick.Action;
            }
            Assert.Equal(Choice(g), Choice(Elsewhere(g, p)));
        }
    }

    [Fact]
    public void Looking_does_not_change_the_match()
    {
        string Log(bool look)
        {
            var g = Middle(5, 4);
            for (int t = 0; t < 6 && g.Phase == "play"; t++)
            {
                if (look) for (int i = 0; i < 3; i++) { g.SeenBy(0).Draw(0, 2); g.SeenBy(1, true); }
                Runner.TakeTurn(g, new Bot(new Policy { Depth2 = 0 }));
            }
            return g.LogText();
        }
        Assert.Equal(Log(false), Log(true));
    }

    [Fact]
    public void An_open_hand_is_seen_and_the_rest_is_not()
    {
        var g = Middle(4, 5);
        var v = g.SeenBy(0, true);
        Assert.Equal(g.Players[1].Hand.Select(c => c.Name), v.Players[1].Hand.Select(c => c.Name));
        Assert.All(v.Players[1].Deck.Where(c => !c.Shown), c => Assert.Equal("Comen Goe", c.Name));
    }

    [Fact]
    public void The_opponents_deck_is_not_in_the_book()
    {
        var other = SimDecks.Resolve("cra_mid");
        Planner Sit(string bot, bool known) => (Planner)new Contestant(bot).Sit(SimDecks.Resolve("iop_forgotten"), other, known);
        Assert.Equal(Deck.BuiltIn.Count - 1, Sit("thinker", false).Book.Count);
        Assert.DoesNotContain(Sit("thinker", false).Book, d => d.Key == "cra_mid");
        Assert.Contains(Sit("thinker", true).Book, d => d.Key == "cra_mid");
        Assert.Equal(other, Assert.Single(Sit("thinker+deck", false).Book));
    }

    [Fact]
    public void Every_god_plays_as_often_whatever_its_number_of_decks()
    {
        var decks = Deck.BuiltIn;
        var plan = SimArena.Schedule(decks, 990, 1);
        var times = plan.SelectMany(p => new[] { decks[p.First].God, decks[p.Second].God }).GroupBy(g => g).Select(g => g.Count()).ToList();
        Assert.Equal(10, times.Count);
        Assert.True(times.Max() - times.Min() <= 45, $"{times.Min()} to {times.Max()}");
        Assert.All(plan, p => Assert.NotEqual(p.First, p.Second));
        Assert.Equal(plan.Take(50), SimArena.Schedule(decks, 50, 1));      // more pairs only add to the fewer
    }

    [Fact]
    public void A_bot_is_exactly_as_good_as_itself()
    {
        var bot = new Contestant("quick:depth2=0");
        var decks = Deck.BuiltIn.ToList();
        var plan = SimArena.Schedule(decks, 12, 3);
        for (int i = 0; i < plan.Count; i++)
        {
            var r = SimArena.PlayPair(bot, bot, decks, plan[i], i, 3, false);
            Assert.Null(r.Error);
            Assert.Equal(0.5, r.Score);
        }
    }

    // Pairs like those of two real bots: about half are split.
    static IEnumerable<double> Pairs(Random dice, double better)
    {
        while (true) { double x = dice.NextDouble(); yield return x < 0.22 + better ? 1 : x < 0.44 ? 0 : 0.5; }
    }

    // With --test 3, played 300 times over: a bot no better passes, and one 3 points better fails, about 1 time in 20.
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.03)]
    public void The_test_is_seldom_wrong(double better)
    {
        var dice = new Random(7);
        int wrong = 0, undecided = 0;
        long played = 0;
        for (int n = 0; n < 300; n++)
        {
            var scores = new List<double>();
            foreach (var s in Pairs(dice, better))
            {
                scores.Add(s);
                if (scores.Count % 32 == 0 && (SimArena.Decided(scores, 0.03) || scores.Count >= 9984)) break;
            }
            played += scores.Count;
            if (!SimArena.Decided(scores, 0.03)) undecided++;
            else if (SimArena.Evidence(scores, 0.03) > 0 != better > 0) wrong++;
        }
        Assert.True(wrong <= 25 && undecided <= 3, $"wrong {wrong}, undecided {undecided} of 300, {played / 300} pairs each");
    }

    [Fact]
    public void Ratings_follow_the_wins()
    {
        // b beats a 76 to 24, c beats b the same way: about 200 points each.
        var r = SimArena.Ratings(new double[,] { { 0, 240, 91 }, { 760, 0, 240 }, { 909, 760, 0 } });
        Assert.Equal(1000, r[0], 3);
        Assert.InRange(r[1], 1190, 1210);
        Assert.InRange(r[2], 1390, 1410);
    }
}

[Collection("console")]
public class SimArenaCliTests
{
    static (int Code, JsonNode Out) Arena(params string[] args)
    {
        var (stdout, stderr) = (Console.Out, Console.Error);
        var o = new StringWriter();
        try
        {
            Console.SetOut(o); Console.SetError(new StringWriter());
            int code = SimCli.Run(args.Prepend("arena").Append("--json").ToList());
            return (code, JsonNode.Parse(o.ToString())!);
        }
        finally { Console.SetOut(stdout); Console.SetError(stderr); }
    }

    [Fact]
    public void The_arena_gives_the_same_result_however_many_jobs()
    {
        string Go(string jobs)
        {
            var (code, o) = Arena("quick:depth2=0", "pass", "--test", "10", "--pairs", "400", "--jobs", jobs);
            Assert.Equal(0, code);
            Assert.True((bool)o["duels"]![0]!["test"]!["decided"]!);
            Assert.Equal(0, (int)o["failedPairs"]!);
            Assert.Equal("quick:depth2=0 is better", (string)o["duels"]![0]!["verdict"]!);
            o["seconds"] = 0; o["duels"]![0]!["msPerDecision"] = null;
            return o.ToJsonString();
        }
        Assert.Equal(Go("1"), Go("5"));
    }

    [Fact]
    public void Three_bots_get_ratings()
    {
        var (_, o) = Arena("quick:depth2=0", "pass", "quick:depth2=0,aggression=3", "--pairs", "6");
        Assert.Equal(3, ((JsonArray)o["duels"]!).Count);
        Assert.Equal("pass", (string)((JsonArray)o["ratings"]!)[2]!["bot"]!);
        Assert.Equal(1000, (double)((JsonArray)o["ratings"]!).Single(r => (string)r!["bot"]! == "quick:depth2=0")!["rating"]!);
    }

    [Fact]
    public void One_pair_can_be_read()
    {
        var (_, o) = Arena("quick:depth2=0", "pass", "--pair", "3");
        Assert.Equal(2, ((JsonArray)o["matches"]!).Count);
        Assert.Contains((JsonArray)o["matches"]![0]!["log"]!, l => ((string)l!).StartsWith("      ? "));
    }

    [Fact]
    public void Mistakes_are_explained()
    {
        string Error(params string[] args) { var (code, o) = Arena(args); Assert.Equal(1, code); return (string)o["error"]!; }
        Assert.Contains("two bots", Error("quick"));
        Assert.Contains("thinker", Error("quick", "genius"));
        Assert.Contains("horizon", Error("quick", "thinker:horizn=2"));
        Assert.Contains("+", Error("quick", "thinker+eyes"));
        Assert.Contains("two bots", Error("quick", "pass", "thinker", "--test", "3"));
    }
}
