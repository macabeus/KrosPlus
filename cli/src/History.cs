using System.Globalization;
using System.Text.Json.Nodes;

namespace KrosPlus.Cli;

// Reads the match history the mod writes (mod/src/History.cs). Read-only: the game owns the file.
public sealed class HistoryFile
{
    public string Path { get; }

    public HistoryFile(string? path = null) { Path = path ?? System.IO.Path.Combine(Paths.Home, "matches.db"); }

    public bool Exists => File.Exists(Path);

    KrosPlus.Sqlite Open() => Exists ? new KrosPlus.Sqlite(Path, readOnly: true)
                                     : throw new CliError($"No match history yet ({Path}). Play a match with the history feature on.");

    public long Count() { using var db = Open(); return Convert.ToInt64(db.Scalar("SELECT COUNT(*) FROM matches")); }

    public (string[] Columns, List<object[]> Rows) Recent(int limit)
    {
        if (!Exists) return (Array.Empty<string>(), new List<object[]>());
        using var db = Open();
        var rows = db.Query(@"SELECT id, started_at, game_type, my_god, opponent_god, result, turns, CAST(duration_s AS INTEGER) AS seconds,
                                     rank_level_before, rank_level_after, replayable
                              FROM matches ORDER BY started_at DESC, id DESC LIMIT ?", out var cols, limit);
        return (cols, rows);
    }

    public (string[] Columns, List<object[]> Rows) Query(string sql)
    {
        using var db = Open();
        db.Exec("PRAGMA query_only = 1");
        var rows = db.Query(sql, out var cols);
        return (cols, rows);
    }

    /// <summary>The messages of a match, as the match review and `sim check` read them.</summary>
    public IEnumerable<(int Seq, int Turn, string Type, string Json)> Messages(long match) =>
        Query($"SELECT seq, COALESCE(turn, 0), type, json FROM messages WHERE match_id = {match} AND json IS NOT NULL ORDER BY seq").Rows
            .Select(r => (Convert.ToInt32(r[0]), Convert.ToInt32(r[1]), (string)r[2], (string)r[3]));

    /// <summary>The decks that the opponent of a match may have: the built-in ones and those met in other matches.</summary>
    public List<KrosPlus.Sim.Deck> MetDecks(long match)
    {
        using var db = Open();
        return KrosPlus.Sim.Review.MetDecks.Book(db.Query(KrosPlus.Sim.Review.MetDecks.Sql, match, match)
            .Select(x => (Convert.ToInt64(x[0]), (string)x[1], Convert.ToInt32(x[2] ?? 0L), Convert.ToInt32(x[3]))).ToList());
    }

    /// <summary>The saved review of a match; null when there is none from this version of the review.</summary>
    public KrosPlus.Sim.Review.MatchReview? Review(long match)
    {
        using var db = Open();
        if (Convert.ToInt64(db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'reviews'")) == 0) return null;
        return db.Scalar("SELECT data FROM reviews WHERE match_id = ? AND engine = ?", match, KrosPlus.Sim.Review.MatchReview.Engine) is string data ? KrosPlus.Sim.Review.MatchReview.FromJson(data) : null;
    }

    /// <summary>The only thing the command line writes into the file. The mod brings the file to a new layout, not this.</summary>
    public void SaveReview(long match, KrosPlus.Sim.Review.MatchReview review)
    {
        using var db = new KrosPlus.Sqlite(Path);
        db.Exec("PRAGMA busy_timeout = 5000");
        if (db.Scalar("SELECT value FROM meta WHERE key = 'schema_version'") as string != KrosPlus.HistorySchema.Version.ToString())
            throw new CliError("the match history has another table layout: install this KrosPlus and start the game once, then save the review");
        db.Run("INSERT OR REPLACE INTO reviews(match_id, engine, made_at, data) VALUES (?,?,?,?)", match, KrosPlus.Sim.Review.MatchReview.Engine, DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), review.ToJson());
    }

    public static string Line(string[] cols, object[] r)
    {
        string V(string c) => Cell(r[Array.IndexOf(cols, c)]);
        var rank = V("rank_level_before") == "" ? "" : $"  level {V("rank_level_before")} -> {V("rank_level_after")}";
        return $"{V("id")}  {V("started_at")}  {V("game_type"),-14} {V("my_god"),-8} vs {V("opponent_god"),-8} {(V("result") == "" ? "unfinished" : V("result")),-10} turn {V("turns"),-3} {V("seconds")}s{rank}";
    }

    public static string Cell(object? v) => v switch
    {
        null => "",
        byte[] b => $"<{b.Length} bytes>",
        double d => d.ToString(CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    public static JsonObject ToJson(string[] cols, List<object[]> rows)
    {
        var arr = new JsonArray();
        foreach (var r in rows)
        {
            var o = new JsonObject();
            for (int i = 0; i < cols.Length; i++)
                o[cols[i]] = r[i] switch
                {
                    null => null,
                    long l => (JsonNode?)JsonValue.Create(l),
                    double d => (JsonNode?)JsonValue.Create(d),
                    byte[] b => (JsonNode?)JsonValue.Create(Convert.ToBase64String(b)),
                    var x => (JsonNode?)JsonValue.Create(Convert.ToString(x, CultureInfo.InvariantCulture)),
                };
            arr.Add((JsonNode)o);
        }
        return new JsonObject { ["count"] = rows.Count, ["rows"] = arr };
    }
}
