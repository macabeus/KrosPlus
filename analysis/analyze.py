#!/usr/bin/env python3
"""Turns the match history into match data, readable turn-by-turn logs and statistics.

Input:   KrosPlus' matches.db  (history.py: the messages of each match as JSON, the deck of each
                                match, the last login's account and collection, every card)
Output:  (beside matches.db, in analysis/, unless --out says otherwise)
         matches.json          everything measured, one entry per match
         card_stats.json       AP cost, attack and life of cards as observed in play
         logs/match-NN.txt     one readable log per match: read these to judge the plays
         summary.md            the aggregate tables

Usage:   python3 analyze.py [--db FILE] [--out DIR]          (standard library only)

Matches are numbered by start time, watched matches left out. The outputs name opponents (they
hold nicknames): they stay on your computer.

How the protocol is read (learned from recorded matches, client 1.17.7):
  * A match runs from GameStartedEvent to GameFinishedEvent. When the connection dropped, the
    server offers to resume (a SessionCreationResult with reconnection set, the only one saved).
    Either the game takes it (a soft reconnection: the server goes on, and sends the end of its
    last batch again), or it logs in again and rejoins: then a ReconnectionGlobalInfoEvent for the
    same match comes next.
  * The board is 10 columns by 5 rows. Player 0 summons on column 1 and walks towards column 9;
    player 1 summons on column 8 and walks towards column 0. Dofus stand on columns 0 and 9.
  * GameEventsEvent holds generic events; what the numbered fields mean, per type:
      CARD_MOVED          int1 player, int2 card instance, int3 from zone, int4 to zone,
                          uint1 trading card id (0 when hidden)
                          zones: 0 nowhere, 1 hand, 2 deck, 3 discard, 5 limbo, 7 board
      CARD_TO_BE_PLAYED   int2 player, int3 card instance, uint1 trading card id, location1 target
      ACTION_POINTS_USED / _GAINED / _GAINED_FOR_TURN / _LOST   int1 player, valueModification1
      A_P_RESERVE_MODIFIED  int1 player, valueModification1;  A_P_RESERVE_USED  int1 player
      NEW_SUMMON          int1 board object id, int2 player, int3 card instance, uint1 trading
                          card id, cellCoord1
      FIGHT_OBJECT_MOVED  int1 object, cellCoord1 from, cellCoord2 to
      FIGHT_ATTACK        int1 attacker object, int2 target object
      DAMAGE              int1 target object, int2 source object, valueModification1 life,
                          valueModification2 armor; relatedTradingCardId the card that caused it
      FIGHT_OBJECT_REMOVED  int1 object, triggerer the killer
      DOFUS_REVEALED      int1 Dofus object id
      A_O_E_ACTIVATED     int1 prism object, triggerer the minion that took it, uint1 prism card
      DICE_THROW          int2 the result
      HAND_FULL           int1 player: the drawn card is lost
"""
import argparse
import collections
import json
import statistics
import sys
from datetime import datetime, timedelta
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import history  # noqa: E402

OUT = None   # the output folder, set by main()
ZONES = {0: "nowhere", 1: "hand", 2: "deck", 3: "discard", 5: "limbo", 7: "board"}

CARDS = {}   # trading card id (str) -> card, from the history's cards table
GODS = {}    # god id -> name


def load_cards():
    if not CARDS:
        CARDS.update({str(c["id"]): c for c in history.cards()})
        GODS.update(history.gods())


def card_name(trading_id):
    card = CARDS.get(str(trading_id))
    return card["name"] if card else f"card#{trading_id}"


def card_key(trading_id):
    """Printings (foil, variants) of one card share its data id."""
    card = CARDS.get(str(trading_id))
    return card["data_id"] if card and card["data_id"] is not None else f"t{trading_id}"


# ---------------------------------------------------------------------------------------------
# Reading the match history
# ---------------------------------------------------------------------------------------------


def deck_of(match):
    """The deck saved with the match, in the protocol's shape (cardsWithQty1/2/3)."""
    if not match.get("deck_cards"):
        return None
    deck = {"name": match.get("deck_name"), "god": history.god_name(match.get("my_god")), "cardsWithQty1": [], "cardsWithQty2": [], "cardsWithQty3": []}
    for card, count in history.deck_cards(match):
        deck[f"cardsWithQty{min(count, 3)}"].append(card)
    return deck


def guid(uuid):
    """A protocol Uuid ({highBits, lowBits}) as the GUID string matches.deck_id holds."""
    h = f"{(uuid or {}).get('highBits', 0):016x}{(uuid or {}).get('lowBits', 0):016x}"
    return f"{h[:8]}-{h[8:12]}-{h[12:16]}-{h[16:20]}-{h[20:]}"


def split_matches():
    """Yields (context, messages) for every match in the history, oldest first.
    context["match"] is the matches row; context["deck"] the deck played (protocol shape)."""
    load_cards()
    for match in history.matches():
        started = datetime.fromisoformat(match["started_at"].replace("Z", "+00:00"))
        messages = []
        for m in history.messages(match["id"]):
            at = started + timedelta(milliseconds=m["t_ms"])
            messages.append({"type": m["type"], "dir": m["dir"], "protocol": m["protocol"], "msg": m["msg"], "at": at, "t_us": int(at.timestamp() * 1_000_000),
                             "file": str(match["id"])})
        if messages:
            yield {"match": match, "deck": deck_of(match)}, messages


# ---------------------------------------------------------------------------------------------
# One match
# ---------------------------------------------------------------------------------------------


