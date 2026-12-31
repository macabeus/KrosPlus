// The match history file's tables, shared by the mod (which writes it) and the krosplus CLI and
// its tests (which read it). No Unity code here.

#nullable disable

namespace KrosPlus
{
    public static class HistorySchema
    {
        // The layout of the tables. Once released, a file is never rebuilt: a change to the tables
        // raises Version and adds the step that brings a file of the previous version up to it, at
        // the end of Upgrades. Then change Sql (for new files) and docs/match-history.md the same way.
        public const int Version = 5;

        // Upgrades[i] takes a file from version i + 1 to i + 2 (SQL, run in one transaction).
        public static readonly string[] Upgrades =
        {
            // 1 → 2: both players' career wins and losses. The mod fills older matches from their
            // GameStartedEvent (HistoryDb.FillRecords), as the system SQLite may lack JSON functions.
            "ALTER TABLE matches ADD COLUMN my_wins INTEGER; ALTER TABLE matches ADD COLUMN my_losses INTEGER; " +
            "ALTER TABLE matches ADD COLUMN opponent_wins INTEGER; ALTER TABLE matches ADD COLUMN opponent_losses INTEGER;",
            // 2 → 3: the card copy an event is about, out of its JSON. The match_cards view, made by
            // Sql, needs it.
            "ALTER TABLE events ADD COLUMN instance INTEGER; " +
            "UPDATE events SET instance = NULLIF(CAST(substr(data, instr(data, '\"Card\":') + 7) AS INTEGER), 0) WHERE instr(data, '\"Card\":') > 0; " +
            "UPDATE events SET instance = NULLIF(CAST(substr(data, instr(data, '\"CardInstanceId\":') + 17) AS INTEGER), 0) WHERE instance IS NULL AND instr(data, '\"CardInstanceId\":') > 0;",
            // 3 → 4: the draft a match belongs to (the tables of drafts are new, made by Sql).
            "ALTER TABLE matches ADD COLUMN draft_id INTEGER;",
            // 4 → 5: the match reviews (a new table, made by Sql).
            "",
        };

