# How KrosPlus works

## Loading into the game

Krosmaga is a Unity 2022.3 game built with Mono, so its code is ordinary .NET assemblies in the
data folder's `Managed/` directory. `krosplus install` makes three changes there:

1. copies `KrosPlus.dll` into `Managed/`;
2. adds `"KrosPlus.dll"` (type 16, a user assembly) to `ScriptingAssemblies.json`, the list of
   assemblies Unity loads;
3. adds `KrosPlus.Bootstrap.Init` to `RuntimeInitializeOnLoads.json`, the methods Unity calls at
   startup.

None of Ankama's files are changed beyond those two lists, and the first install keeps a copy of
each (`*.krosplus-backup`). A game update or a launcher repair rewrites the lists, which unloads
KrosPlus until the next `krosplus install`. The game's log (macOS:
`~/Library/Logs/Ankama/Krosmaga/Player.log`, Windows:
`%USERPROFILE%\AppData\LocalLow\Ankama\Krosmaga\Player.log`) shows `[KrosPlus] loaded` when it
is active.

The Windows game is a 32-bit Mono build whose assemblies differ from the macOS ones; the same
`KrosPlus.dll`, compiled against the macOS assemblies, loads in both, since it binds to the
game's types by name.

The installer finds the game through the Ankama Launcher's records: `games.json` of Launcher 2
(`zaap2`), or `release.json` of the older launcher (`zaap`), then the usual install folders.
An IL2CPP build (with `GameAssembly.dll`) cannot load .NET assemblies; the installer refuses it.

## Watching the match

At startup KrosPlus wraps each executor in the game's `GameEventLogic.m_executors` (81 event
types). The wrapper looks at each event, then calls the game's own executor unchanged. Nothing is
sent to the server, and the game's handling of an event is the same with or without KrosPlus.

- **Your pile** is your deck list, minus the opening hand after the mulligan, minus every card that
  left the pile, plus every card put back into it. If the total differs from the game's own count,
  the panel says so.
- **The opponent's hand** is keyed by card instance id. Each card move names the card whose effect
  caused it, so a Curse from a Curse prism, a Jiji Hair from Jiji, an Orb from a NECRO minion or the
  Activated Lethal Trap from your Lethal Trap is known. `mod/src/Gifts.g.cs` lists the sources that always give the same card (any other source is
  named: "from Loot T4"), and what a card takes from its owner's deck when its text says so: Mumbow Meow Jumble's card is a Bow Meow, Hunter's a
  Minion, Classy Maskemane's are spells. A turn's own draw names no card; a draw caused by one is
  tagged with it, and a card the opponent draws from your deck (Goud Drawr) is tagged "your card".
  The table is generated from the card texts, the game's summon families and the match history: a
  label is kept only if every fetched card seen in the history fits it. Felinor's and
  Remus' cards follow from the throw that is the parent of the move: Felinor's die gives the Ecaflip
  Die on 1 and the Loaded Die on 2; Remus' coin gives the Crook Die on 1 and Cheating on 2 (the
  reverse of its card text, as every identified gift in the recordings shows). Three Orbs fusing into a Golden Orb,
  and two Golden Orbs into the Necronomigore, are followed too.
