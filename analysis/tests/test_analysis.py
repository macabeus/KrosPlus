"""The analysis scripts on a made-up match history: one short ranked match.

    python3 -m unittest discover -s analysis/tests

The tables come from mod/src/HistorySchema.cs, so a change in the mod's schema that the scripts do
not follow fails here. Cards and players are invented.
"""
import contextlib
import io
import json
import re
import sqlite3
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
ANALYSIS = HERE.parent
sys.path.insert(0, str(ANALYSIS))

import analyze  # noqa: E402
import history  # noqa: E402
import insights  # noqa: E402
import raw_events  # noqa: E402

GAMES = "Ankama.OMG.Games."
PLAYING = GAMES + "GamesPlayingPublicProtocol."
INIT = GAMES + "GamesInitPublicProtocol."
PUBLIC = GAMES + "GamesPublicProtocol."

MINION, SPELL, DOFUS = 9001, 9002, 9003


SCHEMA_CS = (ANALYSIS.parent / "mod" / "src" / "HistorySchema.cs").read_text()


def schema():
    return re.search(r'Sql = @"(.*?)";', SCHEMA_CS, re.S).group(1).replace('""', '"')


def schema_version():
    return int(re.search(r"public const int Version = (\d+);", SCHEMA_CS).group(1))


def ev(kind, **fields):
    return dict({"eventType": kind}, **fields)


def build(path):
    db = sqlite3.connect(path)
    db.executescript(schema())
    db.execute("INSERT INTO meta(key, value) VALUES ('schema_version', ?)", (str(schema_version()),))
    db.executemany("INSERT INTO cards(id, data_id, name, text, type, cost, attack, life, mp, rarity, god, families, token, collectible) "
                   "VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)", [
                       (MINION, 1, "Test Minion", "A minion.", "Summon", 1, 2, 3, 1, "common", "Ecaflip", "Ecaflip", 0, 1),
                       (SPELL, 2, "Test Spell", "Draws a card.", "Spell", 2, None, None, None, "rare", None, None, 0, 1),
                       (DOFUS, 3, "Test Dofus", "", "Dofus", 0, None, None, None, "common", None, None, 0, 0),
                   ])
    db.executemany("INSERT INTO gods(id, name) VALUES (?,?)", [(1, "Iop"), (4, "Ecaflip")])
    deck = json.dumps([{"id": MINION, "name": "Test Minion", "count": 3}, {"id": SPELL, "name": "Test Spell", "count": 2}])
    db.execute("INSERT INTO matches(id, started_at, game_type, my_index, my_god, opponent_god, opponent_name, result, end_reason, "
               "turns, deck_name, deck_cards, deck_id, replayable) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
               (1000, "2026-12-24T10:00:00Z", "RandomRanked", 0, "Ecaflip", "Iop", "Someone#1234", "win", "PlayerResign",
                1, "Test deck", deck, "00000000-0000-0001-0000-000000000002", 1))
    messages = [
        (0, "server", PUBLIC + "GameStartedEvent", {
            "players": [{"index": 0, "godId": 4, "profile": {"level": 30, "ranking": 50}},
                        {"index": 1, "godId": 1, "profile": {"level": 20, "ranking": 80, "victoryCount": 10, "defeatCount": 5,
                                                             "nickName": {"nickname": "Someone", "tag": "1234"}}}],
            "myIndex": 0, "gameType": "RANDOM_RANKED", "dofusBaseLife": 5}),
        (1000, "server", INIT + "MulliganStartEvent", {"cardInfos": [{"tradingCardId": MINION, "cardInstanceId": 10},
                                                                      {"tradingCardId": SPELL, "cardInstanceId": 11}]}),
        (5000, "client", INIT + "MulliganChoiceCmd", {"cardIds": [11]}),
        (5100, "server", INIT + "MulliganDoneEvent", {"cardRemovedIds": [11], "cardAdded": [{"tradingCardId": MINION, "cardInstanceId": 12}]}),
        (5200, "server", INIT + "MulliganDoneByOpponentEvent", {"playerIndex": 1, "cardsChangedCount": 0, "finalCardsIds": [40, 41]}),
        (5300, "server", INIT + "DofusPlacementEvent", {"myDofusesIds": [90, 91], "opponentDofusesIds": [92, 93],
                                                        "myDofuses": [{"dofusTradingCard": DOFUS, "rowIndex": 0}]}),
        (6000, "server", PLAYING + "StartOfTurnEvent", {"turn": 1, "playerIndex": 0, "realActionPoints": 1, "maxActionPointsForTurn": 1}),
        (6010, "server", PLAYING + "GameEventsEvent", {"events": [
            ev("TURN_STARTED", id=0, int1=0),
            ev("CARD_MOVED", id=1, parentId=0, int1=0, int2=13, int3=2, int4=1, uint1=SPELL),
            ev("TURN_STARTED_READY", id=2, parentId=0, int1=0)]}),
        # The connection dropped and the game took the server's offer to resume.
        (7000, "server", "Ankama.Spin.SessionCreationResult", {"success": True, "reconnection": True, "reconnectionTags": ["Match"]}),
        (9000, "server", PLAYING + "GameEventsEvent", {"events": [
            ev("CARD_TO_BE_PLAYED", id=0, int1=1, int2=0, int3=10, uint1=MINION, location1={"locType": "CELL", "cell": {"x": 1, "y": 2}}),
            ev("ACTION_POINTS_USED", id=1, parentId=0, int1=0, valueModification1={"valueBefore": 1, "modification": -1, "valueAfter": 0}),
            ev("NEW_SUMMON", id=2, parentId=0, int1=200, int2=0, int3=10, uint1=MINION, cellCoord1={"x": 1, "y": 2}),
            ev("CARD_PLAYED", id=3, parentId=0, int1=0, int2=10)]}),
        (9100, "server", PLAYING + "PlayCardSuccessEvent", {}),
        (12000, "server", PLAYING + "EndOfTurnEvent", {"playerIndex": 0, "outOfTime": False}),
        (13000, "server", PUBLIC + "GameFinishedEvent", {"result": "WIN_LOSE", "winnerPlayer": 0, "looserPlayer": 1, "reason": "PLAYER_RESIGN"}),
    ]
    for seq, (t, d, typ, msg) in enumerate(messages):
        db.execute("INSERT INTO messages(match_id, seq, t_ms, turn, type, dir, data, json) VALUES (?,?,?,?,?,?,?,?)",
                   (1000, seq, t, 1, typ, d, b"", json.dumps(msg)))
    db.execute("INSERT INTO account(type, received_at, json) VALUES (?,?,?)", ("ListCollectionCardsEvent", "2026-12-24T09:00:00Z",
               json.dumps({"cardsWithQty3": [MINION], "cardsWithQty2": [SPELL]})))
    db.commit()
    db.close()


class AnalysisTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.TemporaryDirectory()
        cls.db = Path(cls.tmp.name) / "matches.db"
        build(cls.db)
        with contextlib.redirect_stdout(io.StringIO()):
            analyze.main(["--db", str(cls.db)])
        cls.out = Path(cls.tmp.name) / "analysis"
        cls.log = (cls.out / "logs" / "match-01.txt").read_text()
        cls.data = json.loads((cls.out / "matches.json").read_text())

    @classmethod
    def tearDownClass(cls):
        history.use(None)
        cls.tmp.cleanup()

    def test_log_tells_the_match(self):
        self.assertTrue(self.log.startswith("MATCH 1: Ecaflip (me) vs Iop - WON (PLAYER_RESIGN)"), self.log[:120])
        self.assertIn("MULLIGAN offered: Test Minion, Test Spell", self.log)
        self.assertIn("=== TURN 1 ME ===", self.log)
        self.assertIn("connection dropped here", self.log)
        self.assertGreater(self.log.index("Test Minion", self.log.index("=== TURN 1 ME")), 0)

    def test_matches_json(self):
        m = self.data["matches"][0]
        self.assertEqual(m["result"], "won")
        self.assertEqual(m["opponent"]["nickname"], "Someone")
        self.assertEqual(m["mulligan"]["replaced"], ["Test Spell"])
        self.assertEqual(m["mulligan"]["seconds"], 4.0)
        self.assertEqual(m["plays"][0]["name"], "Test Minion")
        deck = self.data["decks"][m["deck_id"]]
        self.assertEqual(sum(c["quantity"] for c in deck["cards"]), 5)
        self.assertEqual(self.data["collection"], {str(MINION): 3, str(SPELL): 2})

    def test_summary(self):
        self.assertIn("1 matches against players, 1 won", (self.out / "summary.md").read_text())

    def test_scripts_know_the_mods_table_layout(self):
        # A change to the tables (HistorySchema.Version) must come with the scripts' change.
        self.assertEqual(history.SCHEMA, schema_version())

    def test_match_cards(self):
        cards = {c["card_name"]: c for c in history.match_cards(1000) if c["side"] == "me"}
        self.assertEqual({n: c["deck_copies"] for n, c in cards.items()}, {"Test Minion": 3, "Test Spell": 2})

    def test_documented_queries_run(self):
        doc = (ANALYSIS.parent / "docs" / "match-history.md").read_text()
        blocks = re.findall(r"```sql\n(.*?)```", doc, re.S)
        self.assertGreater(len(blocks), 2)
        for sql in ";".join(b.strip().rstrip(";") for b in blocks).split(";"):
            history.connect().execute(sql).fetchall()

    def test_insights_and_raw_events_run(self):
        with contextlib.redirect_stdout(io.StringIO()) as out:
            insights.main(["--db", str(self.db)])
        self.assertEqual(json.loads(out.getvalue())["won"], 1)
        with contextlib.redirect_stdout(io.StringIO()) as out:
            raw_events.main(["1", "--db", str(self.db)])
        self.assertIn("=== TURN 1 ME ===", out.getvalue())


if __name__ == "__main__":
    unittest.main()
