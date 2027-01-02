# KrosPlus

An overlay for [Krosmaga](https://www.krosmaga.com/) that shows, during your matches, what you
could otherwise only keep track of on paper, keeps your matches so you can watch them again, and
imports decks from [krosmaga.tools](https://krosmaga.tools/home) into the game.
Each feature can be turned on or off, except **Find decks** and **Offline matches**, which are only buttons.

| Feature | What it shows |
|---|---|
| **Card tracker** | Click your pile (or press **F7**): the cards left in it, the chance that the next card is a minion or a spell, and the cards put back on top (Paws Off, Indie) or at the bottom (crossed the border). Also the number of cards in each hand, on a small stack of cards. |
| **Opponent's hand** | A tag on each card in the opponent's hand: the turn it was drawn, and what it is when that is public (a Curse from a prism, a Jiji Hair from Jiji, an Orb from a NECRO minion, a card that came back from the board, Felinor's and Remus' dice, Orb fusions), or what kind of card it is (a Bow Meow fetched by Mumbow Meow Jumble, a Minion by Hunter, one of your cards taken by Goud Drawr). Known cards are drawn face up, with a large copy when you hover one. **F8** hides both. |
| **Opponent panel** | A panel at the top left: the opponent's hand card by card (the same labels as the tags), their pile size, and the minions they will draw next or last. **F8** hides it. |
| **Opponent info** | On the versus screen and when you point at their name: the opponent's win rate and games played ("54% · 812 games"), and your earlier matches against them ("Met 3 times · you won 2", "Last: Iop, 5 days ago"). "AI" beside the name when you play the computer, including the matches against a hidden AI that the game shows as a real player. |
| **Match history** | Every match you play is saved on your computer, in a SQLite file you (or a coding agent) can query ([Match history](docs/match-history.md)). A button in the main menu's top bar lists them; **Decks** shows your deck and the cards seen of the opponent's; **Replay** plays one again in the game, as a spectator, with pause and 1×/2×/4× speed. A replay shows the cards in the opponent's hand that they play or reveal later; **HIDE CARDS** in the replay bar turns that off. |
| **Find decks** | Import a deck from [krosmaga.tools](https://krosmaga.tools/home), the community's deck site, without leaving the game. **FIND DECKS**, beside *Duplicate* on the deck screens, lists its decks: filter by god, tag or the cards a deck contains, search by name or author, and order by date, likes or how many of its cards you own. **VIEW** shows the cards and which ones you are missing; **CREATE** makes those with your Dofus Fragments, at the game's prices, after asking you; **OPEN IN EDITOR** opens the deck in the game's own editor with the cards you own, for you to save. |
| **Offline matches** | Play against a bot without the server. **OFFLINE**, above *Training* on the Play screen, lets you choose the opponent's god and its deck, or a random one. The bot plans whole turns ahead, and does not see your cards. Two tabs hold its decks: **Built-in decks** (23 competitive decks by Rafuu from [krosmaga.tools](https://krosmaga.tools), and the starter decks) and **My decks**; **View deck** shows a deck's cards and how it plays (**STATS**: cautious or aggressive, how hard to beat, its key cards and combos), and links to its page on the site. No rewards and no rank, and you still need to be logged in. The same simulator [measures decks from a terminal](#try-decks-without-playing-them). |

KrosPlus contacts krosmaga.tools only once you open *Find decks*, and sends it nothing about you or your
account. It is a separate project, not affiliated with KrosPlus.

![A match with KrosPlus: the opponent's hand at the top left, your pile at the right, and the number of cards in each hand](docs/images/header.jpg)

During a match, KrosPlus only shows what both players have already seen, never the opponent's hidden
cards. It sends nothing to the server, except the game's own command to create a card when you
confirm it in *Find decks*, and changes none of the game's
files except the two lists Unity reads at startup (see [How it works](docs/how-it-works.md)).
Replays run inside the game alone: no server, no change to your system.

> **Unofficial.** KrosPlus is not made or endorsed by Ankama. Modifying the game client may go
> against Ankama's terms of use; using it, on a ranked account or not, is your decision and your
> risk.

## Install

Download `krosplus` for your system from the [Releases](https://github.com/macabeus/KrosPlus/releases)
page (or [build it](docs/building.md)), quit Krosmaga, then:

```sh
krosplus install
```

It finds the game through the Ankama Launcher. If it does not, pass the folder:
`krosplus install --game-dir "/Applications/Ankama/Krosmaga"` (macOS) or
`krosplus install --game-dir "C:\Users\you\AppData\Local\Ankama\Games\krosmaga"` (Windows).

Start Krosmaga: the overlay appears in your matches. A game update (or a launcher repair) undoes
the install; `krosplus status` tells you, and `krosplus install` puts it back.

- **macOS:** the downloaded file is not signed. Make it runnable with
  `chmod +x krosplus-macos-arm64 && xattr -d com.apple.quarantine krosplus-macos-arm64`
  (use `-x64` on an Intel Mac).
- **Windows:** SmartScreen may warn about an unknown publisher: *More info → Run anyway*.

## Choose the features

In the game, open the menu (the gear at the top right) and choose **KROSPLUS**: an ON/OFF switch
per feature, in the menu or during a match. Or, from a terminal (the game may be running;
the change applies within two seconds):

```sh
krosplus list                          # the features and what each does
krosplus disable opponentPanel         # turn one off (or several)
krosplus enable all                    # turn everything back on
krosplus status                        # installed? which features are on?
```

Or open the same controls in your browser:

```sh
krosplus gui
```

| Key | In a match |
|---|---|
| F7 | Your pile (or click it) |
| F8 | Hide or show the opponent's hand tags, face-up cards and panel |

## Fix the game's sound (macOS)

A Krosmaga update sometimes leaves out `fmodstudio.bundle`, the plugin all of the game's audio
goes through, and the game is silent from then on. KrosPlus can put it back:

```sh
krosplus fix-sound
```

(or **Fix sound** in `krosplus gui`). The plugin is Ankama's, so KrosPlus does not ship it.
Instead, every time `krosplus` runs while the plugin is in place, it keeps a copy in
`~/Library/Application Support/KrosPlus`; `fix-sound` restores that copy. So run
`krosplus install` (or `status`) once while your sound works. Without a copy, `fix-sound` looks
for another Krosmaga copy on your Mac, or takes one you point it to:
`krosplus fix-sound --from "/path/to/backup/Krosmaga.app"`. The Ankama Launcher's *Repair* may
bring it back too.

`krosplus status` tells you when the plugin is missing, or when the game's log shows that the
last launch had no sound.

## Match history and replays

![The match history in the main menu: filters at the top, and buttons to replay or delete each match](docs/images/match-history.jpg)

In the main menu, the round-arrow button beside the settings button opens your match history:
date, mode, gods, opponent, result, turns and length of each match. Filter them by your god, the opponent's god, the result, the
mode or the opponent's name; the line below the table counts the matches found and your win rate in them. The bin beside a match deletes
it from your computer, after you confirm (there is no undo). **Decks** shows the deck you played and, of the
opponent's, the cards the match showed: the game never sends their whole deck.
For a draft it also shows the gods you drew, the cards you were offered at each pick, and the ones you took. **Replay** plays the match
again from your side, through the game's own spectator view: every card, move and attack as it
happened, and in the mulligan the cards you chose to replace, marked before they are swapped. A small player at
the top right pauses it (or press Space), changes the speed, hides or shows the opponent's known cards (the eye), or leaves; the game
menu's *Stop watching* leaves too. The overlay works in a replay as in the match: the opponent's
hand tags and known cards (the list of their hand comes when the mouse is on their card count), the hand sizes, and your pile (F7), counted from the deck you played
that match with. You stay connected (chat, friends) while you watch; your friends
see you in the menu as before.

![A replay: the bar at the top, and the opponent's cards face up in their hand](docs/images/replay.jpg)

The replay also goes over your plays, like the review of a chess match; it starts by itself. The offline bot
judges your mulligan and each of your turns by what you could know then, never by the hidden cards or by how it turned out: a chart shows your
chance to win over the match, with marks for mistakes (?), blunders (??), great (!) and brilliant (!!) plays. The arrows go a turn back or on, the first one back to the mulligan, and a click
on the line goes to that turn. Click a mark and the
replay goes there: you see the board as it was, then your play, and then a card with what you could play, the chance of each choice, why
the better one is better, and how much was luck. After a mistake the numbers on the board show the better choice. Hold the mouse over a choice to see its cards on the board: blue where a card is played, pink its target (row 1 is at the top left); in the mulligan, a round arrow on the cards to replace. When a card draws, rolls a die, shows a Dofus or does something random in the middle of your turn, the card shows the turn in steps: your choice, what the card told you, and your choice after that. The same card comes by itself when the replay passes a mark; **?** keeps it open for every turn, marked or not. The first review of a match takes a minute or two while you
watch, then it is saved. It judges as well as the bot plays, so take it as a second opinion. Only finished matches can be reviewed.

When a match of any kind ends, offline ones included, the result screen shows its numbers beside the
result (damage to Dofus, Dofus destroyed, minions lost, cards played, AP spent, your best attacker) and a **REPLAY**
button, which opens the replay after your rewards.

Matches are saved from the moment KrosPlus is installed. A match you rejoined after a disconnection
is kept for analysis but cannot be replayed.

The history is a SQLite file, `~/Library/Application Support/KrosPlus/matches.db` on macOS and
`%APPDATA%\KrosPlus\matches.db` on Windows. [docs/match-history.md](docs/match-history.md)
describes its tables, with example questions; from a terminal:

```sh
krosplus history                                    # your last matches
krosplus query "SELECT opponent_god, result, COUNT(*) FROM matches GROUP BY 1, 2"
krosplus query "SELECT value FROM meta WHERE key = 'about'"   # what the tables hold, for you or a coding agent
```

To review your play, [analysis/](analysis/README.md) has Python scripts (standard library only)
that write a readable turn-by-turn log of each match, your win rates by opponent god and by who
went first, and the turns where AP or cards were wasted:

```sh
python3 analysis/analyze.py
```

## Try decks without playing them

`krosplus sim` plays matches on your computer without the game, bot against bot, to compare decks and cards:

```sh
krosplus sim run match:latest --games 50                 # the deck you played last, against 23 decks
krosplus sim compare match:latest --swap "Persian=Nun"   # would this card be better than that one?
krosplus sim play new match:latest --vs cra_mid          # play it yourself against the bot
krosplus sim help                                        # everything else
```

It is an approximation: it ranks ideas, it does not predict your win rate.
[docs/simulator.md](docs/simulator.md) explains how to read the numbers and how to change the cards or the bot.

## Uninstall

```sh
krosplus uninstall
```

Your feature choices stay in `KrosPlus.json` beside the game, in case you install again, and your
match history stays in `matches.db` (delete it yourself if you want it gone).

## For coding agents

[AGENTS.md](AGENTS.md) lists the steps to install and configure KrosPlus from a terminal, with the
`--json` output to check each step, how to read the match history to help the player improve, and how to
test ideas with the simulator.

## Compatibility

Built for Krosmaga 1.17.7 (Unity 2022.3, Mono), for macOS and Windows. On Windows 11 the installer
finds the game, installs, updates and uninstalls, the overlay loads (`[KrosPlus] loaded` in the
log) and its settings and switches work; a whole match with the overlay has so far been played on
macOS only. Match history and replays have been checked on macOS (record, replay to the end,
pause, speed, leave, then play on); on Windows they use the system's `winsqlite3.dll` and are not
checked yet. Reports welcome.

## Credits

Rafuu made the 23 competitive decks of the offline matches and lets KrosPlus use them.

## License

[MIT](LICENSE). Krosmaga, its cards and art belong to Ankama. This repository holds none of the
game's files; the screenshots in `docs/images/` show the game only to illustrate KrosPlus.
