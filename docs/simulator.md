# The simulator

`sim/` plays Krosmaga matches without the game: the board, the turns, the AP and prisms, more than 800 cards with
their effects, and a bot that can play any deck. It is plain C# with no dependency, compiled into both
programs:

- **the mod** plays the *OFFLINE* matches of the Play screen with it, inside the game, against the bot;
- **`krosplus sim`** plays matches in a terminal: bot against bot by the hundred, or you against the bot,
  one command at a time. No game is needed, and nothing is sent anywhere.

It was written to answer questions such as *is this card better than that one in my deck?* without
playing two hundred ladder matches.

## Measuring a deck

```sh
krosplus sim decks                                      # what can be played
krosplus sim run match:latest --games 50                # your last deck against the 23 built-in decks
krosplus sim compare match:latest --swap "Persian=Nun"  # is it better with that card changed?
krosplus sim compare iop_tofu --policy curse_policy=asap --vs cra_mid,xelor_rollback   # or played another way?
krosplus sim game iop_tofu --vs cra_mid --seed 12 --decisions                 # read one match, and why
```

`krosplus sim help` lists every command and option. Add `--json` to any of them for one JSON object on
stdout; a failure exits with 1 and prints `{"ok": false, "error": "..."}`.

A deck can be a built-in key, `match:<id>` or `match:latest` (from the [match history](match-history.md)),
`saved:<name>` (a deck of your account, as of the last login) or a JSON file, the same shape as
`krosplus sim deck <deck> --json` prints:

```json
{"name": "Mine", "god": "Ecaflip", "cards": {"Shesearch": 3, "Jiji": 1}, "policy": {"aggression": 1.2}}
```

### A smarter, slower bot

By default the bot looks one card ahead, which is quick enough for hundreds of matches. With `--policy think=60` (and
`--vs-policy think=60` for the opponent) it plans whole turns: it searches sequences of plays, then plays the best ones
forward some turns against guesses of what it cannot see, and keeps the one that ends best. It won 82% (± 9) of its
matches against the quick bot with the same decks, and takes some 50 times longer. `sim policy` lists the settings (`think`, `beam`,
`lines`, `horizon`, `scale`, `judged_by`, `wide`, `ideas`, `sooner`, `reply`). `sim game --decisions` then prints the sequences it compared and how often each won.

The opponent of an offline match (`offline` in the arena) thinks the same way, but a small neural network (`sim/Net.cs`) judges the
positions, ranks a wide list of turns before the playouts, and picks the plays inside them. The first one won 62.4% (60 to 65) of 1,000
matches against `thinker`, with the same decks and in the same time; the second won 54.2% (52 to 56) of
1,600 against the first, and the present one 54.2% (51 to 57) of 800 against the second.

- It learned from who won more than 300,000 matches of bot against bot, and from positions that the bot only imagined while it chose a play,
  with the chance to win found by playing two turns on. In those matches a deck also wins because bots play it well; people may
  not agree. So each deck's worth was learned apart and left out: the network only says how good a position is.
- It counts everything as open, so it only ever looks at imagined matches, where the hidden cards are guesses.
- Its weights are `sim/judge.net`. A card that it never saw counts as an unknown one until it is trained again; change
  `NetInput` or the inputs of `Judge`, and it must be trained again too.

The planner decides on a whole turn at once and keeps to it. It thinks again only when the match does not look as it expected,
for example after a drawn card or a die, so a turn of many cards gets as much thought as a short one. It also looks once more before it
ends the turn: action points may be left that no compared line had a use for. For a card that points at a cell it tries
some of every sort: cells its own minions will walk over, cells nobody will, and cells an enemy will.
A card's `Hint.Pointless` names plays that nothing would come of, such as a harmful Glyph with no enemy around it: the bot keeps the card
while its hand has room.
When it is all but lost (under 4%), the chances of its lines differ only by noise: it then takes the line with the best board.
Of the same plays in another order it keeps the order that ends best, and it plays its Curses as early as it can: one may win at once
or show a Dofus. A win counts a little less for every turn it takes (`sooner`), so it does not put off a likely one. Both judges count
a minion with Gangreed only by the life it will have left at the Dofus ahead.