        // Keep in step with docs/match-history.md.
        public const string Sql = @"
CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT);
CREATE TABLE IF NOT EXISTS matches(
  id INTEGER PRIMARY KEY,
  started_at TEXT NOT NULL,            -- UTC, ISO 8601
  ended_at TEXT,
  duration_s REAL,
  game_type TEXT,                      -- RandomRanked, VersusIa, Friendly, Draft...
  my_index INTEGER,                    -- player index of the recorded player in the messages
  my_god TEXT, opponent_god TEXT,
  opponent_name TEXT,                  -- nickname#tag; stays on this computer
  opponent_is_ai INTEGER,
  my_level INTEGER, opponent_level INTEGER,
  first_player TEXT,                   -- me / opponent
  result TEXT,                         -- win / lose / draw / cancelled; NULL when the match did not finish
  end_reason TEXT,
  turns INTEGER,                       -- the last turn number reached
  rank_level_before INTEGER, rank_level_after INTEGER,
  rank_xp_before INTEGER, rank_xp_after INTEGER,
  ladder_before INTEGER, ladder_after INTEGER,
  deck_name TEXT, deck_cards TEXT,     -- JSON [{""id"":..,""name"":..,""count"":..}]
  deck_id TEXT,                        -- the deck's id in the game (a GUID)
  board TEXT,
  watched INTEGER DEFAULT 0,           -- 1: a match you watched as a spectator
  rejoined INTEGER DEFAULT 0,          -- 1: the recording started or resumed after a reconnection
  replayable INTEGER DEFAULT 0,
  client_version TEXT,
  krosplus_version TEXT,
  my_wins INTEGER, my_losses INTEGER,  -- career wins and losses when the match started
  opponent_wins INTEGER, opponent_losses INTEGER,
  draft_id INTEGER                     -- the draft (drafts.id) the match was played in
);
CREATE TABLE IF NOT EXISTS drafts(     -- one row per draft whose card choices were seen
  id INTEGER PRIMARY KEY,
  started_at TEXT NOT NULL,            -- UTC, ISO 8601: the first cards offered
  god TEXT,                            -- the god drafted
  gods_refused TEXT);                  -- the gods turned down before it, comma separated; NULL: not seen
CREATE TABLE IF NOT EXISTS draft_cards( -- the cards offered at each pick
  draft_id INTEGER NOT NULL,
  pick INTEGER NOT NULL,               -- 1 to 15: eight cards offered, three taken
  slot INTEGER NOT NULL,               -- the card's place in the offer, from 0
  card_id INTEGER NOT NULL,            -- cards.id
  picked INTEGER NOT NULL DEFAULT 0,   -- 1: taken. A pick with only taken cards: its offer was not seen
  PRIMARY KEY(draft_id, pick, slot));
CREATE TABLE IF NOT EXISTS messages(
  match_id INTEGER NOT NULL, seq INTEGER NOT NULL,
  t_ms INTEGER NOT NULL,               -- since the match started
  turn INTEGER, type TEXT NOT NULL,    -- protobuf message class, e.g. Ankama.OMG.Games.GamesPlayingPublicProtocol.StartOfTurnEvent
  dir TEXT NOT NULL DEFAULT 'server',  -- server: received; client: sent by the game (the mulligan choice)
  data BLOB NOT NULL,                  -- the message, protobuf encoded
  json TEXT,                           -- the same message as JSON (protocol field names, camelCase)
  PRIMARY KEY(match_id, seq));
CREATE TABLE IF NOT EXISTS events(
  match_id INTEGER NOT NULL, seq INTEGER NOT NULL,
  t_ms INTEGER NOT NULL, turn INTEGER,
  side TEXT,                           -- me / opponent: whose turn it was
  type TEXT NOT NULL,                  -- CardMoved, CardPlayed, Damage, FightObjectMoved...
  actor TEXT,                          -- me / opponent: the concerned fighter, when the event has one
  card_id INTEGER, card_name TEXT,
  instance INTEGER,                    -- the copy of the card: the same number all match
  from_loc TEXT, to_loc TEXT,          -- CardMoved only, seen from the recorded player: OwnHand, OpponentPile, Playground...
  parent_type TEXT,
  data TEXT,                           -- JSON of every field of the event
  PRIMARY KEY(match_id, seq));
CREATE TABLE IF NOT EXISTS reviews(    -- the match review: each of your decisions against the bot's best ideas
  match_id INTEGER PRIMARY KEY,
  engine INTEGER NOT NULL,             -- the version of the review that made it; one from an older version is made again
  made_at TEXT NOT NULL,               -- UTC, ISO 8601
  data TEXT NOT NULL);                 -- JSON, see docs/match-history.md
CREATE TABLE IF NOT EXISTS cards(     -- every card of the game, written at each start
  id INTEGER PRIMARY KEY,              -- trading card id, as messages and events give it
  data_id INTEGER,                     -- the card's rules: printings of one card (foil...) share it
  name TEXT, text TEXT,                -- in the game's language, text without markup
  type TEXT,                           -- Summon, Spell, Aoe, Dofus...
  cost INTEGER, attack INTEGER, life INTEGER, mp INTEGER,
  rarity TEXT,                         -- common, uncommon, rare, krosmic, infinite
  god TEXT,                            -- NULL for a neutral card
  families TEXT,                       -- a summon's families, comma separated
  token INTEGER, collectible INTEGER);
CREATE TABLE IF NOT EXISTS gods(id INTEGER PRIMARY KEY, name TEXT);   -- godId in messages
CREATE TABLE IF NOT EXISTS account(
  type TEXT PRIMARY KEY,               -- PlayerAccountLoadedEvent, ListCollectionCardsEvent, PlayerGodStatisticsLoadedEvent
  received_at TEXT NOT NULL,           -- UTC, ISO 8601: the last login
  json TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS events_card ON events(card_id);
CREATE INDEX IF NOT EXISTS matches_started ON matches(started_at);
DROP VIEW IF EXISTS match_cards;
CREATE VIEW match_cards AS       -- one row per card, player and match: start here for questions about cards
-- match_id; side: me / opponent, whose card; data_id, card_name: as in cards
-- deck_copies: copies in the deck; NULL for the opponent (never sent) and for cards made during the match
-- seen: copies of that player's deck the match showed; 0 for a card made during the match
-- played: times that player played it; first_played_turn: NULL when never played
WITH RECURSIVE
  -- matches.deck_cards taken apart without SQLite's JSON functions, which the system's may lack
  deck(match_id, rest) AS (
    SELECT id, substr(deck_cards, instr(deck_cards, '{""id"":') + 6) FROM matches WHERE instr(deck_cards, '{""id"":') > 0
    UNION ALL SELECT match_id, substr(rest, instr(rest, '{""id"":') + 6) FROM deck WHERE instr(rest, '{""id"":') > 0),
  -- a card copy whose first move is out of a pile or a hand was in that deck; one made during
  -- the match first comes from nowhere or from the board
  first_move AS (SELECT match_id, instance, from_loc, MIN(seq) FROM events WHERE type = 'CardMoved' GROUP BY match_id, instance),
  first_shown AS (SELECT match_id, instance, card_id, MIN(seq) FROM events WHERE type = 'CardMoved' AND card_id IS NOT NULL GROUP BY match_id, instance),
  parts(match_id, side, card_id, deck_copies, seen, played, turn) AS (
    SELECT match_id, 'me', CAST(rest AS INTEGER), CAST(substr(rest, instr(rest, '""count"":') + 8) AS INTEGER), 0, 0, NULL FROM deck
    UNION ALL
    SELECT m.match_id, CASE WHEN m.from_loc LIKE 'Own%' THEN 'me' ELSE 'opponent' END, s.card_id, NULL, 1, 0, NULL
    FROM first_move m JOIN first_shown s ON s.match_id = m.match_id AND s.instance = m.instance
    WHERE m.from_loc IN ('OwnPile', 'OwnHand', 'OpponentPile', 'OpponentHand')
    UNION ALL
    SELECT match_id, actor, card_id, NULL, 0, 1, turn FROM events WHERE type = 'CardPlayed' AND card_id IS NOT NULL AND actor IS NOT NULL)
SELECT p.match_id, p.side, c.data_id, c.name AS card_name, SUM(p.deck_copies) AS deck_copies, SUM(p.seen) AS seen, SUM(p.played) AS played, MIN(p.turn) AS first_played_turn
FROM parts p JOIN cards c ON c.id = p.card_id GROUP BY p.match_id, p.side, c.data_id;
";

        public const string About =
            "KrosPlus match history. One row in matches per match; messages holds the server messages " +
            "(and the player's mulligan choice, dir = client) " +
            "as protobuf (replayed by KrosPlus) and as JSON (json); events holds every game event the client executed, " +
            "decoded (data is JSON), with turn and side. match_cards (a view) sums up the cards of each match: per player, the copies " +
            "seen of the deck, times played and first turn played; join it to matches on match_id for questions about cards. drafts and draft_cards hold the cards offered and taken " +
            "at each pick of a draft (matches.draft_id). reviews holds the match reviews: marked mistakes and good plays, with chances to win. cards holds every card of the game; gods maps god ids. account keeps " +
            "the last login's account, collection and god statistics messages as JSON. " +
            "See docs/match-history.md in the KrosPlus repository.";

        // Makes the file ready to write: creates the tables of a new file, upgrades one written by an
        // older KrosPlus. A file written by a newer KrosPlus is left as it is (SqliteException).
        public static void Prepare(Sqlite db)
        {
            db.Exec("CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT);");
            int found = int.TryParse(db.Scalar("SELECT value FROM meta WHERE key = 'schema_version'") as string, out var v) ? v : Version;
            if (found > Version)
                throw new SqliteException("the match history was written by a newer KrosPlus (layout " + found + ", this one knows " + Version + "): update KrosPlus");
            db.Exec("BEGIN");
            try
            {
                for (int from = found; from < Version; from++) db.Exec(Upgrades[from - 1]);
                db.Exec(Sql);
                db.Run("INSERT OR REPLACE INTO meta(key, value) VALUES ('schema_version', ?), ('about', ?)", Version.ToString(), About);
                db.Exec("COMMIT");
            }
            catch
            {
                try { db.Exec("ROLLBACK"); } catch { }
                throw;
            }
        }
    }
}