class Match:
    def __init__(self, number, context, messages):
        self.number = number
        self.context = context
        self.messages = messages
        start = messages[0]["msg"]
        self.me = start.get("myIndex", 0)
        self.them = 1 - self.me
        self.players = {p.get("index", 0): p for p in start["players"]}
        self.game_type = start.get("gameType")
        self.dofus_base_life = start.get("dofusBaseLife")
        self.log = []
        self.instances = {}  # card instance -> trading id
        self.objects = {}  # board object id -> dict
        self.dofus = {}  # object id -> {owner,row,life,revealed,destroyed,card}
        self.hands = {0: set(), 1: set()}
        self.ap = {0: 0, 1: 0}
        self.reserve = {0: 0, 1: 0}
        self.turns = []  # per player-turn dicts
        self.turn = None
        self.plays = []  # every card played
        self.draws = {0: [], 1: []}
        self.burnt = {0: 0, 1: 0}
        self.dofus_hits = []
        self.kills = []
        self.prisms = []
        self.mulligan = {}
        self.result = None
        self.rank = None
        self.finished = None
        self.observed = collections.defaultdict(lambda: collections.defaultdict(list))
        self.first_player = None
        self.max_turn = 0

    # -- helpers ---------------------------------------------------------------------------

    def who(self, player):
        return "ME" if player == self.me else "OPP"

    def obj_name(self, object_id):
        if object_id in self.dofus:
            dofus = self.dofus[object_id]
            return f"{self.who(dofus['owner'])} Dofus row {dofus['row']}"
        obj = self.objects.get(object_id)
        if not obj:
            return f"object#{object_id}"
        return f"{self.who(obj['owner'])} {obj['name']}"

    def say(self, text):
        self.log.append("    " + text)

    def board_line(self):
        parts = []
        for player in (self.me, self.them):
            minions = [o for o in self.objects.values() if o["alive"] and o["owner"] == player and not o["prism"]]
            minions.sort(key=lambda o: (o["cell"][1], o["cell"][0]))
            listing = ", ".join(f"{o['name']}@{o['cell'][0]},{o['cell'][1]}" + (f"({o['life']}hp)" if o["life"] is not None else "") for o in minions)
            parts.append(f"{self.who(player)} board: {listing or '-'}")
        return " | ".join(parts)

    def dofus_line(self):
        parts = []
        for player in (self.me, self.them):
            mine = sorted((d for d in self.dofus.values() if d["owner"] == player), key=lambda d: d["row"])
            cells = []
            for d in mine:
                mark = "X" if d["destroyed"] else str(d["life"] if d["life"] is not None else "?")
                if d.get("card"):
                    mark += "*"
                if d["revealed"]:
                    mark += "r"
                cells.append(mark)
            parts.append(f"{self.who(player)} Dofus [{' '.join(cells)}]")
        return "  ".join(parts)

    # -- the walk --------------------------------------------------------------------------

    def run(self):
        soft = None   # a reconnection not yet known to be soft: the next message of the match tells
        for message in self.messages:
            if soft is not None and message["protocol"].startswith("Games"):
                if message["type"] != "ReconnectionGlobalInfoEvent":
                    self.on_RecoInMatchSoftCmd(soft["msg"], soft)
                soft = None
            if message["type"] == "SessionCreationResult":
                soft = message
                continue
            handler = getattr(self, "on_" + message["type"].replace(".", "_"), None)
            if handler:
                handler(message["msg"], message)
        self.close_turn(None)
        return self

    def on_MulliganStartEvent(self, body, message):
        self.mulligan["started"] = message["t_us"]
        offered = body.get("cardInfos", [])
        self.mulligan["offered"] = [c["tradingCardId"] for c in offered]
        self.mulligan["offered_instances"] = [c["cardInstanceId"] for c in offered]
        for c in offered:
            self.instances[c["cardInstanceId"]] = c["tradingCardId"]
            self.hands[self.me].add(c["cardInstanceId"])
        self.log.append("MULLIGAN offered: " + ", ".join(card_name(t) for t in self.mulligan["offered"]))

    def on_MulliganChoiceCmd(self, body, message):
        # The player's choice, as the game sent it: its time is how long the mulligan took.
        self.mulligan["replaced_instances"] = body.get("cardIds", [])
        if self.mulligan.get("started") is not None:
            self.mulligan["seconds"] = round((message["t_us"] - self.mulligan["started"]) / 1e6, 1)

    def on_MulliganDoneEvent(self, body, _message):
        removed = body.get("cardRemovedIds", self.mulligan.get("replaced_instances", []))
        added = body.get("cardAdded", [])
        extra = body.get("additionalCards", [])
        self.mulligan["replaced"] = [self.instances.get(i) for i in removed]
        self.mulligan["received"] = [c["tradingCardId"] for c in added]
        self.mulligan["extra"] = [c["tradingCardId"] for c in extra]
        for i in removed:
            self.hands[self.me].discard(i)
        for c in added + extra:
            self.instances[c["cardInstanceId"]] = c["tradingCardId"]
            self.hands[self.me].add(c["cardInstanceId"])
        self.mulligan["kept"] = [t for i, t in zip(self.mulligan.get("offered_instances", []), self.mulligan.get("offered", [])) if i not in removed]
        self.log.append(
            "MULLIGAN replaced: " + (", ".join(card_name(t) for t in self.mulligan["replaced"] if t) or "nothing")
            + " | received: " + (", ".join(card_name(t) for t in self.mulligan["received"]) or "-")
            + (" | bonus card for playing second: " + ", ".join(card_name(t) for t in self.mulligan["extra"]) if extra else "")
        )

    def on_MulliganDoneByOpponentEvent(self, body, _message):
        self.mulligan["opponent_changed"] = body.get("cardsChangedCount", 0)
        for i in body.get("finalCardsIds", []):
            self.hands[self.them].add(i)
        self.log.append(f"MULLIGAN opponent replaced {self.mulligan['opponent_changed']} card(s)")

    def on_DofusPlacementEvent(self, body, _message):
        typed = {d.get("rowIndex", 0): d["dofusTradingCard"] for d in body.get("myDofuses", [])}
        for owner, ids in ((self.me, body.get("myDofusesIds", [])), (self.them, body.get("opponentDofusesIds", []))):
            for row, object_id in enumerate(ids):
                self.dofus[object_id] = {
                    "owner": owner, "row": row, "life": self.dofus_base_life, "revealed": False, "destroyed": False,
                    "card": typed.get(row) if owner == self.me else None, "real": None,
                }
        self.my_dofus_layout = {row: card_name(t) for row, t in sorted(typed.items())}
        self.log.append("DOFUS my layout by row: " + ", ".join(f"row {r}: {n}" for r, n in self.my_dofus_layout.items()) + " (other rows: plain Dofus)")

    def on_StartOfTurnEvent(self, body, message):
        self.close_turn(message)
        player = body.get("playerIndex", 0)
        number = body.get("turn", 0)
        if self.first_player is None:
            self.first_player = player
        self.max_turn = max(self.max_turn, number)
        self.turn = {
            "turn": number, "player": player, "mine": player == self.me, "started": message["t_us"], "at": message["at"],
            "ap_start": body.get("realActionPoints", 0), "ap_max": body.get("maxActionPointsForTurn", 0),
            "ap_gained": 0, "ap_spent": 0, "reserve_used": 0, "plays": [], "drawn": [], "dofus_damage": 0,
            "out_of_time": False, "ended": None, "ap_left": None, "hand_start": None, "hand_end": None, "file": message["file"],
        }
        self.log.append("")
        self.log.append(f"=== TURN {number} {self.who(player)} === AP {body.get('realActionPoints', 0)}")

    def on_EndOfTurnEvent(self, body, message):
        if self.turn and self.turn["ended"] is None:
            self.turn["ended"] = message["t_us"]
            self.turn["out_of_time"] = body.get("outOfTime", False)
            if self.turn["out_of_time"]:
                self.say("!! turn ended by the timer")

    def on_UseAPReserveCmd(self, _body, _message):
        pass

    def on_RecoInMatchSoftCmd(self, _body, _message):
        self.log.append("  ~~ connection dropped here; the game reconnected ~~")
        if self.turn:
            self.turn["reconnected"] = True

    def on_ReconnectionGlobalInfoEvent(self, body, message):
        # Saved inside a match only when it is this match being rejoined.
        self.on_RecoInMatchCmd(body, message)

    def on_RecoInMatchCmd(self, _body, _message):
        # The game logged in again during the match and rejoined it.
        self.log.append("  ~~ connection lost here; the game logged in again and rejoined the match ~~")
        if self.turn:
            self.turn["reconnected"] = True

    def on_ReconnectionStateInfoEvent(self, body, _message):
        # The server's snapshot on rejoining: check that nothing was missed while disconnected.
        mine = {card["id"] for card in body.get("ownHand", [])}
        known = set(self.hands[self.me])
        if mine != known:
            self.log.append(f"  !! after rejoining, the server's hand differs from the tracked one ({len(mine)} vs {len(known)} cards): events were missed")
            self.hands[self.me] = mine
        else:
            self.log.append(f"  ~~ rejoined with the same hand as tracked ({len(mine)} cards): nothing was missed ~~")

    def close_turn(self, _message):
        turn = self.turn
        if not turn:
            return
        player = turn["player"]
        turn["ap_left"] = self.ap[player]
        turn["hand_end"] = len(self.hands[player])
        turn["reserve_left"] = self.reserve[player]
        if turn["mine"]:
            turn["hand_end_cards"] = [card_name(self.instances[i]) for i in sorted(self.hands[player]) if i in self.instances]
        seconds = (turn["ended"] - turn["started"]) / 1e6 if turn["ended"] else None
        turn["seconds"] = seconds
        self.say(
            f"-- end: spent {turn['ap_spent']} AP, {turn['ap_left']} AP unspent, reserve {self.reserve[player]}, "
            f"hand {turn['hand_end']}" + (f", {seconds:.0f}s" if seconds is not None else "")
        )
        if turn["mine"] and turn["ap_left"] and turn.get("hand_end_cards"):
            self.say("   still in hand: " + ", ".join(turn["hand_end_cards"]))
        self.say("   " + self.board_line())
        self.say("   " + self.dofus_line())
        turn.pop("at", None)
        self.turns.append(turn)
        self.turn = None

    def on_GameEventsEvent(self, body, message):
        events = body.get("events", [])
        playing = None  # the card being played in this batch
        for event in events:
            kind = event.get("eventType", "NOW")
            handler = getattr(self, "ev_" + kind, None)
            if kind == "CARD_TO_BE_PLAYED":
                playing = self.ev_CARD_TO_BE_PLAYED(event)
            elif kind == "ACTION_POINTS_USED":
                self.ev_ACTION_POINTS_USED(event, playing)
            elif kind == "CARD_PLAYED":
                playing = None
            elif handler:
                handler(event)

    # -- events ----------------------------------------------------------------------------

    def ev_TURN_STARTED(self, event):
        if self.turn and self.turn["hand_start"] is None:
            self.turn["_pending_hand"] = True

    def ev_TURN_STARTED_READY(self, event):
        turn = self.turn
        if not turn:
            return
        player = turn["player"]
        turn["hand_start"] = len(self.hands[player])
        turn["ap_start"] = self.ap[player] or turn["ap_start"]
        if turn["mine"]:
            names = [card_name(self.instances[i]) for i in sorted(self.hands[player]) if i in self.instances]
            turn["hand_start_cards"] = names
            self.say(f"hand ({len(names)}): " + ", ".join(names) + f" | AP {self.ap[player]}, reserve {self.reserve[player]}")
        else:
            self.say(f"opponent hand: {turn['hand_start']} cards | AP {self.ap[player]}, reserve {self.reserve[player]}")

    def ev_CARD_MOVED(self, event):
        player, instance = event.get("int1", 0), event.get("int2")
        source, target = event.get("int3", 0), event.get("int4", 0)
        trading = event.get("uint1", 0)
        if trading:
            self.instances[instance] = trading
        if target == 1:
            self.hands[player].add(instance)
            name = card_name(trading) if trading else "a card"
            if source == 2:
                self.draws[player].append({"turn": self.turn["turn"] if self.turn else 0, "trading": trading or None})
                if self.turn:
                    self.turn["drawn"].append(trading or None)
                if player == self.me:
                    self.say(f"draws {name}")
            elif player == self.me or trading:
                self.say(f"{self.who(player)} gets {name} in hand (from {ZONES.get(source, source)})")
        elif source == 1:
            self.hands[player].discard(instance)
            if target == 3 and not self._being_played(instance):
                self.say(f"{self.who(player)} discards {card_name(trading) if trading else 'a card'}")
        elif source == 2 and target == 3:
            self.say(f"{self.who(player)} mills {card_name(trading) if trading else 'a card'} (deck to discard)")

    def _being_played(self, instance):
        return bool(self.plays) and self.plays[-1]["instance"] == instance

    def ev_CARD_TO_BE_PLAYED(self, event):
        player, instance, trading = event.get("int2", 0), event.get("int3"), event.get("uint1", 0)
        self.instances[instance] = trading
        location = event.get("location1", {})
        cell = location.get("cell")
        target = None
        if cell:
            cell = (cell.get("x", 0), cell.get("y", 0))
            for obj in self.objects.values():
                if obj["alive"] and tuple(obj["cell"]) == cell and not obj["prism"]:
                    target = f"{self.who(obj['owner'])} {obj['name']}"
        elif location.get("locType") == "ROW" or "rowIndex" in location:
            cell = ("row", location.get("rowIndex", 0))
        play = {
            "turn": self.turn["turn"] if self.turn else 0, "player": player, "mine": player == self.me, "instance": instance,
            "trading": trading, "name": card_name(trading), "cost": 0, "cell": cell, "target": target,
            "ap_before": self.ap[player],
        }
        self.plays.append(play)
        if self.turn:
            self.turn["plays"].append(play)
        where = f" at {cell[0]},{cell[1]}" if cell else ""
        self.say(f"{self.who(player)} PLAYS {play['name']}{where}" + (f" -> on {target}" if target else ""))
        return play

    def ev_ACTION_POINTS_USED(self, event, playing):
        player = event.get("int1", 0)
        change = event.get("valueModification1", {})
        spent = -change.get("modification", 0)
        self.ap[player] = change.get("valueAfter", 0)
        if self.turn and self.turn["player"] == player:
            self.turn["ap_spent"] += spent
        if playing and playing["player"] == player:
            playing["cost"] += spent
            self.log[-1] += f" [{spent} AP]"
            self.observed[card_key(playing["trading"])]["cost"].append(spent)

    def _ap_change(self, event, label):
        player = event.get("int1", 0)
        change = event.get("valueModification1", {})
        self.ap[player] = change.get("valueAfter", self.ap[player])
        gained = change.get("modification", 0)
        if label and gained and self.turn:
            if gained > 0:
                self.turn["ap_gained"] += gained
            source = event.get("relatedTradingCardId")
            self.say(f"{self.who(player)} AP {gained:+d}" + (f" ({card_name(source)})" if source else "") + f" -> {self.ap[player]}")

    def ev_ACTION_POINTS_GAINED_FOR_TURN(self, event):
        self._ap_change(event, None)

    def ev_ACTION_POINTS_GAINED(self, event):
        self._ap_change(event, "gain")

    def ev_ACTION_POINTS_LOST(self, event):
        self._ap_change(event, "loss")

    def ev_A_P_RESERVE_MODIFIED(self, event):
        player = event.get("int1", 0)
        self.reserve[player] = event.get("valueModification1", {}).get("valueAfter", self.reserve[player])

    def ev_A_P_RESERVE_USED(self, event):
        # int1 is not the player: the reserve can only be used on one's own turn.
        player = self.turn["player"] if self.turn else event.get("int1", 0)
        self.reserve[player] = 0
        if self.turn:
            self.turn["reserve_used"] += 1
        self.say(f"{self.who(player)} uses the AP reserve")

    def ev_NEW_A_O_E(self, event):
        cell = event.get("cellCoord1", {})
        self.objects[event.get("int1")] = {
            "owner": event.get("int2", 0), "trading": event.get("uint1"), "name": card_name(event.get("uint1")),
            "cell": [cell.get("x", 0), cell.get("y", 0)], "life": None, "alive": True, "prism": True, "born": 0, "attack": None,
        }

    def ev_A_O_E_ACTIVATED(self, event):
        prism = self.objects.get(event.get("int1"))
        taker = self.objects.get(event.get("triggerer"))
        if prism and prism["prism"] and taker:
            self.prisms.append({"turn": self.turn["turn"] if self.turn else 0, "player": taker["owner"], "prism": prism["name"], "row": prism["cell"][1]})
            self.say(f"{self.who(taker['owner'])} {taker['name']} takes the {prism['name']} (row {prism['cell'][1]})")

    def ev_NEW_SUMMON(self, event):
        cell = event.get("cellCoord1", {})
        owner, trading = event.get("int2", 0), event.get("uint1")
        played = self.plays[-1] if self.plays else None
        token = not (played and played["instance"] == event.get("int3"))
        obj = {
            "owner": owner, "trading": trading, "name": card_name(trading), "cell": [cell.get("x", 0), cell.get("y", 0)],
            "life": None, "alive": True, "prism": False, "born": self.turn["turn"] if self.turn else 0, "attack": None,
            "token": token, "damage_to_dofus": 0, "kills": 0, "died": None, "instance": event.get("int3"),
        }
        self.objects[event.get("int1")] = obj
        if token:
            self.say(f"  + {self.who(owner)} gets {obj['name']} at {obj['cell'][0]},{obj['cell'][1]}")

    def ev_FIGHT_OBJECT_MOVED(self, event):
        obj = self.objects.get(event.get("int1"))
        cell = event.get("cellCoord2", {})
        if obj:
            obj["cell"] = [cell.get("x", 0), cell.get("y", 0)]

    def ev_FIGHT_OBJECT_TRANSFORMED(self, event):
        obj = self.objects.get(event.get("int1"))
        trading = event.get("uint1") or event.get("int2")
        if obj:
            before = obj["name"]
            if trading and str(trading) in CARDS:
                obj["trading"], obj["name"] = trading, card_name(trading)
            source = event.get("relatedTradingCardId")
            self.say(f"  {self.who(obj['owner'])} {before} is transformed" + (f" into {obj['name']}" if obj["name"] != before else "") + (f" (by {card_name(source)})" if source else ""))
            obj["life"] = None

    def ev_SUMMONING_CHANGED_TEAM(self, event):
        obj = self.objects.get(event.get("int1"))
        if obj:
            obj["owner"] = event.get("int2", 0)
            self.say(f"  {obj['name']} changes side: now {self.who(obj['owner'])}")

    def ev_FIGHT_OBJECT_SILENCED(self, event):
        obj = self.objects.get(event.get("int1"))
        if obj:
            self.say(f"  {self.who(obj['owner'])} {obj['name']} is silenced")

    def ev_FIGHT_ATTACK(self, event):
        self._attacker = event.get("int1")

    def ev_DAMAGE(self, event):
        target_id, source_id = event.get("int1"), event.get("int2")
        change = event.get("valueModification1", {})
        amount = -change.get("modification", 0)
        armor = -event.get("valueModification2", {}).get("modification", 0)
        after = change.get("valueAfter", 0)
        cause = event.get("relatedTradingCardId")
        source = self.objects.get(source_id)
        by = card_name(cause) if cause else (source["name"] if source else None)
        by_owner = source["owner"] if source else None
        if target_id in self.dofus:
            dofus = self.dofus[target_id]
            dofus["life"] = after
            by_owner = 1 - dofus["owner"] if by_owner is None else by_owner
            self.dofus_hits.append({
                "turn": self.turn["turn"] if self.turn else 0, "owner": dofus["owner"], "row": dofus["row"], "amount": amount,
                "by": by, "life_after": after, "self_inflicted": by_owner == dofus["owner"],
            })
            if self.turn and by_owner != dofus["owner"]:
                self.turn["dofus_damage"] += amount if self.turn["player"] == by_owner else 0
            if source and not cause:
                source["damage_to_dofus"] = source.get("damage_to_dofus", 0) + amount
            self.say(f"  ** {self.who(dofus['owner'])} Dofus row {dofus['row']} takes {amount}" + (f" from {by}" if by else "") + f" -> {after} life")
            return
        target = self.objects.get(target_id)
        if not target:
            return
        if target["life"] is None and not target.get("seen_damage"):
            self.observed[card_key(target["trading"])]["life"].append(change.get("valueBefore", 0))
        target["seen_damage"] = True
        target["life"] = after
        if source and not cause and getattr(self, "_attacker", None) == source_id and amount + armor > 0:
            self.observed[card_key(source["trading"])]["attack"].append(amount + armor)
        if amount or armor:
            self.say(f"  {self.who(target['owner'])} {target['name']} takes {amount}" + (f" (+{armor} on armor)" if armor else "") + (f" from {by}" if by else "") + f" -> {after} life")

    def ev_LIFE_HEALED(self, event):
        target_id = event.get("int1")
        change = event.get("valueModification1", {})
        if target_id in self.dofus:
            self.dofus[target_id]["life"] = change.get("valueAfter", 0)
            if change.get("modification"):
                dofus = self.dofus[target_id]
                self.say(f"  {self.who(dofus['owner'])} Dofus row {dofus['row']} heals {change['modification']} -> {change.get('valueAfter', 0)}")
        elif target_id in self.objects:
            self.objects[target_id]["life"] = change.get("valueAfter", 0)

    def ev_FIGHT_OBJECT_REMOVED(self, event):
        object_id = event.get("int1")
        if object_id in self.dofus:
            dofus = self.dofus[object_id]
            dofus["destroyed"] = True
            dofus["destroyed_turn"] = self.turn["turn"] if self.turn else 0
            self.say(f"  ## {self.who(dofus['owner'])} Dofus row {dofus['row']} is DESTROYED")
            return
        obj = self.objects.get(object_id)
        if not obj or not obj["alive"]:
            return
        obj["alive"] = False
        if obj["prism"]:
            return
        obj["died"] = self.turn["turn"] if self.turn else 0
        killer = self.objects.get(event.get("triggerer"))
        cause = event.get("relatedTradingCardId")
        by = card_name(cause) if cause else (killer["name"] if killer else None)
        if killer and killer is not obj:
            killer["kills"] = killer.get("kills", 0) + 1
        self.kills.append({"turn": obj["died"], "victim": obj["name"], "victim_owner": obj["owner"], "by": by})
        self.say(f"  x {self.who(obj['owner'])} {obj['name']} leaves the board" + (f" (by {by})" if by else ""))

    def ev_DOFUS_REVEALED(self, event):
        dofus = self.dofus.get(event.get("int1"))
        if dofus:
            dofus["revealed"] = True
            dofus["reveal_code"] = event.get("int2")
            self.say(f"  {self.who(dofus['owner'])} Dofus row {dofus['row']} is revealed (code {event.get('int2')})")

    def ev_LAST_DOFUS_DESTROYED(self, event):
        self.say("  ## last Dofus destroyed: the match is decided")

    def ev_DICE_THROW(self, event):
        source = event.get("relatedTradingCardId")
        self.say(f"  dice: {event.get('int2')}" + (f" ({card_name(source)})" if source else ""))

    def ev_HAND_FULL(self, event):
        player = event.get("int1", 0)
        self.burnt[player] += 1
        self.say(f"  !! {self.who(player)} hand is full: a card is lost")

    def ev_NO_MORE_CARD_TO_DRAW(self, event):
        self.say(f"  !! {self.who(event.get('int1', 0))} has no card left to draw")

    # -- after the match -------------------------------------------------------------------

    def on_GameFinishedEvent(self, body, message):
        self.finished = body
        winner = body.get("winnerPlayer")
        if body.get("result") in ("DRAW", "CANCELLED"):
            self.result = body["result"].lower()
        elif winner is None and "looserPlayer" not in body:
            self.result = "unknown"
        else:
            winner = winner if winner is not None else 1 - body.get("looserPlayer", 0)
            self.result = "won" if winner == self.me else "lost"
        self.ended_at = message["at"]
        self.close_turn(None)
        self.log.append("")
        self.log.append(f"RESULT: {self.result.upper()} ({body.get('reason')})")

    def on_PlayerSeasonalRankUpdateEvent(self, body, _message):
        if self.finished and self.rank is None:
            self.rank = body

    # -- export ----------------------------------------------------------------------------

    def summary(self):
        me, them = self.players[self.me], self.players[self.them]
        my_turns = [t for t in self.turns if t["mine"]]
        their_turns = [t for t in self.turns if not t["mine"]]

        def side(turns):
            available = sum(t["ap_spent"] + (t["ap_left"] or 0) for t in turns)
            spent = sum(t["ap_spent"] for t in turns)
            return {
                "turns": len(turns), "ap_available": available, "ap_spent": spent,
                "ap_unspent": available - spent, "ap_efficiency": round(spent / available, 3) if available else None,
                "cards_played": sum(len(t["plays"]) for t in turns), "reserve_used": sum(t["reserve_used"] for t in turns),
                "seconds": [round(t["seconds"]) for t in turns if t.get("seconds") is not None],
                "timeouts": sum(1 for t in turns if t["out_of_time"]),
            }

        def dofus_side(owner):
            mine = sorted((d for d in self.dofus.values() if d["owner"] == owner), key=lambda d: d["row"])
            return [{"row": d["row"], "life": d["life"], "destroyed": d["destroyed"], "destroyed_turn": d.get("destroyed_turn"),
                     "revealed": d["revealed"], "reveal_code": d.get("reveal_code"), "card": card_name(d["card"]) if d.get("card") else None} for d in mine]

        minions = [
            {"name": o["name"], "owner": "me" if o["owner"] == self.me else "opp", "token": o.get("token", False), "born": o["born"],
             "died": o.get("died"), "damage_to_dofus": o.get("damage_to_dofus", 0), "kills": o.get("kills", 0)}
            for o in self.objects.values() if not o["prism"]
        ]
        deck = self.context.get("deck")
        row = self.context["match"]
        rank = self.rank or {}
        start = self.messages[0]["at"]
        return {
            "number": self.number,
            "started_at": start.isoformat() if start else None,
            "minutes": round((self.ended_at - start).total_seconds() / 60, 1) if start and getattr(self, "ended_at", None) else None,
            "match_id": row["id"],
            "game_type": self.game_type,
            "result": self.result,
            "reason": (self.finished or {}).get("reason"),
            "me": {"god": GODS.get(me.get("godId"), me.get("godId")), "level": me["profile"].get("level"), "ranking": me["profile"].get("ranking")},
            "opponent": {
                "nickname": (them["profile"].get("nickName") or {}).get("nickname"),
                "god": GODS.get(them.get("godId"), them.get("godId")), "level": them["profile"].get("level"),
                "ranking": them["profile"].get("ranking"), "victories": them["profile"].get("victoryCount"),
                "defeats": them["profile"].get("defeatCount"),
            },
            "went_first": self.first_player == self.me,
            "turns": self.max_turn,
            "deck_id": row.get("deck_id"),
            "deck_name": deck.get("name") if deck else None,
            "mulligan": {
                "offered": [card_name(t) for t in self.mulligan.get("offered", [])],
                "replaced": [card_name(t) for t in self.mulligan.get("replaced", []) if t],
                "received": [card_name(t) for t in self.mulligan.get("received", [])],
                "bonus": [card_name(t) for t in self.mulligan.get("extra", [])],
                "opponent_changed": self.mulligan.get("opponent_changed"),
                "seconds": self.mulligan.get("seconds"),
            },
            "my_dofus_layout": getattr(self, "my_dofus_layout", {}),
            "my_dofus": dofus_side(self.me),
            "their_dofus": dofus_side(self.them),
            "mine": side(my_turns),
            "theirs": side(their_turns),
            "turn_details": [
                {k: v for k, v in t.items() if k not in ("plays", "started", "ended", "_pending_hand")}
                | {"plays": [{"name": p["name"], "cost": p["cost"], "cell": p["cell"], "target": p["target"]} for p in t["plays"]],
                   "drawn": [card_name(d) if d else None for d in t["drawn"]]}
                for t in self.turns
            ],
            "plays": [{"turn": p["turn"], "mine": p["mine"], "name": p["name"], "cost": p["cost"], "cell": p["cell"], "key": card_key(p["trading"])} for p in self.plays],
            "my_draws": [{"turn": d["turn"], "name": card_name(d["trading"]), "key": card_key(d["trading"])} for d in self.draws[self.me] if d["trading"]],
            "burnt_cards": {"me": self.burnt[self.me], "opp": self.burnt[self.them]},
            "dofus_hits": [dict(h, owner="me" if h["owner"] == self.me else "opp") for h in self.dofus_hits],
            "kills": [dict(k, victim_owner="me" if k["victim_owner"] == self.me else "opp") for k in self.kills],
            "prisms": [dict(p, player="me" if p["player"] == self.me else "opp") for p in self.prisms],
            "minions": minions,
            "rank": {
                "before_level": (rank.get("previousRank") or {}).get("level"), "before_xp": (rank.get("previousRank") or {}).get("xp"),
                "after_level": (rank.get("newRank") or {}).get("level"), "after_xp": (rank.get("newRank") or {}).get("xp"),
                "position": (rank.get("newRank") or {}).get("rank"), "xp_change": rank.get("modifications"),
            },
        }


