using System.Text.Json.Nodes;
using KrosPlus.Cli;
using KrosPlus.Cli.Simulator;
using KrosPlus.Sim;
using Xunit;

// krosplus sim: what a person or a coding agent gets from the terminal. These replace Console.Out and
// KROSPLUS_HOME, so they run on their own.
[CollectionDefinition("console", DisableParallelization = true)]
public class ConsoleCollection { }

[Collection("console")]
public class SimCliTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "krosplus-sim-" + Guid.NewGuid().ToString("N"));
    readonly string? home = Environment.GetEnvironmentVariable("KROSPLUS_HOME");
    readonly TextWriter stdout = Console.Out, stderr = Console.Error;

    public SimCliTests() { Directory.CreateDirectory(dir); Environment.SetEnvironmentVariable("KROSPLUS_HOME", dir); }
    public void Dispose()
    {
        Console.SetOut(stdout); Console.SetError(stderr);
        Environment.SetEnvironmentVariable("KROSPLUS_HOME", home);
        try { Directory.Delete(dir, true); } catch { }
    }

    (int Code, string Out, string Err) Sim(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        Console.SetOut(o); Console.SetError(e);
        int code = SimCli.Run(args.ToList());
        return (code, o.ToString(), e.ToString());
    }

    JsonNode Json(params string[] args)
    {
        var (code, text, _) = Sim(args.Append("--json").ToArray());
        Assert.True(code == 0, text);
        return JsonNode.Parse(text)!;
    }

    string Error(params string[] args)
    {
        var (code, text, _) = Sim(args.Append("--json").ToArray());
        Assert.Equal(1, code);
        var o = JsonNode.Parse(text)!;
        Assert.False((bool)o["ok"]!);
        return (string)o["error"]!;
    }

    [Fact]
    public void Every_policy_knob_is_documented() => Assert.Equal(Policy.Knobs.OrderBy(k => k), SimCli.DocumentedKnobs.OrderBy(k => k));

    [Fact]
    public void The_help_names_every_option() => Assert.All(new[] { "--vs", "--swap", "--policy", "--vs-policy", "--games", "--seed", "--first", "--jobs", "--time-limit", "--logs", "--out", "--decisions", "--end", "--json" },
        o => Assert.Contains(o, SimCli.Usage));

    [Fact]
    public void A_deck_goes_to_a_file_and_back()
    {
        var o = Json("deck", "cra_mid", "--swap", "curse=nun".Replace("curse", Deck.Find("cra_mid").Cards[0].ToLower()), "--policy", "aggression=0.9");
        string file = Path.Combine(dir, "mine.json");
        File.WriteAllText(file, o.ToJsonString());
        var back = Json("deck", file);
        Assert.Equal(o["cards"]!.ToJsonString(), back["cards"]!.ToJsonString());
        Assert.Equal(o["policy"]!.ToJsonString(), back["policy"]!.ToJsonString());
        Assert.Equal(1, (int)back["cards"]!["Nun"]!);
        Assert.Equal(0.9, (double)back["policy"]!["aggression"]!);
    }

    [Fact]
    public void A_deck_comes_from_the_match_history()
    {
        var deck = Deck.Find("iop_tofu");
        using (var db = new KrosPlus.Sqlite(Path.Combine(dir, "matches.db")))
        {
            db.Exec(KrosPlus.HistorySchema.Sql);
            var cards = new JsonArray(deck.Cards.GroupBy(c => c).Select(g => (JsonNode)new JsonObject { ["id"] = Registry.IdOf(g.Key), ["name"] = "in another language", ["count"] = g.Count() }).ToArray());
            db.Run("INSERT INTO matches(id, started_at, game_type, my_god, deck_name, deck_cards) VALUES (?,?,?,?,?,?)", 4L, "2026-12-20T10:00:00Z", "RandomRanked", "Iop", "Bash", cards.ToJsonString());
        }
        foreach (var reference in new[] { "match:4", "match:latest" })
        {
            var o = Json("deck", reference);
            Assert.Equal(45, ((JsonObject)o["cards"]!).Sum(c => (int)c.Value!));
            Assert.Empty((JsonArray)o["problems"]!);
            Assert.Equal("Iop", (string)o["god"]!);
        }
        Assert.Contains("no such match", Error("deck", "match:5"));
    }

    [Fact]
    public void Mistakes_are_explained()
    {
        Assert.Contains("sim decks", Error("deck", "nothing"));
        Assert.Contains("--bogus", Error("run", "iop_tofu", "--bogus"));
        Assert.Contains("does not take --logs", Error("compare", "iop_tofu", "iop_forgotten", "--logs", dir));
        Assert.Contains("curse_policy", Error("run", "iop_tofu", "--policy", "curses=1"));
        Assert.Contains("hold, spare, asap", Error("run", "iop_tofu", "--policy", "curse_policy=never"));
        Assert.Contains("is not in", Error("deck", "iop_tofu", "--swap", "Nun=Curse"));
        Assert.Contains("Close: ", Error("deck", "iop_tofu", "--swap", "Archil=Nun"));
        Assert.Contains("--swap", Error("compare", "iop_tofu"));
        Assert.Contains("whole number", Error("run", "iop_tofu", "--games", "many"));
        Assert.Contains("unknown command", Error("dance"));
    }

    [Fact]
    public void Run_gives_the_same_numbers_however_many_jobs()
    {
        string Go(string jobs) => Json("run", "iop_tofu", "--vs", "cra_aggro,sram_combo", "--games", "4", "--jobs", jobs, "--policy", "depth2=0", "--vs-policy", "depth2=0").ToJsonString();
        string one = Go("1");
        Assert.Equal(one, Go("4"));
        var o = JsonNode.Parse(one)!;
        Assert.Equal(8, (int)o["games"]!);
        Assert.Equal(new[] { "cra_aggro", "sram_combo" }, ((JsonArray)o["opponents"]!).Select(x => (string)x!["deck"]!));
        Assert.Contains(((JsonArray)o["cards"]!), c => (string)c!["name"]! == "Archilles" && (int)c["copies"]! == 3);
        Assert.Null(o["errors"]);
    }

    [Fact]
    public void Compare_pairs_the_same_matches()
    {
        var o = Json("compare", "iop_tofu", "iop_tofu", "--vs", "cra_aggro", "--games", "3", "--vs-policy", "depth2=0");
        Assert.Equal(0, (double)o["difference"]!);
        Assert.Equal("no clear difference", (string)o["verdict"]!);
        Assert.True((double)o["low"]! < 0 && (double)o["high"]! > 0);
    }

    [Fact]
    public void The_interval_of_paired_differences()
    {
        var (mean, low, high) = SimBatch.Paired(Enumerable.Repeat(1.0, 60).Concat(Enumerable.Repeat(0.0, 140)).ToList());
        Assert.Equal(0.3, mean, 3);
        Assert.True(low > 0.2 && high < 0.4);
        (_, low, high) = SimBatch.Paired(new[] { 1.0 });
        Assert.True(low < 0 && high > 0.9);
        var (l, h) = SimBatch.Wilson(50, 100);
        Assert.Equal((0.404, 0.596), (Math.Round(l, 3), Math.Round(h, 3)));
    }

    [Fact]
    public void One_match_with_the_bots_thoughts()
    {
        var o = Json("game", "iop_tofu", "--vs", "cra_aggro", "--seed", "2", "--decisions", "--policy", "depth2=0", "--vs-policy", "depth2=0");
        var log = ((JsonArray)o["log"]!).Select(l => (string)l!).ToList();
        Assert.Contains(log, l => l.StartsWith("      ? "));
        Assert.StartsWith("RESULT", log[^1]);
    }

    [Fact]
    public void A_match_is_played_command_by_command()
    {
        var o = Json("play", "new", "iop_tofu", "--vs", "cra_aggro", "--seed", "3", "--first", "me", "--id", "a", "--vs-policy", "depth2=0", "--policy", "depth2=0");
        Assert.Equal("mulligan", (string)o["phase"]!);
        Assert.Contains("mulligan first", Error("play", "act", "a", "1"));
        Assert.Contains("already exists", Error("play", "new", "iop_tofu", "--vs", "cra_aggro", "--id", "a"));
        o = Json("play", "mulligan", "a", "0,1");
        Assert.All((JsonArray)o["foe"]!["dofus"]!, d => Assert.Null(d!["real"]));             // the bot's secrets stay secret
        Assert.Equal(3, ((JsonArray)o["you"]!["dofus"]!).Count(d => (bool)d!["real"]!));
        for (int n = 0; (string)o["phase"]! != "over" && n < 400; n++)
        {
            if ((string)o["phase"]! == "choice") { o = Json("play", "choose", "a", "0"); continue; }
            var hints = (JsonArray)Json("play", "hint", "a")["plays"]!;
            string play = hints.Count == 0 ? "end" : (string)hints[0]!["text"]!;
            if (play.StartsWith("use reserve, then ")) { Json("play", "act", "a", "reserve"); play = play["use reserve, then ".Length..]; }
            var text = JsonNode.Parse(Sim("play", "show", "a", "--json").Out)!;
            Assert.Equal((int)text["turn"]!, (int)Json("play", "show", "a")["turn"]!);          // loading it again gives the same match
            o = Json("play", "act", "a", play);
            if (n > 40 && (string)o["phase"]! == "play") { o = Json("play", "concede", "a"); }
        }
        Assert.Contains((string)o["result"]!, new[] { "victory", "defeat", "draw" });
        Assert.Contains("over", Error("play", "act", "a", "end"));
        Assert.Contains("RESULT", Sim("play", "log", "a").Out);
        Assert.Equal(new[] { "a" }, ((JsonArray)Json("play", "list")["matches"]!).Select(m => (string)m!));
        Assert.Contains("made of letters", Error("play", "show", "../a"));
    }

    [Fact]
    public void A_card_that_asks_for_a_choice_waits_for_the_answer()
    {
        string file = Path.Combine(dir, "speed.json");
        File.WriteAllText(file, "{\"name\": \"Speed\", \"god\": \"Cra\", \"cards\": {\"Light Speed\": 15, \"Scareguts\": 15, \"Black Tofu\": 15}}");
        string idle = Path.Combine(dir, "idle.json");
        File.WriteAllText(idle, "{\"cards\": {\"Scareguts\": 45}}");
        Json("play", "new", file, "--vs", idle, "--seed", "1", "--first", "me", "--id", "c", "--vs-policy", "depth2=0");
        var o = Json("play", "mulligan", "c", "none");
        for (int n = 0; (string)o["phase"]! == "play" && n < 60; n++)
        {
            var plays = ((JsonArray)o["actions"]!).Select(a => (string)a!["text"]!).ToList();
            int mine = ((JsonArray)o["board"]!).Count(m => (string)m!["owner"]! == "you");
            string next = (mine > 2 ? plays.FirstOrDefault(p => p.StartsWith("play Light Speed")) : null) ?? plays.FirstOrDefault(p => p.StartsWith("play Scareguts") || p.StartsWith("play Black Tofu")) ?? "end";
            o = Json("play", "act", "c", next);
        }
        Assert.Equal("choice", (string)o["phase"]!);
        Assert.True(((JsonArray)o["choice"]!["options"]!).Count > 1);
        Assert.Contains("choice first", Error("play", "act", "c", "end"));
        Assert.Contains("no option", Error("play", "choose", "c", "99"));
        o = Json("play", "choose", "c", "1");
        Assert.NotEqual("choice", (string)o["phase"]!);
        Assert.Contains("choice (", Sim("play", "log", "c").Out);
    }

    [Fact]
    public void Styles_measures_how_the_built_in_decks_play()
    {
        string part = Path.Combine(dir, "part.json"), code = Path.Combine(dir, "styles.cs");
        var one = Json("styles", "--games", "1", "--jobs", "1", "--out", part);
        Assert.Equal(2, one["decks"]!.AsArray().Count);                      // the two decks that played
        var both = Json("styles", part, part, "--out", code);                // two parts add up
        Assert.All(both["decks"]!.AsArray(), d => Assert.Equal(2, (int)d!["matches"]!));
        Assert.Contains((string)both["decks"]![0]!["deck"]!, File.ReadAllText(code));
    }
}
