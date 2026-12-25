using KrosPlus.Cli;
using Xunit;

// The SQLite binding (shared with the mod) and the CLI's reading of the match history file.
public class HistoryTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "krosplus-history-" + Guid.NewGuid().ToString("N"));
    string Db => Path.Combine(dir, "matches.db");

    public HistoryTests() => Directory.CreateDirectory(dir);
    public void Dispose() { try { Directory.Delete(dir, true); } catch { } }

    void Seed()
    {
        using var db = new KrosPlus.Sqlite(Db);
        db.Exec(KrosPlus.HistorySchema.Sql);
        db.Run("INSERT INTO matches(id, started_at, game_type, my_god, opponent_god, result, turns, duration_s, replayable) VALUES (?,?,?,?,?,?,?,?,?)",
               1L, "2026-12-20T10:00:00Z", "VersusIa", "Ecaflip", "Iop", "win", 9, 612.4, 1);
        db.Run("INSERT INTO matches(id, started_at, game_type, my_god, opponent_god, result, turns, duration_s, replayable) VALUES (?,?,?,?,?,?,?,?,?)",
               2L, "2026-12-21T10:00:00Z", "RandomRanked", "Ecaflip", "Sram", "lose", 7, 480.0, 1);
        db.Run("INSERT INTO messages(match_id, seq, t_ms, turn, type, data) VALUES (?,?,?,?,?,?)", 2L, 0, 0L, 0, "X", new byte[] { 1, 2, 3, 0, 255 });
        db.Run("INSERT INTO events(match_id, seq, t_ms, turn, side, type, card_id, card_name, data) VALUES (?,?,?,?,?,?,?,?,?)",
               2L, 0, 10L, 1, "me", "CardPlayed", 414L, "Ecaflip Die", "{\"x\":\"é\"}");
    }

    [Fact]
    public void Values_round_trip()
    {
        Seed();
        using var db = new KrosPlus.Sqlite(Db, readOnly: true);
        var blob = (byte[])db.Scalar("SELECT data FROM messages WHERE match_id = 2")!;
        Assert.Equal(new byte[] { 1, 2, 3, 0, 255 }, blob);
        Assert.Equal("{\"x\":\"é\"}", db.Scalar("SELECT data FROM events"));
        Assert.Equal(612.4, (double)db.Scalar("SELECT duration_s FROM matches WHERE id = 1")!, 3);
        Assert.Null(db.Scalar("SELECT ended_at FROM matches WHERE id = 1"));
        Assert.Equal(2L, db.Scalar("SELECT COUNT(*) FROM matches"));
    }

    // The game writes in WAL mode. A reader that comes before any writer (the history table just
    // after the game starts, or the CLI with the game closed) finds no -shm/-wal files.
    [Fact]
    public void Wal_file_without_side_files_can_be_read()
    {
        Seed();
        using (var db = new KrosPlus.Sqlite(Db)) db.Exec("PRAGMA journal_mode=WAL");
        foreach (var f in new[] { Db + "-shm", Db + "-wal" }) File.Delete(f);
        using var reader = new KrosPlus.Sqlite(Db, readOnly: true);
        Assert.Equal(2L, reader.Scalar("SELECT COUNT(*) FROM matches"));
        Assert.Throws<KrosPlus.SqliteException>(() => reader.Exec("DELETE FROM matches"));
    }

    [Fact]
    public void Recent_lists_newest_first()
    {
        Seed();
        var h = new HistoryFile(Db);
        var (cols, rows) = h.Recent(10);
        Assert.Equal(2, rows.Count);
        Assert.Equal(2L, rows[0][Array.IndexOf(cols, "id")]);
        Assert.Contains("lose", HistoryFile.Line(cols, rows[0]));
        Assert.Equal(2, HistoryFile.ToJson(cols, rows)["count"]!.GetValue<int>());
    }

    [Fact]
    public void Query_is_read_only()
    {
        Seed();
        var h = new HistoryFile(Db);
        var (cols, rows) = h.Query("SELECT result, COUNT(*) AS n FROM matches GROUP BY result ORDER BY result");
        Assert.Equal(new[] { "result", "n" }, cols);
        Assert.Equal("lose", rows[0][0]);
        Assert.ThrowsAny<Exception>(() => h.Query("DELETE FROM matches"));
        Assert.Equal(2L, new HistoryFile(Db).Count());
    }

    [Fact]
    public void Missing_file_is_a_clear_error()
    {
        var h = new HistoryFile(Path.Combine(dir, "none.db"));
        Assert.False(h.Exists);
        Assert.Empty(h.Recent(5).Rows);
        Assert.Throws<CliError>(() => h.Query("SELECT 1"));
    }

    [Fact]
    public void Bad_sql_reports_the_statement()
    {
        Seed();
        var e = Assert.Throws<KrosPlus.SqliteException>(() => new HistoryFile(Db).Query("SELEC nope"));
        Assert.Contains("SELEC", e.Message);
    }

    [Fact]
    public void Prepare_makes_a_new_file_at_the_current_layout()
    {
        using var db = new KrosPlus.Sqlite(Db);
        KrosPlus.HistorySchema.Prepare(db);
        KrosPlus.HistorySchema.Prepare(db);     // again at every start: changes nothing
        Assert.Equal(KrosPlus.HistorySchema.Version.ToString(), db.Scalar("SELECT value FROM meta WHERE key = 'schema_version'"));
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM matches"));
        // One upgrade step per version after the first.
        Assert.Equal(KrosPlus.HistorySchema.Version - 1, KrosPlus.HistorySchema.Upgrades.Length);
    }

    [Fact]
    public void Prepare_upgrades_a_layout_1_file()
    {
        Seed();
        using var db = new KrosPlus.Sqlite(Db);
        // A file of the first release: matches without the wins and losses columns.
        foreach (var c in new[] { "my_wins", "my_losses", "opponent_wins", "opponent_losses" })
            db.Exec($"ALTER TABLE matches DROP COLUMN {c}");
        db.Run("INSERT OR REPLACE INTO meta(key, value) VALUES ('schema_version', '1')");
        KrosPlus.HistorySchema.Prepare(db);
        Assert.Equal("2", db.Scalar("SELECT value FROM meta WHERE key = 'schema_version'"));
        Assert.Equal(2L, db.Scalar("SELECT COUNT(*) FROM matches WHERE opponent_wins IS NULL AND my_losses IS NULL"));
    }

    [Fact]
    public void Prepare_leaves_a_file_from_a_newer_krosplus_alone()
    {
        Seed();
        using var db = new KrosPlus.Sqlite(Db);
        db.Run("INSERT OR REPLACE INTO meta(key, value) VALUES ('schema_version', ?)", (KrosPlus.HistorySchema.Version + 1).ToString());
        var e = Assert.Throws<KrosPlus.SqliteException>(() => KrosPlus.HistorySchema.Prepare(db));
        Assert.Contains("newer KrosPlus", e.Message);
        Assert.Equal((KrosPlus.HistorySchema.Version + 1).ToString(), db.Scalar("SELECT value FROM meta WHERE key = 'schema_version'"));
        Assert.Equal(2L, db.Scalar("SELECT COUNT(*) FROM matches"));
    }

    // mod/prebuilt/KrosPlus.dll is what the installer puts in the game: it must be the build of
    // this version (mod/build.sh stamps it with the installer's <Version>).
    [Fact]
    public void Bundled_mod_has_the_installer_version()
    {
        var path = Path.Combine(dir, "KrosPlus.dll");
        using (var res = typeof(HistoryFile).Assembly.GetManifestResourceStream("KrosPlus.dll")!)
        using (var f = File.Create(path)) res.CopyTo(f);
        var mod = System.Reflection.AssemblyName.GetAssemblyName(path).Version!;
        var cli = typeof(HistoryFile).Assembly.GetName().Version!;
        Assert.Equal(new Version(cli.Major, cli.Minor, cli.Build), new Version(mod.Major, mod.Minor, mod.Build));
    }
}
