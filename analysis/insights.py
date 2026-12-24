#!/usr/bin/env python3
"""Second-level statistics over analyze.py's output, for the write-up of an analysis.

Usage:  python3 insights.py [FIRST_MATCH [LAST_MATCH]] [--db FILE] [--out DIR]
        (match numbers, inclusive; --db and --out as given to analyze.py)

Prints JSON: one block per question an analysis asks (see README.md). Matches against the AI are
left out. Opponents are named by god only.
"""
import argparse
import collections
import json
import statistics
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import history  # noqa: E402


def mean(values, digits=1):
    values = [v for v in values if v is not None]
    return round(statistics.mean(values), digits) if values else None


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("first", nargs="?", type=int, default=0)
    ap.add_argument("last", nargs="?", type=int, default=10**9)
    ap.add_argument("--db")
    ap.add_argument("--out")
    args = ap.parse_args(argv)
    history.use(args.db)
    out_dir = Path(args.out).expanduser() if args.out else history.path().parent / "analysis"
    data = json.loads((out_dir / "matches.json").read_text())
    stats = json.loads((out_dir / "card_stats.json").read_text())
    cost_of = {s["name"]: s["cost"] for s in stats.values()}
    cost_of.update({c["name"]: c["cost"] for c in history.cards() if c.get("cost") is not None})
    first, last = args.first, args.last
    matches = [m for m in data["matches"] if m["game_type"] != "VERSUS_IA" and first <= m["number"] <= last and m["result"] in ("won", "lost")]
    won = [m for m in matches if m["result"] == "won"]
    lost = [m for m in matches if m["result"] == "lost"]
    out = {"matches": len(matches), "won": len(won), "lost": len(lost)}

    # AP use by turn band, me and the opponents
    def bands(side_mine):
        rows = {}
        for label, low, high in (("turns 1-3", 1, 3), ("turns 4-6", 4, 6), ("turns 7-9", 7, 9), ("turns 10+", 10, 99)):
            turns = [t for m in matches for t in m["turn_details"] if t["mine"] == side_mine and low <= t["turn"] <= high]
            available = sum(t["ap_spent"] + (t["ap_left"] or 0) for t in turns)
            rows[label] = {"turns": len(turns), "ap_available": available, "ap_spent": sum(t["ap_spent"] for t in turns),
                           "used": round(sum(t["ap_spent"] for t in turns) / available, 2) if available else None,
                           "idle_turns": sum(1 for t in turns if not t["plays"])}
        return rows

    out["ap_by_phase"] = {"me": bands(True), "opponents": bands(False)}
    out["ap_used"] = {
        "me_in_wins": mean([m["mine"]["ap_efficiency"] for m in won], 2), "me_in_losses": mean([m["mine"]["ap_efficiency"] for m in lost], 2),
        "opponents": mean([m["theirs"]["ap_efficiency"] for m in matches], 2),
    }
    out["first_play_turn"] = {
        "me": mean([m["leaks"]["first_play_turn"] for m in matches]),
        "opponents": mean([next((t["turn"] for t in m["turn_details"] if not t["mine"] and t["plays"]), None) for m in matches]),
    }

    # Hand: size and what was lost
    out["hand"] = {
        "average_at_end_of_my_turn": mean([m["leaks"]["average_hand_end"] for m in matches]),
        "matches_reaching_9_or_more": sum(1 for m in matches if (m["leaks"]["max_hand_end"] or 0) >= 9),
        "cards_lost_to_full_hand": sum(m["burnt_cards"]["me"] for m in matches),
        "by_match": {m["number"]: m["burnt_cards"]["me"] for m in matches if m["burnt_cards"]["me"]},
    }

    # Dofus: how focused was the damage, and who needed how many hits
    focus = []
    for m in matches:
        by_row = collections.Counter()
        for hit in m["dofus_hits"]:
            if hit["owner"] == "opp" and not hit["self_inflicted"]:
                by_row[hit["row"]] += hit["amount"]
        total = sum(by_row.values())
        destroyed = sum(1 for d in m["their_dofus"] if d["destroyed"])
        real_destroyed = sum(1 for d in m["their_dofus"] if d["destroyed"] and d.get("reveal_code"))
        wasted = sum(5 - d["life"] for d in m["their_dofus"] if not d["destroyed"] and d["life"] is not None)
        focus.append({"match": m["number"], "result": m["result"], "reason": m["reason"], "damage": total, "rows_hit": len(by_row),
                      "destroyed": destroyed, "real_destroyed": real_destroyed, "damage_on_surviving_dofus": wasted})
    out["dofus_focus"] = focus

    my_rows = collections.Counter()
    for m in matches:
        for d in m["my_dofus"]:
            if d["destroyed"]:
                my_rows[("real" if d["card"] else "fake")] += 1
    out["my_dofus_lost"] = dict(my_rows)

    # Which of my cards did the Dofus damage, which enemy cards did it to me
    mine, theirs = collections.Counter(), collections.Counter()
    for m in matches:
        for hit in m["dofus_hits"]:
            if hit["self_inflicted"]:
                continue
            (mine if hit["owner"] == "opp" else theirs)[hit["by"] or "?"] += hit["amount"]
    out["dofus_damage_by_my_cards"] = mine.most_common(12)
    out["dofus_damage_by_their_cards"] = theirs.most_common(12)

    # Prisms and curses
    out["prisms"] = {"me": sum(1 for m in matches for p in m["prisms"] if p["player"] == "me"),
                     "opponents": sum(1 for m in matches for p in m["prisms"] if p["player"] == "opp")}
    out["curse"] = {
        "played_by_me": sum(1 for m in matches for p in m["plays"] if p["mine"] and p["name"] == "Curse"),
        "played_by_opponents": sum(1 for m in matches for p in m["plays"] if not p["mine"] and p["name"] == "Curse"),
        "left_in_my_hand_at_the_end": sum(([t for t in m["turn_details"] if t["mine"]] or [{}])[-1].get("hand_end_cards", []).count("Curse") for m in matches),
    }

    # The deck: curve and copies
    deck_ids = collections.Counter(m["deck_id"] for m in matches)
    deck = data["decks"].get(deck_ids.most_common(1)[0][0]) if deck_ids else None
    if deck:
        curve, copies, kinds = collections.Counter(), collections.Counter(), collections.Counter()
        for card in deck["cards"]:
            cost = cost_of.get(card["name"])
            curve[str(cost) if cost is not None else "?"] += card["quantity"]
            copies[card["quantity"]] += 1
            kinds[card["kind"]] += card["quantity"]
        out["deck"] = {"name": deck["name"], "cards": sum(c["quantity"] for c in deck["cards"]), "different_cards": len(deck["cards"]),
                       "curve": dict(sorted(curve.items(), key=lambda kv: (kv[0] == "?", int(kv[0]) if kv[0].isdigit() else 0))),
                       "cards_by_copies": {f"{k} cop{'y' if k == 1 else 'ies'}": v for k, v in sorted(copies.items())}, "kinds": dict(kinds)}

    # Cards of the deck: drawn, played, stuck
    names = {c["name"] for c in deck["cards"]} if deck else set()
    table = collections.defaultdict(lambda: {"seen_games": set(), "played_games": set(), "plays": 0, "won_when_played": 0, "stuck_at_end": 0})
    for m in matches:
        seen = {d["name"] for d in m["my_draws"]} | set(m["mulligan"]["offered"]) | set(m["mulligan"]["received"]) | set(m["mulligan"]["bonus"])
        played = collections.Counter(p["name"] for p in m["plays"] if p["mine"])
        my_turns = [t for t in m["turn_details"] if t["mine"]]
        stuck = collections.Counter(my_turns[-1].get("hand_end_cards", [])) if my_turns else {}
        for name in seen | set(played):
            if name not in names:
                continue
            row = table[name]
            row["seen_games"].add(m["number"])
            if played[name]:
                row["played_games"].add(m["number"])
                row["plays"] += played[name]
                row["won_when_played"] += m["result"] == "won"
            row["stuck_at_end"] += stuck.get(name, 0)
    out["deck_cards"] = sorted(
        ({"card": name, "cost": cost_of.get(name), "games_seen": len(r["seen_games"]), "games_played": len(r["played_games"]), "plays": r["plays"],
          "wins_when_played": r["won_when_played"], "stuck_in_hand_at_end": r["stuck_at_end"]} for name, r in table.items()),
        key=lambda r: (-r["games_seen"], r["card"]))

    # Mulligan
    out["mulligan"] = [{"match": m["number"], "result": m["result"], "first": m["went_first"], "offered": m["mulligan"]["offered"], "replaced": m["mulligan"]["replaced"]} for m in matches]

    # Dice: my luck
    out["by_god"] = {god: {"games": len(g), "won": sum(x["result"] == "won" for x in g)} for god, g in
                     ((god, [m for m in matches if m["opponent"]["god"] == god]) for god in sorted({m["opponent"]["god"] for m in matches}))}
    out["rank"] = [{"match": m["number"], "level": m["rank"]["after_level"], "xp": m["rank"]["after_xp"]} for m in matches]
    out["pace"] = {"my_seconds_per_turn": mean([s for m in matches for s in m["mine"]["seconds"]]), "their_seconds_per_turn": mean([s for m in matches for s in m["theirs"]["seconds"]])}
    out["how_matches_ended"] = dict(collections.Counter(f"{m['result']}: {m['reason']}" for m in matches))
    print(json.dumps(out, indent=1, ensure_ascii=False))


if __name__ == "__main__":
    main()
