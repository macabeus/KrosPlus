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
        // A file of the first release: without the match_cards view, the drafts, the card copies of
        // events, and the wins and losses columns.
        db.Exec("DROP VIEW match_cards; DROP TABLE drafts; DROP TABLE draft_cards; ALTER TABLE events DROP COLUMN instance");
        db.Run("UPDATE events SET data = ?", "{\"Card\":27,\"TradingCard\":414}");
        db.Run("INSERT INTO events(match_id, seq, t_ms, type, data) VALUES (2, 1, 20, 'NewSummon', ?), (2, 2, 30, 'TurnEnded', '{}')", "{\"CardInstanceId\":31}");
        foreach (var c in new[] { "my_wins", "my_losses", "opponent_wins", "opponent_losses", "draft_id" })
            db.Exec($"ALTER TABLE matches DROP COLUMN {c}");
        db.Run("INSERT OR REPLACE INTO meta(key, value) VALUES ('schema_version', '1')");
        KrosPlus.HistorySchema.Prepare(db);
        Assert.Equal(KrosPlus.HistorySchema.Version.ToString(), db.Scalar("SELECT value FROM meta WHERE key = 'schema_version'"));
        Assert.Equal(new object?[] { 27L, 31L, null }, db.Query("SELECT instance FROM events ORDER BY seq").Select(r => r[0]).ToArray());
        Assert.Equal(0L, db.Scalar("SELECT COUNT(*) FROM match_cards WHERE seen > 0"));
        Assert.Equal(2L, db.Scalar("SELECT COUNT(*) FROM matches WHERE opponent_wins IS NULL AND my_losses IS NULL"));
    }

    [Fact]
    public void A_layout_4_file_gets_the_table_for_reviews()
    {
        Seed();
        var review = new KrosPlus.Sim.Review.MatchReview { Me = 1, EnemyDice = 0.02 };
        var h = new HistoryFile(Db);
        using (var db = new KrosPlus.Sqlite(Db))
        {
            db.Exec("DROP TABLE reviews");
            db.Run("INSERT OR REPLACE INTO meta(key, value) VALUES ('schema_version', '4')");
        }
        Assert.Null(h.Review(2));
        Assert.Throws<CliError>(() => h.SaveReview(2, review));
        using (var db = new KrosPlus.Sqlite(Db)) KrosPlus.HistorySchema.Prepare(db);
        Assert.Null(h.Review(2));
        h.SaveReview(2, review);
        h.SaveReview(2, review);                        // again: replaced
        Assert.Equal(review.ToJson(), h.Review(2)!.ToJson());
        using (var db = new KrosPlus.Sqlite(Db)) db.Run("UPDATE reviews SET engine = engine + 1");
        Assert.Null(h.Review(2));                       // of another engine: to be done again
        using (var db = new KrosPlus.Sqlite(Db)) Assert.Equal(2L, db.Scalar("SELECT COUNT(*) FROM matches"));
    }

    [Fact]
    public void Match_cards_tells_deck_cards_from_made_ones()
    {
        Seed();
        using var db = new KrosPlus.Sqlite(Db);
        db.Exec("INSERT INTO cards(id, data_id, name) VALUES (1, 100, 'Mine'), (2, 100, 'Mine'), (3, 300, 'Theirs'), (4, 400, 'Curse'), (5, 500, 'Not drawn')");
        db.Run("UPDATE matches SET deck_cards = ? WHERE id = 1", "[{\"id\":1,\"name\":\"Mine\",\"count\":2},{\"id\":2,\"name\":\"Mine\",\"count\":1},{\"id\":5,\"name\":\"Not drawn\",\"count\":3}]");
        int seq = 0;
        void Move(int copy, int? card, string from, string to) =>
            db.Run("INSERT INTO events(match_id, seq, t_ms, type, instance, card_id, from_loc, to_loc) VALUES (1,?,0,'CardMoved',?,?,?,?)", seq++, copy, card, from, to);
        void Play(int copy, int card, string who, int turn) =>
            db.Run("INSERT INTO events(match_id, seq, t_ms, turn, type, actor, instance, card_id) VALUES (1,?,0,?,'CardPlayed',?,?,?)", seq++, turn, who, copy, card);
        Move(10, 2, "OwnPile", "OwnHand");                                                               // a foil: the same card
        Move(50, null, "OpponentPile", "OpponentHand"); Move(50, 3, "OpponentHand", "Playground"); Play(50, 3, "opponent", 4);
        Move(51, null, "OpponentPile", "OpponentHand");                                                  // never shown
        Move(99, null, "Nowhere", "OpponentHand"); Move(99, 4, "OpponentHand", "Nowhere"); Play(99, 4, "opponent", 6);
        Move(52, 3, "OpponentPile", "OwnHand"); Play(52, 3, "me", 7);                                    // taken from them
        var rows = db.Query("SELECT side, card_name, deck_copies, seen, played, first_played_turn FROM match_cards WHERE match_id = 1 ORDER BY side, data_id")
            .Select(r => string.Join(" ", r.Select(v => v ?? "-"))).ToArray();
        Assert.Equal(new[] { "me Mine 3 1 0 -", "me Theirs - 0 1 7", "me Not drawn 3 0 0 -", "opponent Theirs - 2 1 4", "opponent Curse - 0 1 6" }, rows);
    }

    static uint[] Offer(int pick) => Enumerable.Range(0, 8).Select(i => (uint)(pick * 10 + i)).ToArray();
    static string Picks(KrosPlus.Sqlite db, long draft) => string.Join(" | ", db.Query("SELECT pick, card_id, picked FROM draft_cards WHERE draft_id = ? ORDER BY pick, slot", draft)
        .GroupBy(r => (long)r[0]!).Select(g => g.Key + ": " + string.Join(" ", g.Select(r => r[1] + ((long)r[2]! == 1 ? "*" : "")))));

    [Fact]
    public void Draft_choices_are_saved_once_and_survive_a_restart()
    {
        using var db = new KrosPlus.Sqlite(Db);
        KrosPlus.HistorySchema.Prepare(db);
        long Save(long id, uint[] deck, uint[] offered, string god = "Cra") => KrosPlus.DraftHistory.Save(db, id, "2026-12-26T10:00:00Z", god, "Iop", deck, offered);
        var none = Array.Empty<uint>();
        Assert.Equal(0, Save(1, none, none));                                  // choosing the god
        Assert.Equal(2, Save(2, none, Offer(1)));
        Assert.Equal(2, Save(3, none, Offer(1)));                              // the same state again
        Assert.Equal(2, Save(4, new uint[] { 17, 10, 13 }, Offer(2)));          // in the order clicked
        Assert.Equal(2, Save(5, new uint[] { 17, 10, 13 }, Offer(2)));
        Assert.Equal("1: 10* 11 12 13* 14 15 16 17* | 2: 20 21 22 23 24 25 26 27", Picks(db, 2));
        // Pick 2 answered and pick 3 offered and answered while KrosPlus was not looking.
        Assert.Equal(2, Save(6, new uint[] { 17, 10, 13, 20, 21, 22, 90, 91, 92 }, Offer(4)));
        Assert.Equal("1: 10* 11 12 13* 14 15 16 17* | 2: 20* 21* 22* 23 24 25 26 27 | 3: 90* 91* 92* | 4: 40 41 42 43 44 45 46 47", Picks(db, 2));
        // Another draft of the same god, then of another one.
        Assert.Equal(7, Save(7, none, Offer(5)));
        Assert.Equal(8, Save(8, none, Offer(5), "Iop"));
        Assert.Equal(3L, db.Scalar("SELECT COUNT(*) FROM drafts"));
    }

    [Fact]
    public void Draft_offer_can_hold_two_copies_of_a_card()
    {
        using var db = new KrosPlus.Sqlite(Db);
        KrosPlus.HistorySchema.Prepare(db);
        KrosPlus.DraftHistory.Save(db, 1, "x", "Cra", null, Array.Empty<uint>(), new uint[] { 5, 6, 5, 7 });
        KrosPlus.DraftHistory.Save(db, 2, "x", "Cra", null, new uint[] { 5, 7, 5 }, Array.Empty<uint>());
        Assert.Equal("1: 5* 6 5* 7*", Picks(db, 1));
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
