#!/usr/bin/env python3
"""The saved matches with every game event, for checking a rule against what really happened.

    python3 raw_events.py 44                 match 44, every turn
    python3 raw_events.py 44 --turn 19ME     one turn
    python3 raw_events.py 40 44 --grep ARMOR lines that contain a text, with match and turn

logs/match-NN.txt (analyze.py's output) is the readable log; it leaves out what the server also sends:
attack, armor, MP and range changes, properties (keywords) given and removed, every move with
its kind (walk, charge, teleport...), card cost changes, the summoning zone, rallies, heals,
dodged damage. This tool prints the same log with those lines added (marked '~'), each board
object with its id (#123) so that two minions of the same card can be told apart.

It reads the match history (KrosPlus' matches.db) through analyze.py, and numbers matches as
analyze.py does. It never prints a player's name. --db reads another history file.
"""
import argparse
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import analyze as an  # noqa: E402


def _vm(event, key="valueModification1"):
    v = event.get(key) or {}
    return "%+d (%s -> %s)" % (v.get("modification", 0), v.get("valueBefore", 0), v.get("valueAfter", 0))


class RawMatch(an.Match):
    """analyze.Match plus one line for every event the readable log drops."""

    def _o(self, oid):
        if oid in self.dofus:
            d = self.dofus[oid]
            return "%s Dofus row %d" % (self.who(d["owner"]), d["row"])
        o = self.objects.get(oid)
        if not o:
            return "object#%s" % oid
        return "%s %s#%s@%d,%d" % (self.who(o["owner"]), o["name"], oid, o["cell"][0], o["cell"][1])

    def _by(self, event):
        src = event.get("relatedTradingCardId")
        return (" (by %s)" % an.card_name(src)) if src else ""

    def extra(self, text):
        self.log.append("      ~ " + text)

    def on_GameEventsEvent(self, body, message):
        # the loop of analyze.Match.on_GameEventsEvent, with our line after each event
        playing = None
        for event in body.get("events", []):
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
            h = getattr(self, "raw_" + kind, None)
            if h and not (kind in self.QUIET and not self.verbose):
                h(event)

    QUIET = ("NEW_TRIGGERABLE_CAPACITY", "CARD_MOVED", "NEW_A_O_E")
    verbose = False

    def raw_NEW_SUMMON(self, e):
        c = e.get("cellCoord1", {})
        self.extra("summon #%s %s for %s at %d,%d (card instance %s)" % (
            e.get("int1"), an.card_name(e.get("uint1")), self.who(e.get("int2", 0)),
            c.get("x", 0), c.get("y", 0), e.get("int3")))

    def raw_FIGHT_OBJECT_MOVED(self, e):
        a, b = e.get("cellCoord1", {}), e.get("cellCoord2", {})
        self.extra("move %s: %d,%d -> %d,%d %s" % (
            self._o(e.get("int1")), a.get("x", 0), a.get("y", 0), b.get("x", 0), b.get("y", 0),
            e.get("movementType1", "")))

    def raw_ATTACK_GAINED(self, e):
        self.extra("attack %s %s%s" % (self._o(e.get("int1")), _vm(e), self._by(e)))

    def raw_ARMOR_GAINED(self, e):
        self.extra("armor %s %s%s" % (self._o(e.get("int1")), _vm(e), self._by(e)))

    def raw_MOVEMENT_POINT_BOOST(self, e):
        self.extra("mp %s %s%s" % (self._o(e.get("int1")), _vm(e), self._by(e)))

    def raw_RESISTANCE(self, e):
        self.extra("resistance %s %s%s" % (self._o(e.get("int1")), _vm(e), self._by(e)))

    def raw_HIT_BOOSTED(self, e):
        self.extra("hit boost %s %s%s" % (self._o(e.get("int1")), _vm(e), self._by(e)))

    def raw_SET_HIT_LIMIT(self, e):
        self.extra("hit limit %s %s%s" % (self._o(e.get("int1")), _vm(e), self._by(e)))

    def raw_SHOOTER_RANGE(self, e):
        self.extra("range %s min %s max %s%s" % (self._o(e.get("int1")), _vm(e), _vm(e, "valueModification2"),
                                                self._by(e)))

    def raw_LIFE_HEALED(self, e):
        self.extra("heal %s %s%s" % (self._o(e.get("int1")), _vm(e), self._by(e)))

    def raw_DAMAGE(self, e):
        a = e.get("valueModification2") or {}
        if a.get("valueBefore") or a.get("modification"):
            self.extra("armor of %s after the hit: %s" % (self._o(e.get("int1")), _vm(e, "valueModification2")))

    def raw_PROPERTY_APPLIED(self, e):
        self.extra("property %s applied to %s%s" % (e.get("int2"), self._o(e.get("int1")), self._by(e)))

    def raw_PROPERTY_UNAPPLIED(self, e):
        self.extra("property %s removed from %s%s" % (e.get("int2"), self._o(e.get("int1")), self._by(e)))

    def raw_PLAYER_CARD_COST_MODIFIED(self, e):
        flt = e.get("string1") or ""
        try:
            flt = json.dumps(json.loads(flt), sort_keys=True)
        except ValueError:
            pass
        flt = re.sub(r'"\$type": ?"com\.ankama\.omg\.data\.', '"', flt)
        self.extra("cost %+d for %s cards %s permanent=%s %s%s" % (
            e.get("sint1", 0), self.who(e.get("int1", 0)), flt[:160], e.get("bool1"), e.get("bool2"), self._by(e)))

    def raw_SPAWN_AREA_EXPANDED(self, e):
        self.extra("summoning zone of %s: %s" % (self.who(e.get("int1", 0)), _vm(e)))

    def raw_RALLIED(self, e):
        self.extra("rally: %s rallied by %s" % (self._o(e.get("int2")), self._o(e.get("int1"))))

    def raw_ADD_SUMMONING_SICKNESS(self, e):
        self.extra("summoning sickness on %s%s" % (self._o(e.get("int1")), self._by(e)))

    def raw_DAMAGE_DODGED(self, e):
        self.extra("damage dodged by %s" % self._o(e.get("int1")))

    def raw_FIGHT_ATTACK(self, e):
        self.extra("attack: %s -> %s" % (self._o(e.get("int1")), self._o(e.get("int2"))))

    def raw_FIGHT_OBJECT_TRANSFORMED(self, e):
        self.extra("transform %s -> %s%s" % (self._o(e.get("int1")),
                                             an.card_name(e.get("uint1") or e.get("int2")), self._by(e)))

    def raw_FIGHT_OBJECT_REMOVED(self, e):
        if e.get("int1") not in self.dofus:
            self.extra("removed %s (death=%s)%s" % (self._o(e.get("int1")), e.get("bool1"), self._by(e)))

    def raw_FIGHT_OBJECT_SILENCED(self, e):
        self.extra("silence %s%s" % (self._o(e.get("int1")), self._by(e)))

    def raw_SINISTRO_SHOT(self, e):
        self.extra("Sinistro shot %s%s" % (self._o(e.get("int1")), self._by(e)))

    def raw_PERSISTENT_FX(self, e):
        self.extra("persistent fx on %s: %s %s%s" % (self._o(e.get("int1")), e.get("bool1"), e.get("bool2"),
                                                     self._by(e)))

    def raw_BANISHED_CARD_EVENT(self, e):
        self.extra("banished card of %s%s" % (self.who(e.get("int1", 0)), self._by(e)))

    def raw_CARD_EFFECT_FAILED(self, e):
        self.extra("card effect failed%s" % self._by(e))

    def raw_A_P_RESERVE_MODIFIED(self, e):
        self.extra("reserve of %s %s%s" % (self.who(e.get("int1", 0)), _vm(e), self._by(e)))

    def raw_NEW_A_O_E(self, e):
        c = e.get("cellCoord1", {})
        self.extra("ground object #%s %s for %s at %d,%d" % (
            e.get("int1"), an.card_name(e.get("uint1")), self.who(e.get("int2", 0)), c.get("x", 0), c.get("y", 0)))

    def raw_CARD_MOVED(self, e):
        z = an.ZONES
        name = an.card_name(e.get("uint1")) if e.get("uint1") else "a card"
        self.extra("card %s of %s: %s -> %s (instance %s)" % (
            name, self.who(e.get("int1", 0)), z.get(e.get("int3", 0), e.get("int3")),
            z.get(e.get("int4", 0), e.get("int4")), e.get("int2")))

    def raw_MOVEMENT_PHASE_STARTED(self, e):
        self.extra("-- movement phase")

    def raw_TURN_ENDED(self, e):
        self.extra("-- turn ended")

    def raw_NEW_TRIGGERABLE_CAPACITY(self, e):
        self.extra("capacity %s on %s: %s" % (e.get("int2"), self._o(e.get("int1")),
                                             e.get("triggerableCapacityType1", "")))