**What makes it stronger, and what does not.** Each line is the bot with the change against the same bot without it:

| Change | Won | Matches |
|---|---|---|
| twice the thinking (`think=128,beam=12,lines=24,wide=100`): used now | 55% (52 to 58) | 960 |
| a network two thirds larger, trained on the same matches: no better, and slower | 54% (51 to 57), as the present one | 800 |
| four times the thinking against twice: nothing clear for twice the wait | 52% (48 to 55) | 560 |
| one more look before the turn ends (used now: no stronger, but it wastes fewer action points) | 50% (48 to 53) | 960 |
| looking 4 turns ahead instead of 2, with the rush and combo decks | 50% (45 to 55) | 320 |
| attacking more (`aggression=2`), with the rush and combo decks | 51% (47 to 55) | 480 |
| a network of its own for each kind of deck (rush, midrange, control, combo) | 50% (47 to 54) | 640 |
| a deck's combos always among the turns it compares, with the combo decks | 49% (46 to 52) | 478 |
| cards saved until those they go with arrive | 48% (46 to 51) | 480 |

**Every deck has a style.** A bot that only looks for the best chance plays all decks much alike. So a deck's policy can add a
little to the chance of a line for each life it takes from the enemy Dofus (`push`), take a little off for each life its own
Dofus lose (`guard`), or add for each card kept (`hoard`). The aggressive built-in decks have `push` 0.008 or 0.012, the cautious ones
`guard` 0.015 or 0.03, and the combo decks none. It costs no strength: with their styles the decks won 51.9% (50 to 54) of 960
matches against the same decks without. The aggressive ones took up to a third more Dofus life in their first 7 turns, and most of the
cautious ones lost less. Twice these values is too much: 45.5% (43 to 48) of 800.

**The starting hand** goes by cost, which is hard to beat. Rules of its own were tried for 20 of the built-in decks, after what Rafuu
tells about them, in thousands of quick matches each; `sim/StartingHand.cs` keeps the two that clearly helped: Rollback Xelor with Ghouls
(+2.3 points, 1.3 to 3.3) and Midrange Tofu Iop (+1.1, 0.2 to 1.9, in matches played after it was chosen).

Use the quick bot to compare decks, and the thinking one to check a surprising result or to practise in `sim play`.

### Which bot plays better? The arena

```sh
krosplus sim arena thinker quick                        # 200 pairs of matches
krosplus sim arena thinker:horizon=6 thinker --test 3   # play until it is clear whether that is 3 points better
krosplus sim arena thinker quick rusher defender --pairs 60   # a rating for each
krosplus sim arena thinker+hand thinker                 # what would seeing the other hand be worth?
krosplus sim arena thinker quick --pair 17              # read both matches of a pair, and what the bots thought
```

`run` and `compare` measure decks; `arena` measures how well a bot plays. It is made so that a small gain can be told
from luck:

- **Matches come in pairs.** Both have the same decks, shuffles and seats, and the bots change sides, so good cards help
  both alike. A bot against itself wins exactly 50%. The interval counts pairs, not matches.
- **Every god plays as often**, whatever its number of built-in decks. `matches with` shows where a bot does worse; ten
  gods make ten chances for a false alarm, so test a suspect again with `--decks` and another `--seed`.
- **A bot cannot peek.** It never gets the match, only `Game.SeenBy`: the other hand and deck are blank, and what is
  hidden is dealt again. Tests change everything hidden and check that no bot decides otherwise. All matches of `krosplus sim`,
  and those in the game, are played like this.
- **It does not know the deck it meets.** The thinkers guess the other deck from the built-in ones; the very deck they
  face is taken out, unless `--known-decks`.
- **`--test <points>`** is the sequential test that chess engines use (SPRT). It stops as soon as the result is clear, and
  is wrong about 1 time in 20: it calls a bot "better" that is no better, or misses one that is that many points better.
  For a gain between 0 and that number it may say either. Do not stop by hand when the interval looks good: that finds false winners.
