# KrosPlus from a terminal (for coding agents)

Installing it, studying the player's matches, and testing decks with the simulator.

## Install

Goal: install the KrosPlus overlay into the user's Krosmaga and set the features they want.
Every `krosplus` command accepts `--json` and exits 0 on success, 1 on error (the JSON then has
`"ok": false` and an `"error"` message).

1. **Get the binary.** From https://github.com/macabeus/KrosPlus/releases pick
   `krosplus-macos-arm64` (Apple Silicon), `krosplus-macos-x64` (Intel Mac) or
   `krosplus-windows-x64.exe`. On macOS run `chmod +x` and
   `xattr -d com.apple.quarantine <file>` on it. Alternatively build it: `./publish.sh` (needs
   the .NET 7 SDK) writes them to `dist/release/`.
2. **Check that the game is found.** `krosplus status --json`. `dataDir` is the game's data
   folder. If the command fails with "Krosmaga not found", ask the user where Krosmaga is installed
   and add `--game-dir <folder>` to every command.
3. **The game must be closed** for install and uninstall (`"gameRunning": false`). Ask the user to
   quit Krosmaga; do not kill it, a match in progress would be lost.
4. **Install.** `krosplus install --json`. Success: `"installed": true` and `"upToDate": true`.
5. **Features.** `krosplus list --json` gives the keys. Ask which ones the user wants, then
   `krosplus disable <key>...` / `krosplus enable <key>...` (or `all`). This works while the game
   runs.
6. **Tell the user:** start Krosmaga; the KROSPLUS item in the game's menu (the gear) opens the same switches; after a game update,
   run `krosplus install` again (`status` reports `"installed": false` then).

**No sound in the game (macOS).** `krosplus status --json`: if `sound.pluginPresent` is false,
run `krosplus fix-sound --json`. It restores the copy krosplus keeps (each krosplus command keeps
one while the plugin is in place) or another Krosmaga copy found on the Mac. If it fails with no
copy available, ask the user for a backup of Krosmaga.app (`--from <path>`) or to use Repair in
the Ankama Launcher. `sound.lastLaunchSilent` true with the plugin present means it was restored
after that launch: the user only needs to restart the game. Never download the plugin from
anywhere else.

## Study and test

**Studying the player's matches.** With `history` on (the default), the game saves every
match in a SQLite file: `krosplus history --json` prints its path and the last matches. Read
[docs/match-history.md](docs/match-history.md) for the tables (`matches`: one row per match with
gods, result, turns, rank change, deck; `events`: every decoded game event with turn, side, card
and JSON data; `messages`: every server message and the player's mulligan choice (`dir`), with
`json` the protocol message as JSON; `account`: the last login's decks, collection and god
statistics; `cards`: every card of the game). Query it with `krosplus query --json "<SQL>"`
(read-only) or `sqlite3`.

To review the player's matches, run `python3 analysis/analyze.py` (Python 3, standard library):
it writes a turn-by-turn log of each match and `summary.md` beside the history file. Read
[analysis/README.md](analysis/README.md) for the method: the summary first, then the logs of the
losses, and the questions to answer. Judge a card by what it did with the other cards, not by
the win rate of the matches it was in.

**Reviewing a match.** `krosplus sim review latest --json` judges each decision of a recorded match: marks, chances to
win, better ideas, reasons and luck. Look here first when the player asks what they did wrong. The marks are
the bot's opinion, so check them against the board. See "The match review" in [docs/simulator.md](docs/simulator.md).

**Testing ideas with the simulator.** `krosplus sim` plays matches without the game: no server, no
install, nothing of the player's account is touched. `krosplus sim help` lists the commands; every
one takes `--json`. The usual path from a question to an answer:

1. `krosplus sim deck match:latest --json`: the player's last deck; if that match was a draft (its name
   says so), use `saved:<name>` (`krosplus sim decks` lists them). Check `problems` and `notSimulated`: a question about a card that is not simulated
   cannot be answered here. `krosplus sim cards "<name>" --json` gives a card's text, stats, and what the
   simulator simplifies.
2. `krosplus sim run match:latest --games 20 --json`: a first look, 480 matches. Time it, then choose
   `--games`; `--time-limit <seconds>` keeps a command inside your own time limit and reports what was
   played. `--out <file>` keeps the JSON.
3. `krosplus sim compare match:latest --swap "Out=In" --json`: one change at a time. Report the
   `difference` with its interval (`low`, `high`) and the `verdict`. If the interval includes 0, say
   that there is no clear difference; do not name a winner. If you tried several swaps, run the best one
   again with another `--seed` before recommending it.
4. `krosplus sim game <deck> --vs <deck> --seed <n> --decisions`: read a few matches before trusting a
   surprising number. The bot may be misplaying the card (`--policy` changes how it plays; `krosplus
   sim policy` lists the settings; `think=60` makes it plan whole turns, much better and some 50 times slower:
   use it on a few dozen matches, not on thousands).
5. Is another *bot* or bot setting better, not another deck? `krosplus sim arena thinker:horizon=6 thinker --test 3 --json`:
   report the verdict and the interval. See "The arena" in [docs/simulator.md](docs/simulator.md).
6. To judge a plan the bot does not follow, play it yourself: `krosplus sim play new ... --json`, then
   `play mulligan`, `play act`, `play choose`. Play from what `show` returns; do not read the match's file
   or rerun its seed to see hidden cards.

Runs take every processor thread but two, at low priority. While the player is in a match, use `--jobs 2`.
To change a card or the bot, or for an experiment the commands do not cover, see
[docs/simulator.md](docs/simulator.md#changing-it).

Opponent nicknames are in `matches.opponent_name` and in the analysis outputs: leave them out of
anything you publish or share (name opponents by god and rank). The file and the outputs are the
player's own data; do not upload them anywhere without asking.

## Rules

Undo everything: `krosplus uninstall --json`.

Do not change the files in the game folder by hand, and do not commit or redistribute Krosmaga's
own files (the `Managed/*.dll` the mod is built against).