def raw_log(num):
    """The lines of match `num` (numbered as analyze.py numbers them), with the extra events."""
    for number, (context, messages) in enumerate(an.split_matches(), start=1):
        if number == int(num):
            return RawMatch(number, context, messages).run().log
    raise ValueError("no match %s in the history" % num)


def turns_of(lines):
    """[(label such as '19ME', [lines])]"""
    out, cur = [], None
    for ln in lines:
        mo = re.match(r"^=== TURN (\d+) (ME|OPP) ===", ln)
        if mo:
            cur = (mo.group(1) + mo.group(2), [ln])
            out.append(cur)
        elif cur is not None:
            cur[1].append(ln)
    return out


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("matches", nargs="+", type=int)
    ap.add_argument("--turn", default="", help="one turn, e.g. 19ME (several: 19ME,19OPP)")
    ap.add_argument("--grep", default="", help="only the lines that contain this text (a regular expression)")
    ap.add_argument("--all", action="store_true",
                    help="also card movements between zones, ground objects and triggerable capacities")
    ap.add_argument("--db", help="the history file (default: KrosPlus' matches.db)")
    args = ap.parse_args(argv)
    an.history.use(args.db)
    nums = args.matches
    if len(nums) == 2 and nums[0] < nums[1]:
        nums = list(range(nums[0], nums[1] + 1))
    want = set(nums)
    wanted_turns = [t for t in args.turn.split(",") if t]
    RawMatch.verbose = args.all
    for number, (context, messages) in enumerate(an.split_matches(), start=1):
        if number not in want:
            continue
        lines = RawMatch(number, context, messages).run().log
        for label, tl in turns_of(lines):
            if wanted_turns and label not in wanted_turns:
                continue
            for ln in tl:
                if args.grep:
                    if re.search(args.grep, ln):
                        print("m%d %s %s" % (number, label, ln.strip()))
                elif ln.strip():
                    print(ln)
    return 0


if __name__ == "__main__":
    sys.exit(main())