- **Compare bots that take as long.** `thinking per decision` tells; measure it with nothing else running.

A bot is a base with settings (`sim policy` lists them), as `thinker:beam=10,lines=20`. Each deck brings its own policy, which these
change. `rusher` and `defender` are attackers: they play one-sidedly to find weaknesses that a fight between similar bots
does not show. To try a change in the code, put it behind a new setting in `Policy`, and let the bot meet itself with and without.

### How do the built-in decks play?

```sh
krosplus sim styles --games 506                         # every deck against every other, once with each going first
```

Both sides are played by the bot of an offline match. For each deck: how much life it takes from the enemy Dofus in its
first 7 turns (this orders the decks from cautious to aggressive), how often it wins, how long its matches are, which
cards damage the Dofus, which it plays whenever it draws them, and which two it plays in the same turn more often than
chance would. The game shows this in the *STATS* tab of a deck, from `sim/DeckStyles.g.cs`. **Measure again when
the bot, a built-in deck or its policy changes**; about 2,000 matches make the numbers steady. One process uses the processor
badly here, so start several, each with its own seed, and add up what they write:

```sh
for k in 1 2 3 4 5 6 7 8; do krosplus sim styles --games 253 --jobs 1 --seed ${k}0000 --out part$k.json & done; wait
krosplus sim styles part*.json --out sim/DeckStyles.g.cs
```

### Reading the numbers

- **Cards that share a name are told apart by their stars**, as the game shows them: `Adamai#1` (4 AP), `Adamai#2` (6 AP)
  and `Adamai#3` (8 AP). `Adamai` alone is refused, with the three to choose from; only `--swap "Adamai=..."` takes it, for
  the one in the deck. A character whose levels have different names (`Cowardly Maskemane`, `Classy Maskemane`) needs no number.
  Decks taken from a match or from the game keep their levels. The few cards without stars that share a name with another one, such as tokens, are
  `Drhellzerker@314`: the number is a trading card id. The table is in `sim/Cards/Levels.cs`.
- **Seeds are in a reserve beside the hand**, 10 at most, as in the game: `seeds` in the state of `sim play`,
  `play Seed` among its actions.
- **The seed decides everything.** The same decks, seed and settings give the same match, on every
  computer. To look into match 57 of a run, use `sim game` with its seed.
- **Look at the interval, not the percentage.** 100 matches leave about 10 points of doubt each way,
  400 about 5. `run` prints the 95% interval.
- **Compare decks with `compare`**, not with two `run`s: both decks meet the same opponents with the same
  seeds, so less of the difference is luck. One changed card is often worth a point or two: that takes
  thousands of pairs to see. "No clear difference" means exactly that, not "equal".
- **Trying many swaps finds false winners.** Out of twenty useless swaps, one looks good at 95%. Check a
  winner again with another `--seed`.
- **`win drawn` and `not drawn`** compare matches where the card was drawn with those where it was not.
  A card that wins when drawn late in long matches is not better for it: use `compare` to decide.
- **It ranks ideas; it does not predict your win rate.** One bot plays every deck and never gives up. Against 121 recorded ranked matches, bot matches came out alike in length (13.4
  turns against 14.2 for those played to the last Dofus), cards per turn, AP spent and Dofus damage, but
  not in the win rate against each god.

### How close it is to the real game

`krosplus sim check` plays the matches of your own history again, one recorded play or end of turn at a time, and lists
where the simulator ends up elsewhere than the server did. On the author's 222 matches all 17,497 steps come out
exactly as recorded. A name (`--card`) or match ids narrow it down, and `--verbose` shows each difference. Luck and
hidden cards are taken from the recording where it shows them. This checks only cards that were played in those
matches: every collectible card was played at least once, but some star levels never were and follow their text, and comments with
"from the card alone" in `sim/Cards/` mark them. Every card of the game has an effect; after a game update,
`krosplus sim cards --missing` lists new ones that do not.