# ---------------------------------------------------------------------------------------------
# Everything together
# ---------------------------------------------------------------------------------------------


def expand_deck(deck):
    cards = []
    for quantity, field in ((1, "cardsWithQty1"), (2, "cardsWithQty2"), (3, "cardsWithQty3")):
        for trading in deck.get(field, []):
            cards.append({"trading": trading, "name": card_name(trading), "key": card_key(trading), "quantity": quantity,
                          "kind": (CARDS.get(str(trading)) or {}).get("kind"), "family": (CARDS.get(str(trading)) or {}).get("family"),
                          "text": (CARDS.get(str(trading)) or {}).get("text"),
                          **{field: (CARDS.get(str(trading)) or {}).get(field) for field in ("cost", "attack", "life", "mp", "rarity", "god")}})
    return cards


def mode(values):
    return collections.Counter(values).most_common(1)[0][0] if values else None


def main(argv=None):
    global OUT
    ap = argparse.ArgumentParser(description="Match logs and statistics from KrosPlus' match history.")
    ap.add_argument("--db", help="the history file (default: KrosPlus' matches.db)")
    ap.add_argument("--out", help="the output folder (default: analysis/ beside the history file)")
    args = ap.parse_args(argv)
    history.use(args.db)
    OUT = Path(args.out).expanduser() if args.out else history.path().parent / "analysis"
    load_cards()
    matches, observed, contexts = [], collections.defaultdict(lambda: collections.defaultdict(list)), []
    (OUT / "logs").mkdir(parents=True, exist_ok=True)
    for number, (context, messages) in enumerate(split_matches(), start=1):
        contexts.append((context, None))
        match = Match(number, context, messages).run()
        if match.result is None:
            match.result = "unfinished"
        summary = match.summary()
        matches.append(summary)
        for key, stats in match.observed.items():
            for stat, values in stats.items():
                observed[key][stat].extend(values)
        opponent = summary["opponent"]
        head = [
            f"MATCH {number}: {summary['me']['god']} (me) vs {opponent['god']} - {summary['result'].upper()} ({summary['reason']})",
            f"{summary['started_at']}  {summary['game_type']}  {summary['turns']} turns  {summary['minutes']} min  "
            f"{'I went first' if summary['went_first'] else 'opponent went first'}",
            f"opponent: level {opponent['level']}, ladder position {opponent['ranking']}, {opponent['victories']}W/{opponent['defeats']}L this season",
            f"deck: {summary['deck_name']}  match id: {summary['match_id']}",
            "Legend: cells are column,row; ME summons on column " + ("1" if match.me == 0 else "8") + "; Dofus list is rows 0-4, X destroyed, * my special Dofus, r revealed",
            "",
        ]
        (OUT / "logs" / f"match-{number:02d}.txt").write_text("\n".join(head + match.log) + "\n")

    # A match whose end was never received (the connection dropped and the game did not rejoin it)
    # still moved the rank points: read its result from the points before the next ranked match.
    ranked = [m for m in matches if m["game_type"] == "RANDOM_RANKED"]
    for before, lost, after in zip(ranked, ranked[1:], ranked[2:]):
        xp_before, xp_after = (before["rank"] or {}).get("after_xp"), (after["rank"] or {}).get("before_xp")
        if lost["result"] != "unfinished" or not lost["turns"] or xp_before is None or xp_after is None or xp_before == xp_after:
            continue
        lost["result"] = "won" if xp_after > xp_before else "lost"
        lost["reason"] = "CONNECTION_LOST"
        lost["rank"].update({"before_xp": xp_before, "after_xp": xp_after, "inferred": True})
        log = OUT / "logs" / f"match-{lost['number']:02d}.txt"
        lines = log.read_text().split("\n")
        lines[0] = lines[0].replace("UNFINISHED (None)", f"{lost['result'].upper()} (connection lost; result read from rank points, {xp_after - xp_before:+d})")
        log.write_text("\n".join(lines))

    names = {}
    for card in CARDS.values():
        names.setdefault(card["data_id"], card["name"])
    card_stats = {
        str(key): {"name": names.get(key, str(key)), "cost": mode(stats["cost"]), "cost_seen": sorted(set(stats["cost"])),
                   "attack": mode(stats["attack"]), "life": mode(stats["life"]), "samples": len(stats["cost"])}
        for key, stats in observed.items()
    }
    (OUT / "card_stats.json").write_text(json.dumps(card_stats, indent=1, ensure_ascii=False))

    # Printed costs from the client's card data; the cost seen in play only where that is missing.
    costs = {stats["name"]: stats["cost"] for stats in card_stats.values() if stats["cost"] is not None}
    costs.update({card["name"]: card["cost"] for card in CARDS.values() if card.get("cost") is not None})
    for summary in matches:
        summary["leaks"] = find_leaks(summary, costs)
        log = OUT / "logs" / f"match-{summary['number']:02d}.txt"
        log.write_text(log.read_text() + "\nLEAKS FOUND AUTOMATICALLY (check each against the log):\n" + "\n".join("  - " + leak["text"] for leak in summary["leaks"]["items"]) + "\n")

    # The account's decks at the last login, then each deck as last played (a later list replaces
    # an earlier one).
    login = history.account()
    decks = {}
    for d in (login.get("PlayerAccountLoadedEvent") or {}).get("decks", []):
        decks[guid(d.get("uuid"))] = {"name": d.get("name"), "god": GODS.get(d.get("godId"), d.get("godId")), "cards": expand_deck(d)}
    for summary, (ctx, _) in zip(matches, contexts):
        if ctx["deck"] and summary["deck_id"]:
            decks[summary["deck_id"]] = {"name": ctx["deck"]["name"], "god": ctx["deck"]["god"], "cards": expand_deck(ctx["deck"])}
    account = login.get("PlayerAccountLoadedEvent") or {}
    collection = login.get("ListCollectionCardsEvent") or {}
    owned = {}
    for quantity, field in ((1, "cardsWithQty1"), (2, "cardsWithQty2"), (3, "cardsWithQty3")):
        for trading in collection.get(field, []):
            owned[str(trading)] = quantity
    profile = {
        "kamas": account.get("kamas"), "fragments": account.get("fragments"), "season_rank": account.get("seasonRank"),
        "god_stats": [dict(g, god=GODS.get(g.get("god"), g.get("god"))) for g in (login.get("PlayerGodStatisticsLoadedEvent") or {}).get("allGodStats", [])],
    }
    (OUT / "matches.json").write_text(json.dumps({"matches": matches, "decks": decks, "profile": profile, "collection": owned}, indent=1, ensure_ascii=False, default=str))
    (OUT / "summary.md").write_text(render_summary(matches, decks, card_stats))
    print((OUT / "summary.md").read_text())


