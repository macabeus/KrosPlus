# Match history

With the **Match history** feature on (it is by default), KrosPlus saves every match you play or
watch in a SQLite file on your computer:

| System | File |
|---|---|
| macOS | `~/Library/Application Support/KrosPlus/matches.db` |
| Windows | `%APPDATA%\KrosPlus\matches.db` |

The file stays on your computer: KrosPlus sends it nowhere. It holds your opponents' nicknames,
because the game shows them; keep that in mind before you share it.

The game uses it for **replays** (the round-arrow button in the main menu's top bar), where the bin
beside a match deletes it (its rows in `matches`, `messages` and `events`). You, or a
coding agent, can use it to study your matches:

```sh
krosplus history                 # the last 20 matches
krosplus query "SELECT my_god, result, COUNT(*) FROM matches GROUP BY 1, 2"
krosplus query --json "..."      # rows as JSON
sqlite3 ~/Library/Application\ Support/KrosPlus/matches.db   # any SQLite tool works too
```

`krosplus query` opens the file read-only. The game writes to it while it runs, a few rows at a
time; reading at the same time is fine.

## For a coding agent

Give your agent this page, or tell it to start from the file itself: `SELECT value FROM meta WHERE key =
'about'` describes the tables, and `SELECT sql FROM sqlite_master` shows them with a comment on most columns.

- Questions about **cards** ("which cards do the opponents play most when I lose?"): `match_cards`, joined to
  `matches` on `match_id`. It already tells deck cards from cards made during the match.
- Questions about **matches** (win rate, gods, rank, length): `matches`.
- Questions about **drafts** (what was offered, what you took): `draft_cards`.
- What happened **turn by turn**: `events`. Anything else: `messages`.
- Keep to `result IN ('win', 'lose')` for win rates, and leave out `watched = 1` and, for your ladder results,
  `opponent_is_ai = 1`.
- Group cards by `data_id`, not by name: the versions of an Infinite card have the same name.
- The opponent's cards are only the ones the match showed (about 17 of 45 in a ranked match), so "not seen"
  does not mean "not in the deck", and long matches show more.

## Tables

### `match_cards`: the cards of each match

A view: worked out from `matches` and `events` when you read it. One row per card, player and match.

| Column | |
|---|---|
| `match_id` | The match |
| `side` | Whose card: `me` or `opponent` |
| `data_id`, `card_name` | The card, as in `cards` (its printings count together) |
| `deck_copies` | Copies in the deck. NULL for the opponent, whose deck the game never sends, for a card made during the match, and when the deck was not saved |
| `seen` | Copies of that player's deck that the match showed (for you, the ones that left your pile or hand). 0 for a card made during the match (Curses, Black Bow Meows...) |
| `played` | Times that player played it |
| `first_played_turn` | NULL when it was not played |

```sql
-- The cards the opponents played in most of the matches you lost, and your win rate against each
SELECT mc.card_name, SUM(m.result = 'lose') AS lost, COUNT(*) AS matches, ROUND(AVG(m.result = 'win') * 100) AS win_pct
FROM match_cards mc JOIN matches m ON m.id = mc.match_id
WHERE mc.side = 'opponent' AND mc.seen > 0 AND mc.played > 0 AND m.result IN ('win', 'lose') AND m.opponent_is_ai = 0
GROUP BY mc.data_id ORDER BY lost DESC LIMIT 20;

-- The cards seen of one opponent's deck, over all your matches against them
SELECT mc.card_name, MAX(mc.seen) AS copies, COUNT(*) AS matches, MAX(m.started_at) AS last_seen
FROM match_cards mc JOIN matches m ON m.id = mc.match_id
WHERE mc.side = 'opponent' AND mc.seen > 0 AND m.opponent_name = 'nickname#tag'
GROUP BY mc.data_id ORDER BY matches DESC;
```

### `matches`: one row per match

| Column | |
|---|---|
| `id` | Match id (the start time, in Unix milliseconds) |
| `started_at`, `ended_at` | UTC, ISO 8601 |
| `duration_s` | Seconds from the start to the end of the match |
| `game_type` | `RandomRanked`, `RandomUnranked`, `VersusIa` (Training), `Offline` (against KrosPlus' own bot), `Friendly`, `Draft`, `DungeonRoom`, the hidden-AI variants... |
| `my_index` | Your player index in the messages and events |
| `my_god`, `opponent_god` | `Ecaflip`, `Iop`, `Sram`... |
| `opponent_name` | `nickname#tag` |
| `opponent_is_ai` | 1 against the AI: Training, god unlocks, tutorials, and the ranked or casual matches the server gives a hidden AI |
| `my_level`, `opponent_level` | Account levels shown at the start |
| `my_wins`, `my_losses`, `opponent_wins`, `opponent_losses` | Career wins and losses when the match started, as the server sends them to both players (older matches are filled from their `GameStartedEvent`) |
| `first_player` | `me` or `opponent` |
| `result` | `win`, `lose`, `draw`, `cancelled`; NULL when the match did not finish (the game closed) |
| `end_reason` | The server's reason: `DofusDestroyed`, `NoMoreCard`, `PlayerResign`, `PlayerDisconnected` |
| `turns` | The last turn number reached |
| `rank_level_before`, `rank_level_after`, `rank_xp_before`, `rank_xp_after`, `ladder_before`, `ladder_after` | Ranked matches: the rank update the server sends after the match |
| `deck_name`, `deck_cards` | The deck you chose, as JSON `[{"id":..,"name":..,"count":..}]` (not for watched matches). In a draft, the deck you drafted, named `Draft` |
| `deck_id` | That deck's id in the game (a GUID): stays the same when you edit the deck |
| `board` | The board's background |
| `watched` | 1 for a match you watched as a spectator |
| `rejoined` | 1 when the recording started or resumed after a reconnection: some messages are missing, so it cannot be replayed |
| `replayable` | 1 when it can be replayed |
| `draft_id` | A draft match: the draft it was played in (`drafts.id`) |
| `client_version`, `krosplus_version` | |

### `events`: what happened, decoded

One row per game event the client executed, in order. These are the same events the game animates:
cards moving, cards played, damage, minions moving, action points, turn starts...

| Column | |
|---|---|
| `match_id`, `seq` | The match, and the event's order in it |
| `t_ms` | Milliseconds since the start |
| `turn` | Turn number, as the game shows it: each player has a turn 1, a turn 2... (`side` tells whose) |
| `side` | Whose turn it was: `me` or `opponent` |
| `type` | The event, without the `Event` suffix: `CardMoved`, `CardPlayed`, `CardToBePlayed`, `Damage`, `FightObjectMoved`, `NewSummon`, `TurnStarted`, `ActionPointsUsed`, `DofusRevealed`... |
| `actor` | `me` or `opponent`: the player the event concerns, when it has one |
| `card_id`, `card_name` | The card the event is about, when it names one |
| `instance` | Which copy of the card: the same number all match, so it follows one copy from the pile to the board |
| `from_loc`, `to_loc` | `CardMoved` only, from your side: `OwnPile`, `OwnHand`, `OwnGraveyard`, `OpponentPile`, `OpponentHand`, `OpponentGraveyard`, `Playground`, `Nowhere`... |
| `parent_type` | The event this one happened inside, if any (a `CardMoved` inside a `CardFusion`...) |
| `data` | JSON with every field of the event; card ids also come with their names (`TradingCardName`...) |

You only see what your client saw: the cards the opponent draws are hidden (`card_id` NULL for an
opponent draw) until they are played or revealed.

### `reviews`: how good your plays were

One row per match reviewed in a replay (or with `krosplus sim review --save`): `match_id`, `engine` (the version of the
review; another version is done again), `made_at` and `data`, JSON with a list of `moments`, one per decision of yours:
`turn`, `mark` (`?`, `??`, `!`, `!!`, `=` too close to call, or none), `best` and `yours` (chances to win, 0 to 1), `why`, the
`options` and the luck. `krosplus sim review <match id> --json` prints it with the plays in words. Deleting a match deletes its review.

### `drafts` and `draft_cards`: the cards offered and taken

One row in `drafts` per draft: `id`, `started_at` (the first cards offered), `god`, and `gods_refused` (the
gods turned down before it, up to two, comma separated; empty when you kept the first one, NULL when
KrosPlus did not see the choice). Its matches have its `id` as `draft_id`. Deleting a match
in the game leaves the draft, which its other matches may share.

`draft_cards` has the cards of each of the 15 picks: `draft_id`, `pick` (1 to 15), `slot` (the place in the
offer, from 0), `card_id` (`cards.id`) and `picked` (1 for the three taken of the eight offered). A pick with
only three rows, all taken, is one whose offer KrosPlus did not see.

```sql
-- How often you take each card when a draft offers it
SELECT c.name, COUNT(*) AS offered, SUM(d.picked) AS taken
FROM draft_cards d JOIN cards c ON c.id = d.card_id
WHERE (SELECT COUNT(*) FROM draft_cards o WHERE o.draft_id = d.draft_id AND o.pick = d.pick) > 3
GROUP BY c.data_id ORDER BY offered DESC;
```

### `messages`: the raw match

The messages of the match, in order: the C# class of the game's protocol (`type`), the time
(`t_ms`), the turn, `dir` (`server`, or `client` for what the game sent: only your mulligan
choice, `MulliganChoiceCmd`, kept so its time tells how long the mulligan took and replays show
which cards you marked), the message as protobuf (`data`, what replays are played from) and the same
message as JSON (`json`). The JSON uses the protocol's field names (camelCase) and enum names
(`RANDOM_RANKED`, `TURN_STARTED`); a field that is not set, and an empty list, is left out.

```sql
-- The action points of each of your turns in the last match
SELECT json_extract(json, '$.turn'), json_extract(json, '$.realActionPoints')
FROM messages WHERE match_id = (SELECT MAX(id) FROM matches)
  AND type LIKE '%.StartOfTurnEvent' AND json_extract(json, '$.playerIndex') = (SELECT my_index FROM matches WHERE id = match_id);
```

Replays play only the `server` rows.

```sql
-- Seconds you took over each mulligan
SELECT c.match_id, (c.t_ms - s.t_ms) / 1000.0 AS seconds, json_extract(c.json, '$.cardIds') AS replaced
FROM messages c JOIN messages s ON s.match_id = c.match_id AND s.type LIKE '%.MulliganStartEvent'
WHERE c.dir = 'client' AND c.type LIKE '%.MulliganChoiceCmd';
```

`GameEventsEvent` holds the server's game events with numbered fields (`int1`, `uint1`,
`location1`...); `events` has the same events decoded by the client, which is easier to read.

When the connection drops in the middle of a match and the server offers to resume it, its
`SessionCreationResult` (with `reconnection` set, without the session id) is saved as a marker.
If the game resumed, the server goes on and first sends the end of its last batch of events
again; if it logged in again instead, a `ReconnectionGlobalInfoEvent` for the match comes next.
Access tokens and the connection's login messages are never saved.

### `account`: the last login

One row per message, replaced at every login: `PlayerAccountLoadedEvent` (your decks, kamas,
rank), `ListCollectionCardsEvent` (your collection: card ids by copies owned) and
`PlayerGodStatisticsLoadedEvent` (games and wins per god), as JSON, with `received_at`.

### `cards`

Every card of the game, written each time the game starts (at the main menu), so the history can
be read without the game: `id` (the trading card id messages and events use), `data_id` (shared by
the printings of one card, foils included), `name` and `text` (in the game's language, the text
without markup), `type` (`Summon`, `Spell`, `Aoe`, `Dofus`...), `cost`, `attack`, `life`, `mp`,
`rarity` (`common`, `uncommon`, `rare`, `krosmic`, `infinite`), `god` (NULL for a neutral card),
`families` (a summon's families), `token` and `collectible` (1 when it can be in a deck).

### `gods`

`id` and `name` of each god, as `godId` gives it in messages (`Sacrieur` is the game's own name
for the Sacrier).

### `meta`

`schema_version` (now 5) and a short description of the file. A newer KrosPlus upgrades an older
file in place when the game starts, keeping every match. A KrosPlus older than the file leaves it
untouched and saves nothing (the log says to update KrosPlus); the analysis scripts warn about a
layout newer than they know.

## Example questions

```sql
-- Win rate by opponent god
SELECT opponent_god, COUNT(*) AS games, ROUND(AVG(result = 'win') * 100) AS win_pct
FROM matches WHERE result IN ('win', 'lose') GROUP BY opponent_god ORDER BY games DESC;

-- Going first or second
SELECT first_player, ROUND(AVG(result = 'win') * 100) AS win_pct, COUNT(*)
FROM matches WHERE result IN ('win', 'lose') GROUP BY first_player;

-- The cards you played, and the win rate of the matches you played them in
SELECT mc.card_name, COUNT(*) AS matches, ROUND(AVG(m.result = 'win') * 100) AS win_pct
FROM match_cards mc JOIN matches m ON m.id = mc.match_id
WHERE mc.side = 'me' AND mc.played > 0 AND m.result IN ('win', 'lose')
GROUP BY mc.data_id ORDER BY matches DESC;

-- What the opponent played, turn by turn, in your last match
SELECT turn, card_name FROM events
WHERE match_id = (SELECT MAX(id) FROM matches) AND type = 'CardPlayed' AND actor = 'opponent'
ORDER BY seq;
```

The opening hand is not in `events`: `MulliganStartEvent` (the cards offered) and `MulliganDoneEvent`
(the ones removed and received) in `messages` give it.

Use `PRAGMA table_info(events)` and `SELECT DISTINCT type FROM events` to explore what is there.