It also checks what the game would *show*. For each step the same code that runs an offline match writes its messages
(the events the game animates), and they are compared with the ones the server sent: what happens, in which order, and
what stands under what. On the same matches 99.6% of the steps have exactly the server's messages; in about half of the others
only the order or the grouping differs. In `--verbose`, a line with `-` was sent only by the server, one with `+` only by
the simulator. The costs shown on the player's cards are compared too, on a line of their own.
A step whose board differs is not compared either.
The same messages do not prove that the game shows them well: look at it in an offline match.

`sim deck` and `sim cards` say when a card's effect is not simulated: such a card is played as its cost
and stats alone. `run` and `compare` repeat it as a note.

## The match review

`krosplus sim review [latest|match ids]` judges the plays of a recorded match; a replay shows the same
in the game. The code is in `sim/Review`:

1. `Recording` plays the match again from its messages (`sim check` uses it too) and cuts it into
   decisions: a turn, or a part of one when a play showed something new (a drawn card, a die, a Dofus).
2. `Planner.Review` looks for the best ideas as the offline bot does, and plays up to five of them and
   what you did in the same 48 (when it matters 96) guesses of what was hidden. The guesses do not depend
   on the real hidden cards, the real Dofus or the real order of your deck; a test holds it to that.
   The opponent's cards are dealt from decks of their god that fit what was seen so far: the built-in ones, and those of the ranked
   opponents in your match history (never the one of the match itself; what was not seen of a deck is filled with what others of that god
   played; `sim/Review/MetDecks.cs`). Over 163 ranked matches, 77% of the cards that opponents still played were held possible so, and 47% with the built-in
   decks alone. So a review made again much later may differ a little.
3. A difference of 4 points or more gets a second look: both plays again, in 48 to 112 new guesses, until the answer
   is clear, and now both sides think about every one of the next three turns; then the network judges. Its chances replace those of the first look.
   Only a difference of more than 2.5 standard errors, and as large as the table says, gets a mark; else it is "too close to call" (`=`).

The mulligan comes first, as turn 0 (`Planner.Mulligan.cs`): all the ways to replace the three cards, up to 8, in the same imagined
matches. The own deck is known, the opponent's is guessed as above and they replace as the bot does. Both sides are played on by the bots
of the second look for 4 turns, and for 8 when a difference may deserve a mark; then the network judges. Over 24 recorded mulligans, all choices played
250 times to the end, what one card is worth correlates 0.86 with the look at 4 turns and 0.97 at 8, sampling noise taken out. Most choices
differ by a few points only. A mark asks for more than in a turn, 8 points for `?` and 14 for `??`: choices marked at 6 cost 4.6 points to the end where the look
said 7.5. The luck shown is that of the cards that came, the second player's additional card included.

| Mark | When (in a turn) |
|---|---|
| `??` blunder, `?` mistake | 10 points or more, 6 to 10 points below the best idea |
| `!!` brilliant | 6 points or more above all the bot found |
| `!` great | as good as the best idea, and every other idea 10 points or more worse |

