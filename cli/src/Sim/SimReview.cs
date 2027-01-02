using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli.Simulator;

using KrosPlus.Sim.Review;

// `krosplus sim review`: the match review that a replay shows in the game, in the terminal; --save keeps it for the game.
public static class SimReview
{
    public static (JsonNode Json, string Text) Run(SimArgs a)
    {
        a.Only("review", "--limit", "--jobs", "--save", "--force", "--verbose");
        var history = new HistoryFile();
        var ids = a.From(1).Where(i => i != "latest").Select(i => long.TryParse(i, out long id) ? id : throw new CliError($"\"{i}\" is not a match id (krosplus history)")).ToList();
        int limit = a.Int("--limit", 1, 1);
        var rows = history.Query("SELECT id, my_index, deck_cards, result, my_god, opponent_god FROM matches WHERE replayable = 1 AND rejoined = 0 AND watched = 0 AND deck_cards IS NOT NULL AND result IS NOT NULL"
            + (ids.Count > 0 ? $" AND id IN ({string.Join(",", ids)})" : "") + " ORDER BY id DESC" + (ids.Count > 0 ? "" : $" LIMIT {limit}")).Rows;
        if (rows.Count == 0) throw new CliError("no such match that can be reviewed: it must be finished, played by you and recorded from its start (krosplus history)");
        var all = new JsonArray();
        var text = new System.Text.StringBuilder();
        foreach (var r in rows)
        {
            long id = Convert.ToInt64(r[0]);
            var clock = Stopwatch.StartNew();
            var review = a.Has("--force") ? null : history.Review(id);
            bool saved = review != null;
            if (review == null)
            {
                var deck = JsonDocument.Parse((string)r[2]).RootElement.EnumerateArray().SelectMany(x => Enumerable.Repeat(x.GetProperty("id").GetInt32(), x.GetProperty("count").GetInt32()));
                var work = new Reviewer(history.Messages(id), Convert.ToInt32(r[1]), deck, (string)r[3] == "win" ? true : (string)r[3] == "lose" ? false : null, history.MetDecks(id));
                work.Start(a.Int("--jobs", BatchSettings.DefaultJobs, 1));
                while (work.Result == null)
                {
                    if (work.Error != null) throw new CliError($"match {id} could not be reviewed: {work.Error.Message}" + (a.Has("--verbose") ? "\n" + work.Error.StackTrace : ""));
                    Thread.Sleep(20);
                }
                review = work.Result;
                if (a.Has("--save")) { history.SaveReview(id, review); saved = true; }
            }
            var node = JsonNode.Parse(review.ToJson())!.AsObject();
            node["match"] = id; node["result"] = (string)r[3]; node["myGod"] = (string)r[4]; node["opponentGod"] = (string)r[5]; node["saved"] = saved; node["seconds"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
            var totals = new JsonObject { ["draws"] = Math.Round(review.Draws, 4), ["plays"] = Math.Round(review.Plays, 4), ["enemyDice"] = Math.Round(review.EnemyDice, 4), ["turnEnds"] = Math.Round(review.TurnEnds, 4) };
            node["luck"] = totals;
            foreach (var (m, i) in review.Moments.Select((m, i) => (m, i)))
                foreach (var (o, k) in m.Options.Select((o, k) => (o, k))) node["moments"]![i]!["options"]![k]!["text"] = o.Text(review.Me);
            all.Add((JsonNode)node);
            Tell(text, id, r, review, a.Has("--verbose"), clock.Elapsed.TotalSeconds);
        }
        return (new JsonObject { ["ok"] = true, ["matches"] = all }, text.ToString());
    }

    static string Pct(double x) => (100 * x).ToString("0", CultureInfo.InvariantCulture) + "%";
    static string Points(double x) => (100 * x).ToString("+0;-0;0", CultureInfo.InvariantCulture);
    public static string Name(string mark) => mark switch { "??" => "blunder", "?" => "mistake", "!!" => "brilliant", "!" => "great", "=" => "too close to call", _ => "" };

    static void Tell(System.Text.StringBuilder t, long id, object[] r, MatchReview v, bool whole, double seconds)
    {
        t.AppendLine($"match {id}: {r[4]} against {r[5]}, {r[3]} ({v.Moments.Count} decisions, {seconds.ToString("0.0", CultureInfo.InvariantCulture)} s)");
        int Count(string m) => v.Moments.Count(x => x.Mark == m);
        t.AppendLine($"  {Count("!!")} brilliant, {Count("!")} great, {Count("?")} mistakes, {Count("??")} blunders, {Count("=")} too close to call");
        t.AppendLine($"  luck, in points of the chance to win: cards drawn {Points(v.Draws)}, your dice and other cards {Points(v.Plays)}, the enemy's dice {Points(v.EnemyDice)}, dice as turns end {Points(v.TurnEnds)}");
        var first = v.First();
        foreach (var m in v.Moments)
        {
            if (!whole && !m.Bad && !m.Good) continue;
            t.AppendLine($"  {(first.Contains(m) ? "*" : " ")} {(m.Mulligan ? "mulligan" : "turn " + m.Turn)}{(m.Parts > 1 ? $" part {m.Part} of {m.Parts}" : "")}: {Pct(m.Yours)}, the bot's best {Pct(m.Best)}{(m.Mark == "" ? "" : $"  {m.Mark} {Name(m.Mark)}")}"
                + (m.Checked ? $" (second look: {Points(m.Gap)}, give or take {Pct(2 * m.GapError).TrimEnd('%')})" : "") + (m.Then == "" ? "" : m.Then == "missed" ? ", the enemy did not profit" : ", the enemy profited"));
            foreach (var o in m.Options.Where(o => whole || o.Yours || o == m.BestOption)) t.AppendLine($"        {Pct(o.Win),4} {(o.Yours ? "you  " : "     ")}{o.Text(v.Me)}");
            if (m.Why != "") t.AppendLine("        " + m.Why);
            foreach (var (by, luck, when) in new[] { (m.CameBy, m.CameLuck, "the enemy's turn"), (m.EndedBy, m.EndedLuck, "your turn") }) if (whole && by != "") t.AppendLine($"        luck: {by} as {when} ended {Points(luck)}");
            if (whole && (m.Drawn != "" || m.PlayLuck != 0)) t.AppendLine($"        luck: {(m.Drawn == "" ? "" : $"drew {m.Drawn} {Points(m.DrawLuck)}")}{(m.PlayLuck != 0 ? $" in the play {Points(m.PlayLuck)}" : "")}");
        }
    }
}
