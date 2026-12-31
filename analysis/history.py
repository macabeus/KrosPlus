"""Reads KrosPlus' match history (matches.db), written by the KrosPlus mod while the game runs.

Tables: see ../docs/match-history.md. What this module gives:

    matches()            one dict per match, oldest first (watched matches left out unless asked)
    messages(match_id)   the messages of a match, in order: {"seq", "t_ms", "turn", "dir", "type",
                         "protocol", "msg"}: dir is "server", or "client" for what the game
                         sent (only the mulligan choice, MulliganChoiceCmd); type is the
                         protocol class without its namespace
                         (StartOfTurnEvent), protocol the last part of its namespace
                         (GamesPlayingPublicProtocol; the match itself is in the Games* ones);
                         msg the message as protocol JSON (camelCase field names, enum names,
                         unset fields left out)
    match_cards(match_id)  the cards of a match, per player: {side, data_id, card_name,
                         deck_copies, seen, played, first_played_turn}
    draft_cards(draft_id)  the cards of a draft (a match's draft_id): {pick, slot, card_id, picked}
    account()            {type: message JSON} of the last login: PlayerAccountLoadedEvent,
                         ListCollectionCardsEvent, PlayerGodStatisticsLoadedEvent
    cards()              every card of the game: {id, data_id, name, text, kind, cost, attack,
                         life, mp, rarity, god, family, token}
    gods()               {god id: name}, as messages give gods (godId)

The file is opened read-only; the game may be writing to it at the same time. Standard library only.
use(path), or the KROSPLUS_DB environment variable, reads another file (a copy, a backup).
"""
import json
import os
import sqlite3
import sys
from pathlib import Path


_path = None


def use(db_path):
    """Read this file instead of the default one."""
    global _path, _db
    if _db is not None:
        _db.close()     # Windows cannot delete a file that is still open
    _path, _db = Path(db_path).expanduser() if db_path else None, None


def path():
    if _path:
        return _path
    env = os.environ.get("KROSPLUS_DB")
    if env:
        return Path(env).expanduser()
    if sys.platform == "win32":
        return Path(os.environ["APPDATA"]) / "KrosPlus" / "matches.db"
    return Path.home() / "Library" / "Application Support" / "KrosPlus" / "matches.db"


_db = None


# The layout of the tables these scripts read (HistorySchema.Version in the mod).
SCHEMA = 5   # 2: matches gained my_wins, my_losses, opponent_wins, opponent_losses; 3: events.instance and the view match_cards; 4: drafts, draft_cards, matches.draft_id; 5: reviews


def connect():
    """A read-only connection. The game writes in WAL mode: a read-only open fails when the WAL's
    side files are missing, so open read-write without create and refuse writes instead."""
    global _db
    if _db is None:
        p = path()
        if not p.exists():
            raise SystemExit(f"no match history at {p}: play a match with KrosPlus, or set KROSPLUS_DB")
        try:
            _db = sqlite3.connect(f"file:{p}?mode=rw", uri=True)
            _db.execute("PRAGMA query_only = 1")
        except sqlite3.OperationalError:
            _db = sqlite3.connect(f"file:{p}?mode=ro", uri=True)
        _db.row_factory = sqlite3.Row
        found = _db.execute("SELECT value FROM meta WHERE key = 'schema_version'").fetchone()
        if found and int(found[0]) > SCHEMA:
            print(f"warning: {p} has table layout {found[0]}, newer than these scripts know ({SCHEMA}): "
                  "update the KrosPlus analysis scripts", file=sys.stderr)
    return _db


def matches(watched=False):
    sql = "SELECT * FROM matches" + ("" if watched else " WHERE COALESCE(watched, 0) = 0") + " ORDER BY started_at, id"
    return [dict(r) for r in connect().execute(sql)]


def messages(match_id):
    rows = connect().execute("SELECT seq, t_ms, turn, dir, type, json FROM messages WHERE match_id = ? ORDER BY seq", (match_id,))
    out = []
    for r in rows:
        parts = r["type"].split(".")
        out.append({"seq": r["seq"], "t_ms": r["t_ms"], "turn": r["turn"], "dir": r["dir"], "type": parts[-1],
                    "protocol": parts[-2] if len(parts) > 1 else "", "msg": json.loads(r["json"]) or {}})
    return out


def match_cards(match_id):
    return [dict(r) for r in connect().execute("SELECT * FROM match_cards WHERE match_id = ?", (match_id,))]


def draft_cards(draft_id):
    return [dict(r) for r in connect().execute("SELECT pick, slot, card_id, picked FROM draft_cards WHERE draft_id = ? ORDER BY pick, slot", (draft_id,))]


def account():
    return {r["type"]: json.loads(r["json"]) for r in connect().execute("SELECT type, json FROM account")}


# The game's French internal name for this god; everything else is named as the game shows it.
GOD_NAMES = {"Sacrieur": "Sacrier"}


def god_name(name):
    return GOD_NAMES.get(name, name)


def gods():
    return {r["id"]: god_name(r["name"]) for r in connect().execute("SELECT id, name FROM gods")}


def cards():
    out = []
    for r in connect().execute("SELECT * FROM cards"):
        c = dict(r)
        c["kind"] = {"Summon": "Summons", "Spell": "Spells"}.get(c["type"], c["type"])
        c["family"] = c.pop("families")
        c["god"] = god_name(c["god"])
        out.append(c)
    return out


def deck_cards(match):
    """[(card id, count)] of the deck saved with the match."""
    return [(c["id"], c["count"]) for c in json.loads(match.get("deck_cards") or "[]")]