The reason given is counted, not guessed: what differed by the end of the next turn in those simulated matches
(`Facts`). A turn is judged in steps: each play that told the player something new ends one. That is a drawn card, a die, a shown Dofus, or
anything that luck decided: `Recording.ByLuck` plays the card again with other dice, and if the board or the hand comes out
otherwise, it was luck (Green Larva's row, Nomekop Wodly's cats, but not Celestial Moogrr's Moogrroons, always the same). No list of
cards is needed for that; `Learned` has one only for the words. Luck is what a draw, a die or a card effect was worth against the average of all that could
have come, the dice thrown as either turn ends included (Arty Romi, or the Comen Goe that dies in a fight: the same
end of turn is played with the dice that fell and with others). Both sides are played on by the bots for 4 turns, in the same guesses of what is
hidden; the network alone sees no plan (Psychopath Maskemane against a deck of 3 cards: -1 by the network, +28 played on, and it won). A plan may need
longer: when a look 8 turns ahead seems to say something else, by 10 points or more, it is asked again in new guesses and counts if it clearly still does.
It rarely does (1 of 141 draws and plays), so only 6 of the 20 guesses look that far at first. Over 136 recorded
draws played to the end, a draw's luck is off by 3 to 4 points. The luck is worked out after all the marks. A step before such news is judged with the best plan for the rest of the turn,
searched like the bot's own lines: a plan that begins with what was played is not a better idea. Praise compares with another idea that got the same
search for its best plan: without it, 27 of 97 `!!` only praised the better rest of the turn. The chances are those of bot against bot, and
an idea the bot does not find is not missed by it: a mark is a reason to look, not a proof.

Passed early turns were checked apart (190 in ranked matches, 8 marked): the marks said 8.9 points, 400 matches to the end each 8.7. To skip turns 1 and 2
is no mistake as such: against Cra it costs about nothing, against other gods about 4 points.

In the game's Mono every new object waits for one lock that all threads share. So the look-aheads use the objects of finished ones again
(`Game.Borrow`/`Return`, `Minion.Renew`, the constant bonuses in `Given`): nothing of a borrowed board may be kept after `Return`, and a new field
must be reset in `Game.Forget` or filled in `Lend`; `SimPoolTests` goes over every field. A review takes about 10 to 20 seconds on 4 threads; more threads do not help.

How good are the marks? 200 decisions of ranked matches, most of them near a mark, were also played 96 times to the end by a stronger bot.
Of the 86 marks among them one was clearly wrong; a `??` cost 13 points on average there, a `?` 7. Two in three of the losses of 8 points or more
got a mark; but such a result is itself only sure to about 10 points, so many of the others are luck of the check. Reviewed again with other luck, three marks in four come back; those near a limit may not.

And for every god? 2,116 matches between bots with the 23 built-in decks (strong, quick, and one that errs on purpose) were reviewed: 1.6 to 2.1 error
marks per match whatever the god. Of 427 of these marks played 128 times to the end, two were clearly wrong; a `??` cost 19 points (20 shown), a `?` 8 (8 shown),
with no god standing out. Praise in the middle of a turn: `!!` 13 (15 shown), `!` 19 (18 shown).

## Playing against the bot in the terminal

```sh
krosplus sim play new match:latest --vs cra_mid --id m1
krosplus sim play mulligan m1 0,2
krosplus sim play show m1
krosplus sim play act m1 "play Shesearch 8,2" --end
```

`show` gives what a player would see, never the bot's hand or its hidden Dofus. The board is 10 columns by
5 rows, written `column,row`; the first player's Dofus are on column 0 and its minions walk right, the
second player's are on column 9 and walk left. If a card asks for a choice, the match waits for
`play choose`. The matches are in the folder `sim` beside the match history, as the two decks, the seed and
your moves: each command plays the match again from the start. (So the file holds what is hidden in the
match. Reading it is cheating at solitaire.)

## Changing it

```
sim/Game.cs, Game.Effects.cs   the rules, and what a card's effect can call (deal damage, summon, draw...)
sim/CardDef.cs                 what a card can define: its stats and one function per moment
sim/Cards/*.cs                 the cards
sim/CardTable.g.cs             names, ids and stats of all the game's cards, for those not in Cards/
sim/Decks.Rafuu.cs             the built-in decks, by Rafuu, and how the bot plays each
sim/DeckStyle.cs               how each of them plays, as measured (DeckStyles.g.cs, by `sim styles`)
sim/Game.Aims.cs               what each card may be played on, by the game's own numbers
sim/Runner.cs                  the referee, what a player may see (SeenBy), and IPlayer for a player of your own
sim/Bot.cs                     the quick bot and its Policy
sim/Planner.cs                 the thinking bot
sim/Judge.cs                   what both look at in a position; JudgeWeights.g.cs says how much it counts
sim/Net.cs, NetInput.cs        the neural judge and what it reads of a position; its weights are judge.net
sim/Live/                      a match told as the messages the game's client expects (offline matches)
cli/src/Sim/                   krosplus sim
```

From the repository, `dotnet run --project cli -c Release -- sim ...` runs the command with your changes. For
experiments the command line does not cover, call the classes from a small program or a test:

```csharp
var game = new Game(Deck.Find("iop_tofu").Cards, Deck.Find("cra_mid").Cards, seed: 7);
Runner.Play(game, new Bot(new Policy { Aggression = 1.4 }), new MyPlayer(), check: true);
Console.WriteLine(game.LogText());
```

`Registry.Add(new CardSet { ... })` adds cards, or replaces some, without touching `Cards/`.

**A card** is a `CardDef` with the functions it needs, for example:

```csharp
new CardDef("Will Skass", 2, 2, 1) { God = "Ecaflip", Tags = { "ecaflip" }, OnPlay = WillSkass,
                                     Hint = new Hint { Order = 85, Value = WillSkassValue } }
```

`Hint` tells the bot what the look-ahead cannot see: play it early or late in a turn, keep it for a combo.
A comment such as `m38 t4` names the evidence: turn 4 of the 38th recorded match of the author. Those
matches are not in the repository, but the comment says that the behaviour was seen, not guessed. The
`Notes` at the end of each file list what is simplified or assumed; `sim cards <name>` prints them.

A card can point at one or two places. The second one of a spell goes through `game.SecondMinion` or
`game.SecondPlace`: they use what the player clicked, choose for the bot, and tell the client, whose
animation needs both places.

Keep three things true, and `dotnet test cli.tests` checks them: the same seed gives the same match (take
every random number from `game.Rng`, and never let the order of a `HashSet` or a `Dictionary` decide
anything); the match never breaks its own invariants; and in a live match the client's picture is always
the simulator's.

No card text belongs in this repository, since it is Ankama's: `sim cards` reads it from your own match history
file, where the mod puts it.

## Offline matches in the game

*OFFLINE* on the Play screen, above *TRAINING*, opens a second page with the opponent's god and deck, on
two tabs: *Built-in decks* (with the game's starter deck), where it opens, and *My decks*. *VIEW DECK*
shows the cards of the chosen one, in the window of the match history's decks, and in a second tab, *STATS*, how it
plays (`mod/src/DeckStats.cs`): only what was measured, so your own decks have just their costs there. The chosen deck's style
and difficulty also stand beside the button, and its name and style under the opponent's name while the match loads
and when you point at that name. *RANDOM*, a cell among the gods, draws one of the built-in decks as the match starts;
neither its name nor its style is shown then. The match is the game's own fight screen
(`mod/src/OfflineMenu.cs`, `mod/src/OfflineRandom.cs`, `mod/src/Offline.cs`):

- As in a [replay](how-it-works.md#replays), the game is given a connection with no socket behind it. What the
  game sends (play a card, end the turn) goes to a `LiveMatch` in a thread of its own, and the messages that
  it answers are handed to the game. Nothing of the match reaches Ankama's server.
- So there is no reward, quest or rank. The match is saved in the match history as `game_type` `Offline`, with a
  replay and a review like the others; `sim check` leaves it out, as the server had no part in it. You must still be
  logged in: the game does not reach the Play screen otherwise.
- The game drops a whole message when one field that it insists on is missing, a 0 included. `sim/Live/Needs.cs` lists them for
  every event, and the tests check it.
- The bot decides on a copy of the match (`Game.SeenBy`) where your hand and deck are blank and your hidden Dofus are
  dealt again. It does not know your cards; it guesses them from the decks of your god.
- It is the thinking bot with the neural judge: about a second and a half for most turns on a fast computer. It aims at four at most, but a turn in which it
  thinks again several times takes longer (6.6 seconds were seen).
- Before a match with cards whose effect is not simulated, the game names them and asks.
- The match's log is written to the game's `Player.log` once it ends: as you saw it, then as the bot thought. The second part
  has its hand, how long it thought, the lines it compared with their chances, and what it could still have played when it ended a turn (`sim/Live/Diary.cs`).