- **Cards put back into a deck** keep their instance id: a minion that crosses the border or
  charges goes to the bottom of its owner's deck, one sent back by Paws Off goes on top, and so do
  the Infinite cards Indie takes back from the discard pile (the version that "puts them on your
  deck"). Each move names its card, but not its place, so several cards from one Indie are shown
  as a set ("Phaerys or Jiji", even odds). The later draw of that card, hidden for the opponent,
  is named.
- **The AI note** reads `FightInfo.OpponentIsIA` and the match type (the hidden-AI ranked and
  unranked queues).

During a match, everything KrosPlus shows was public at some point: it never shows a hidden card.

What it knows about the current match is saved every second to `KrosPlus-match.txt` in the game's
persistent data folder, so a rejoin (after a disconnect or a restart) keeps the opponent's known
cards.

## Recording matches

The game reads every server message through one object, `OmgMain.Connection` (an
`OmgServerConnection`). Its frames register *message processors* on it; a processor returns true
when it took the message. KrosPlus registers one more that records the message and always returns
false, so it takes nothing away from the game. Messages no frame took are offered again on later
frames; the recorder remembers the objects it already saved.

What the game sends goes through the connection's codec (`m_codec`), which turns each message into
bytes. KrosPlus puts a wrapper around it that hands every message to the game's own codec
unchanged, and keeps a copy of one of them: the player's mulligan choice (`MulliganChoiceCmd`). The
copy is saved on the next frame, on the main thread, like the server's messages.

A match starts at `GameStartedEvent` (or `ReconnectionGlobalInfoEvent` on a rejoin) and ends ten
seconds after `GameFinishedEvent`, so the rank update that follows is in it. Each message is saved
as protobuf and as JSON, with its class name, time and turn. The executor wrapper above also saves every game
event, decoded, with the card names. Writes go through a background thread in small transactions
(SQLite in WAL mode), so the game never waits for the disk.

SQLite is the copy macOS (`/usr/lib/libsqlite3.dylib`) and Windows 10/11 (`winsqlite3.dll`)
already have; KrosPlus ships no native code. `mod/src/Sqlite.cs` is a small binding to it, shared
with the `krosplus history` and `query` commands. [Match history](match-history.md) describes the
tables.

## Replays

A replay plays the saved messages to the game itself, through its spectator mode, without any
server:

1. `ReplayConnection` is a subclass of `OmgServerConnection` with its own `Awake`, `Start` and
   `Update`, so Unity never runs the base ones: it does not make itself the game connection,
   creates no global frames, opens no socket and sends no heartbeat. Its codec and transport are
   replaced by stubs: whatever the game writes to it stays in memory.
2. KrosPlus sets `OmgMain.Connection` to it and goes to `ReplayFightState`, a `FightState` with
   `IsSpectator` set. The fight's frames are created on the replay connection. The real connection
   stays open beside it for chat and friends. The state reports the chat status it had in the menu,
   so nothing about the replay reaches the server.
3. The saved messages go to the frames one at a time, in order. The next one waits until the game
   has played the previous one (its sequencer queue is empty and no game event is executing),
   then for the time that separated them in the match, cut to 1.2 s. A message no frame takes yet
   (its frame is still loading) is offered again until one takes it. Speed and pause are
   `Time.timeScale`, so animations and waits follow them.
4. The replay ends with the match (the fight's end hook is replaced to go back to the main menu),
   on *Stop watching* (the `StopWatchingCmd` the client writes is seen by the stub codec), or if
   the game leaves the fight or the real connection drops. `OmgMain.Connection` is then the real
   connection again, before the next screen creates its frames.

The overlay follows a replay like a live match: the game runs the same events, and the replay is
watched from the recorded player's side. Two things differ. The pile is counted from the deck
saved with the match (`deck_cards`), not the one selected in the menu, and the tracker does not
write its state file, which keeps a live match's state for a reconnection.

Only the match's own messages are replayed: rank, quest, chat and reward messages are left out, and
the end-of-match result handlers are emptied, as for a spectator.

**Going to another moment** (`ReplayJump.cs`): the messages in between are played with `ScriptManager.Reconnection`
on, the game's own switch for catching up after a lost connection: its scripts then leave out what only shows and keep
what lasts. Two kinds of script do nothing in that mode although they last: moves (`PutInPlace` sets the minion down)
and blocked rows (their message is played as usual). The game cannot take back what it has shown, so to go back the
fight state starts again from the first message, on a new `ReplayConnection`, without passing the menu
(`ReplayRestart.cs`): only the board and the fight's screen are built again; sounds, scenery, card data and music stay
loaded, and there is no loading screen or entrance (the entrance may only be skipped once the new board's tiles are parked below it, or they stay there). If that fails, the game loads the match as usual. The game takes one
step per frame, and drawing takes most of a frame, so on the way only every tenth frame is drawn
(`OnDemandRendering`), and the game's cleaning up after each turn waits (`MemoryManager.Pause`). The game stops
an effect after 8 seconds of game time, which pass in an instant at this speed while a picture still loads, so that
limit is put off, and one frame may take at most 4 seconds of it (`Time.maximumDeltaTime`). The game makes a piece loose in
the scene and puts it on the board when its picture is loaded; one whose script was stopped before is removed
(`DropLoose`), or it would stay as numbers without a body. On arrival the board and the hands are compared with the game's own books, which do not depend on
scripts; if they differ, or if the way gets stuck, this match is played with all its animations instead, at 30 times
the speed. The mulligan is turn 0: the replay stops before the choice, once all cards are dealt, and compares only the tiles, as the hands are still empty. The log has a line for each jump. A picture of the board covers the way, muted, and fades into the new board.

**Hidden cards in replays** (`ReplayHidden.cs`): a card keeps its instance id all match, so a card
the opponent plays or reveals later is known from the moment they hold it. A card made during the match
(a Loot, a Curse, an Orb) moves out of the hand without a name, so its play names it. Some saved messages also
name a hidden card, and at times the pile. A replay shows these cards face up in the hand and in gold
in the opponent panel. Cards never revealed stay hidden. The bar's **HIDE CARDS** button turns
them off, to watch without knowing. It reads only the saved match, through the
replay's start, and only a match that has a result; outside a replay it holds nothing. Keep it so:
the same during a match would be cheating.

**The end of a match** (`MatchEnd.cs`): when the game shows its result screen, the match's numbers appear beside it,
counted from the messages just saved (`sim/Review/MatchStats.cs`). **REPLAY** presses the screen's own
*Continue*, so rewards and quests show as always, and starts the replay from the main menu.

**The match review** (`ReviewRunner.cs`, `ReviewUI.cs`; the judging is in `sim/Review`, see
[The simulator](simulator.md#the-match-review)): starts with the replay, runs on up to four low-priority threads while it
goes on, and is saved in the history. In the game's Mono every new object takes a lock that all threads share and
`Vector<T>` is not accelerated (`Vector4` is), so the simulator uses its look-ahead copies again (`Game.Borrow`) and `Net` has a
path for each; measure changes to them there and not on .NET. It reads only finished matches from the file, and stops when a match
starts. The numbers on the board are placed with the game's own cell positions, which also turn the board for the second player.

## The UI

The replay button is a copy of the game's settings button in the top bar (frame, hover and press
pictures, click sound), with KrosPlus' icon, drawn at startup, in place of the gear. The history
table and the replay player reuse the parts of the game's confirmation popup (`PopupInfoUI`, loaded
from the game's resources as the game does): its framed window, its blue and pink buttons, and its
fonts (Bernard MT Condensed for titles, Roboto Condensed for text). Copies keep the game's look,
animations and sounds; the game's other scripts are removed from them and their saved click
handlers switched off, so they only do what KrosPlus asks.

The bin on each history row asks first, in a window built from the same popup parts, drawn over the
table (the game's own popup would open under KrosPlus' window). Deleting removes the match's rows
from `matches`, `messages` and `events` in one transaction.

The settings item in the game's menu (the gear) is a copy of its SETTINGS button, placed under it;
the copy keeps the game's text component but not its translator, which would write SETTINGS back.
The game only switches its own buttons on and off by state, so the item shows in the main menu and
in matches alike. Its window is built like the history table, with one row per feature: the rows
take the light blue the game's options use under the pointer, and the switch is the popup's blue
button (ON) or pink one (OFF). While the settings window or the history table is open, Esc closes
it and nothing else: KrosPlus registers with the game's own shortcut handler, which offers a key to
the newest handler first, as the game's dropdowns do, so the game's menu does not open behind it.

The game's version at the bottom left of the loading and login screens is the game's `Version`
component, which writes the version into its text once. KrosPlus finds those labels (once a second)
and adds its own version: `1.17.7.310648 · KrosPlus: 0.7.0`. It shows whichever features are on,
so it also tells that KrosPlus loaded.

The match history's filters (`HistoryFilters.cs`) are copies of the card collection's god dropdown and
search field, from the bundle the game loads for that screen (`ui/menus/cardcollectionui`). KrosPlus
loads it the first time the history opens and keeps it loaded. If a game update moves those parts, the
history still opens, without filters, and the log says so.

## The sound fix (macOS)

Krosmaga plays all of its audio through FMOD, loaded from `Krosmaga.app/Contents/PlugIns/fmodstudio.bundle`.
Some updates by the launcher have left that bundle out; the game then logs
`could not load library ... fmodstudio` at startup and stays silent. The game's sound files
(`StreamingAssets/FMODBanks`) are still there, so putting the bundle back is enough.

Every `krosplus` command that finds the game with the plugin in place keeps a copy of it in
`~/Library/Application Support/KrosPlus/fmodstudio.bundle` (replaced when an update changes the
plugin), with the game version it came from. `krosplus fix-sound` restores, in order of
preference: a bundle given with `--from`, that copy, or another Krosmaga.app's bundle found by
Spotlight. Bundles of other games are never used: their FMOD version may differ. The copy keeps
the files' permissions and the bundle's code signature.

## Settings

`KrosPlus.json` beside `KrosPlus.dll`:

```json
{
  "features": {
    "cardTracker": true,
    "opponentHand": true,
    "opponentPanel": true,
    "opponentInfo": true,
    "history": true
  }
}
```

The mod reads it again whenever it changes (checked every two seconds); the settings window in the game writes it. A
missing key means on.

## The decks of a saved match

*Decks* in the match history (`mod/src/MatchDecks.cs`) shows the player's deck as saved with the match
(`matches.deck_cards`), and the opponent's from the view `match_cards` ([Match history](match-history.md)), worked out from the saved
`CardMoved` events, since the game never sends it. A card keeps its instance number all match: one whose first move is out of a pile or a hand was in
that deck, and one made during the match first comes from nowhere or from the board. The same rule applied to
the player's own side gave no card outside the saved deck in 148 matches. A ranked match shows about 17 of the
opponent's 45 cards.

For a draft, *Draft picks* shows the gods drawn, and the cards offered and taken. The server sends the whole draft at each step
(`DraftStateEvent`): the deck so far, in the order it was picked, and the eight cards on offer.
`mod/src/DraftHistory.cs` saves the offers, and marks as taken the three cards the deck gained since.

## The deck browser

*Find decks* reads krosmaga.tools the way its own pages do (`mod/src/DeckSite.cs`): one request for the
headers of every public deck when the window opens (kept for ten minutes), then the cards of each deck
as it comes into view, three at a time at most, kept until the game closes. Ordering by the cards you own
needs every deck's cards, so it asks for one god at a time. The *Contains card* filter (`mod/src/DeckContains.cs`) is the
site's own card search: one request each time the chosen cards change, answered with the decks that have
all of them. The site's address is not a documented
service: if it changes, the window says that the site could not be reached and nothing else is affected.

The site's card ids are the game's own card ids, shared by the normal and foil prints; KrosPlus takes the
prints you own, foil first, checks each card with the game's deck rules, and opens the game's editor with
the result (`mod/src/DeckBrowser.cs`), as *Duplicate* does. The deck reaches the server only through the
editor's own *Save*.

**Creating missing cards** (`mod/src/DeckBuying.cs`) is the one thing KrosPlus sends to the server. It is
the command of the game's own *Create* button (`BuyCardCmd`), under the game's own rule for what can be
created (`CanBeCrafted`) and at its prices, and only after a confirmation that gives the total and what is
left. Copies are asked for one at a time, each once the server has added the last one to the collection.
If ten seconds pass without an answer it stops and never repeats the request, so that no card is paid
for twice; leaving the deck's page stops the rest too. Rewards cannot be created, and are
marked as such.

A deck's page is made of the rows of the game's deck editor (`DeckCard`) and, on hover, the game's own card
(`mod/src/DeckCards.cs`). The three versions of an Infinite character are different cards, most with the same
name; their stars are the card's place in its group of variants (`CardVariantAsset`), as the game itself
chooses the card's front. The older table of evolving cards (`EvolutiveCardAsset`) is empty in today's game.
