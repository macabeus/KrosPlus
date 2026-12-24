# Match analysis

Python scripts that turn your [match history](../docs/match-history.md) into a readable log of
each match and statistics across them, to find where matches were won and lost. They are made for
you, or a coding agent working for you, to review your games: [AGENTS.md](../AGENTS.md) points
agents here.

They need Python 3.9 or later, with only its standard library (macOS ships it; on Windows, install
it from python.org). They read the history file, never write to it, and the game can be running.

```sh
python3 analysis/analyze.py                  # logs and statistics of every match
python3 analysis/insights.py                 # more statistics, as JSON
python3 analysis/insights.py 40 60           # only matches 40 to 60
python3 analysis/raw_events.py 44 --turn 9ME # one turn, with every event the log leaves out
```

`--db FILE` reads another history file (a copy, a backup), `--out DIR` writes elsewhere.

## What `analyze.py` writes

Beside `matches.db`, in `analysis/`
(`~/Library/Application Support/KrosPlus/analysis/` on macOS, `%APPDATA%\KrosPlus\analysis\` on
Windows):

| File | |
|---|---|
| `summary.md` | Win rate by opponent god, by who went first and by deck; your cards in play; leaks per match; what opponents played |
| `logs/match-NN.txt` | A turn-by-turn log of each match: hands, draws, plays and their AP cost, fights, Dofus damage, the board at each turn's end |
| `matches.json` | Everything measured, per match; your decks; your collection and profile at the last login |
| `card_stats.json` | Cost, attack and life of cards as seen in play (they change with discounts and buffs) |

Matches are numbered by start time, watched matches left out, so a number stays the same as more
matches are added. The outputs name your opponents (god, level, ladder position and nickname):
they stay on your computer, like the history file.

## How to review your matches

1. Run `analyze.py`. Read `summary.md` for the numbers.
2. Read the logs of the losses, then skim the wins. The end of each log lists the leaks found
   automatically (AP left unspent while a card in hand was affordable, turns ended by the timer,
   a hand near the 10-card limit, cards lost to a full hand, AP left in the reserve). They are prompts, not verdicts: check each one against the log.
3. Write down what you find, and what you will change, so the next review can tell whether it
   worked.

Questions worth answering each time:

- Did the win rate move since the last review, overall and per opponent god?
- AP: how much was left unspent, on which turns, with what in hand?
- Cards: which were dead in hand, which did more than expected, what was lost to a full hand?
- Dofus: was the damage focused on a few rows or spread? Which of your rows leaked, and why?
- Tempo: who took more prisms, who held the board on turns 4 to 7?
- The decisive turn of each loss: what was the other line?

Judge a card by what it did with the other cards, not by the win rate of the matches it was
played in: with a few dozen matches, per-card win rates mislead.

## Reading a log

```
=== TURN 5 ME === AP 5
    hand (8): ...                 your hand at the start of the turn (after the draw)
    ME PLAYS Untamed Recruit at 8,4 [4 AP]      cells are column,row
      OPP Madoll takes 3 from Shesearch -> 0 life
      x OPP Madoll leaves the board (by Shesearch)
      ** ME Dofus row 3 takes 2 from Inflatable Doll -> 3 life
    -- end: spent 4 AP, 1 AP unspent, reserve 1, hand 8, 27s
       ME board: ... | OPP board: ...
       ME Dofus [5* 5 1* 5* 3]  OPP Dofus [5 5 5 5 5]
```

- The board is 10 columns by 5 rows: columns 1 to 8 are playable, and the Dofus stand on columns
  0 and 9, one per row. The player who goes first summons on column 1 and walks right; the other
  summons on column 8 and walks left.
- In the Dofus line, rows go 0 to 4: a number is the life left, `X` destroyed, `*` one of your
  three real Dofus, `r` revealed.
- Fights after "end of my plays" happen in the movement phase of that turn.

What the history tells: your hand, draws and mulligan, your deck, every card either player plays
with its real cost that turn and where, every summon, move, fight, damage, heal, death, dice
throw, prism taken and Dofus hit, and your rank before and after. What it does not: the opponent's
hand and deck, and which of their Dofus are real until one is revealed. The header of
`analyze.py` notes what each protocol field means.

## Tests

```sh
python3 -m unittest discover -s analysis/tests
```

They run the scripts on a made-up history built from the mod's schema (`mod/src/HistorySchema.cs`).