def find_leaks(summary, costs):
    """Moments where AP or cards were probably wasted. These are prompts for review, not verdicts:
    holding AP can be right (playing around a board clear, saving a spell)."""
    items, wasted_ap, idle_turns = [], 0, 0
    my_turns = [t for t in summary["turn_details"] if t["mine"]]
    for turn in my_turns:
        left = turn.get("ap_left") or 0
        hand = turn.get("hand_end_cards") or []
        playable = sorted({name for name in hand if costs.get(name) is not None and 0 < costs[name] <= left})
        if not turn["plays"] and (turn.get("hand_start_cards") or hand):
            idle_turns += 1
            could = sorted({name for name in (turn.get("hand_start_cards") or []) if costs.get(name) is not None and costs[name] <= (turn.get("ap_start") or 0)})
            if could:
                items.append({"turn": turn["turn"], "kind": "idle", "text": f"turn {turn['turn']}: played nothing with {turn.get('ap_start')} AP; affordable in hand: {', '.join(could)}"})
        elif left >= 1 and playable:
            wasted_ap += left
            items.append({"turn": turn["turn"], "kind": "unspent", "text": f"turn {turn['turn']}: {left} AP unspent; affordable in hand: {', '.join(playable)}"})
        if turn.get("out_of_time"):
            items.append({"turn": turn["turn"], "kind": "timeout", "text": f"turn {turn['turn']}: the timer ended the turn"})
        if (turn.get("hand_end") or 0) >= 9:
            items.append({"turn": turn["turn"], "kind": "full_hand", "text": f"turn {turn['turn']}: ended with {turn['hand_end']} cards in hand (10 is the limit: the next draws are lost)"})
    if summary["burnt_cards"]["me"]:
        items.append({"turn": None, "kind": "burnt", "text": f"{summary['burnt_cards']['me']} card(s) lost to a full hand"})
    if my_turns and (my_turns[-1].get("reserve_left") or 0) > 0 and summary["result"] == "lost":
        items.append({"turn": None, "kind": "reserve", "text": f"lost with {my_turns[-1]['reserve_left']} AP still in the reserve"})
    first_play = next((t["turn"] for t in my_turns if t["plays"]), None)
    return {"items": items, "idle_turns": idle_turns, "wasted_ap": wasted_ap, "first_play_turn": first_play,
            "average_hand_end": round(statistics.mean([t.get("hand_end") or 0 for t in my_turns]), 1) if my_turns else None,
            "max_hand_end": max([t.get("hand_end") or 0 for t in my_turns], default=None)}


def render_summary(matches, decks, card_stats):
    out = ["# Match summary", ""]
    # Matches against the AI are listed but never counted.
    ranked = [m for m in matches if m["result"] in ("won", "lost") and m["game_type"] != "VERSUS_IA"]
    wins = sum(m["result"] == "won" for m in ranked)
    out.append(f"{len(ranked)} matches against players, {wins} won, {len(ranked) - wins} lost" + (f" ({100 * wins / len(ranked):.0f}% win rate)" if ranked else ""))
    out += ["", "| # | Start (UTC) | Type | Opponent god | Opp. level | Result | Turns | Min | First? | My AP used | Opp AP used | My unspent AP | Level after |",
            "|---|---|---|---|---|---|---|---|---|---|---|---|---|"]
    for m in matches:
        mine, theirs = m["mine"], m["theirs"]
        out.append(
            f"| {m['number']} | {(m['started_at'] or '')[:16]} | {m['game_type']} | {m['opponent']['god']} | {m['opponent']['level']} | {m['result']} | "
            f"{m['turns']} | {m['minutes']} | {'yes' if m['went_first'] else 'no'} | "
            f"{(mine['ap_efficiency'] or 0) * 100:.0f}% | {(theirs['ap_efficiency'] or 0) * 100:.0f}% | {mine['ap_unspent']} | {m['rank']['after_level'] or ''} |"
        )

    def table(title, key):
        groups = collections.defaultdict(list)
        for m in ranked:
            groups[key(m)].append(m)
        lines = ["", f"## {title}", "", "| Group | Games | Won | Win rate |", "|---|---|---|---|"]
        for group, games in sorted(groups.items(), key=lambda g: -len(g[1])):
            won = sum(g["result"] == "won" for g in games)
            lines.append(f"| {group} | {len(games)} | {won} | {100 * won / len(games):.0f}% |")
        return lines

    out += table("By opponent god", lambda m: m["opponent"]["god"])
    out += table("By who went first", lambda m: "I went first" if m["went_first"] else "Opponent went first")
    out += table("By deck", lambda m: m["deck_name"])

    # My cards: how often drawn and played, and the results with them.
    played = collections.defaultdict(lambda: {"name": "", "plays": 0, "games": set(), "wins": set(), "turns": [], "costs": []})
    for m in ranked:
        for p in m["plays"]:
            if p["mine"]:
                row = played[p["key"]]
                row["name"] = p["name"]
                row["plays"] += 1
                row["games"].add(m["number"])
                row["turns"].append(p["turn"])
                row["costs"].append(p["cost"])
                if m["result"] == "won":
                    row["wins"].add(m["number"])
    out += ["", "## My cards in play", "", "| Card | Cost | Times played | Games | Win rate in those games | Average turn played |", "|---|---|---|---|---|---|"]
    for row in sorted(played.values(), key=lambda r: -r["plays"]):
        out.append(f"| {row['name']} | {mode(row['costs'])} | {row['plays']} | {len(row['games'])} | {100 * len(row['wins']) / len(row['games']):.0f}% | {statistics.mean(row['turns']):.1f} |")

    out += ["", "## Leaks per match", "", "| # | Result | First play on turn | Idle turns | Average hand at end of turn | Largest hand | Cards lost to full hand | Flags |", "|---|---|---|---|---|---|---|---|"]
    for m in ranked:
        leaks = m["leaks"]
        out.append(f"| {m['number']} | {m['result']} | {leaks['first_play_turn']} | {leaks['idle_turns']} | {leaks['average_hand_end']} | {leaks['max_hand_end']} | {m['burnt_cards']['me']} | {len(leaks['items'])} |")

    theirs = collections.defaultdict(lambda: collections.Counter())
    for m in ranked:
        for p in m["plays"]:
            if not p["mine"]:
                theirs[m["opponent"]["god"]][p["name"]] += 1
    out += ["", "## What opponents played", ""]
    for god, counter in theirs.items():
        out.append(f"- **{god}**: " + ", ".join(f"{name} x{count}" for name, count in counter.most_common(25)))
    return "\n".join(out) + "\n"


if __name__ == "__main__":
    main()
