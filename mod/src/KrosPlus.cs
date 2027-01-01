// KrosPlus: a match overlay for the Krosmaga client.
//
// Loaded by Unity at startup through RuntimeInitializeOnLoads.json (the krosplus installer adds
// it); it does not change any of the game's own assemblies. It only reads what the client already
// shows. Each feature can be turned off (Settings.cs; in game, the gear menu's KROSPLUS item):
//
//  * Click your draw pile (or press F7): the cards still in it, from your deck list minus every
//    card that left the pile, and the chance that the next card is a minion or a spell.
//  * Over the opponent's hand: a tag on each face-down card saying what is publicly known about
//    it: a Curse taken from a Curse prism, a card you saw return to their hand, or the turn it
//    was drawn. The server never sends the opponent's drawn cards, so those stay unknown.
//    Press F8 to hide or show the tags.
//  * Minions put back into a deck: a minion that crosses the border (or charges into a Dofus)
//    goes to the bottom of its owner's deck, Paws Off (or Indie, from the discard pile) puts it
//    on top. Both piles list them, and the opponent's later draw of one is known (the card keeps
//    its instance).
//  * A note beside the opponent's name when it is the AI, hidden AI matches included, and the
//    number of cards in each hand, beside it.
//  * Match history and replays (History.cs, Replay.cs, ReplayUI.cs): every match is saved in a
//    SQLite file on this computer and can be watched again from the main menu.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Ankama.OMG.Games.Common;
using Ankama.OMG.Games.Data.Events;
using Ankama.OMG.Games.GamesDraftPublicProtocol;
using Assets.Code.Game.Events;
using Assets.Code.Game.Main;
using com.ankama.omg.data;
using UnityEngine;
using UnityEngine.EventSystems;

namespace KrosPlus
{
    public static class Bootstrap
    {
        static bool started;

        // Called by Unity after the first scene loads (RuntimeInitializeOnLoads.json).
        public static void Init()
        {
            if (started) return;
            started = true;
            try
            {
                var go = new GameObject("KrosPlus");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<Overlay>();
                go.AddComponent<ReplayUI>(); go.AddComponent<OfflineUI>();
                Debug.Log("[KrosPlus] loaded");
            }
            catch (Exception e)
            {
                Debug.LogError("[KrosPlus] failed to start: " + e);
            }
        }
    }

    // Wraps one of the game's event executors: tells the tracker about the event, then lets the
    // game's executor do exactly what it did before.
    sealed class ObservingExecutor : IEventExecutor
    {
        readonly IEventExecutor inner;
        public ObservingExecutor(IEventExecutor inner) { this.inner = inner; }
        public IEventExecutor Inner => inner;

        public void ExecuteImmediate(GameEvent evt, GameEvent parent)
        {
            try { Recorder.OnGameEvent(evt, parent); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] record event: " + e.Message); }
            try { Tracker.Observe(evt, parent); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] observe: " + e.Message); }
            try { ReplayHidden.Observe(evt, parent); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] replay hidden cards: " + e.Message); }
            inner.ExecuteImmediate(evt, parent);
        }
        public void StopImmediate(GameEvent evt, GameEvent parent) => inner.StopImmediate(evt, parent);
        public ScriptContext CreateScriptContext(GameEvent evt) => inner.CreateScriptContext(evt);
        public System.Collections.IEnumerator Execute(GameEvent evt, GameEvent parent) => inner.Execute(evt, parent);
        public System.Collections.IEnumerator Stop(GameEvent evt, GameEvent parent) => inner.Stop(evt, parent);
    }

    // A deck as the tracker needs it: the god and one trading card id per copy.
    public sealed class DeckCards
    {
        public int God = -1;
        public string Name, Id;    // of a deck from the collection; a drafted deck has no id
        public readonly List<uint> Cards = new List<uint>();

        public static DeckCards From(Deck deck)
        {
            if (deck == null) return null;
            var d = new DeckCards { God = (int)deck.God, Name = deck.Name, Id = deck.Id.Value.ToString() };
            foreach (var g in deck.CardGuids) d.Cards.Add((uint)g);
            return d;
        }
    }

    sealed class HandTag
    {
        public string Label;
        public bool Known;     // the exact card is known
        public bool Curse;
        public TradingCardAsset Asset;   // set when the exact card is known: drawn face up in the hand
        public bool Gone;                // left the hand (the view may still be animating out)
        public uint Source;              // public card whose effect put it there (prism, Jiji...), 0 if none
    }

    static class Tracker
    {
        const uint CursePrism = 589, CurseCard = 1565;

        public static FightInfo Fight;               // the match these numbers belong to
        public static DeckCards DeckList;            // your deck as you chose it (a replay: the match's saved deck)
        public static bool Approximate;              // rejoined match: built from a partial history
        public static bool Restored;                 // rejoined match: history reloaded from the save file
        public static bool Dirty;                    // changed since the last save

        // Your pile: changes seen in events, by card (CardDataId).
        public static readonly Dictionary<string, int> PileDelta = new Dictionary<string, int>();
        public static int UnknownLeft, UnknownAdded;
        // Where each of your card instances was first seen moving from.
        public static readonly Dictionary<int, CardLocation> FirstMoveFrom = new Dictionary<int, CardLocation>();

        // Opponent hand: what is publicly known about each card instance.
        public static readonly Dictionary<int, HandTag> OppHand = new Dictionary<int, HandTag>();
        // Last identity each card instance was seen with, face up.
        static readonly Dictionary<int, uint> Seen = new Dictionary<int, uint>();
        public static int OppTurn;                   // the opponent's own turn count
        public static int CursesTaken, CursesPlayed;

        // Public card -> the card its effect always gives: Curse prism -> Curse, Jiji -> Jiji Hair,
        // Alibert -> its Frying Pan / Bamboo Milk / Blanquette, NECRO minions -> Orb... Generated
        // into Gifts.g.cs by tools/gen_gifts.py from the card texts and the recorded matches.
        static readonly Dictionary<uint, uint> knownGives = Gifts.Table;

        // Orb fusion: three Orbs in a hand merge into a Golden Orb, two Golden Orbs into the
        // Necronomigore (same foil). The merged cards leaving the hand and the hidden card created
        // are moves whose parent is one CardFusionEvent, the only fusion in the game.
        const uint OrbCard = 870, OrbFoil = 1721, GoldenOrb = 605, GoldenOrbFoil = 1274, Necro = 659, NecroFoil = 1637;
        static CardFusionEvent fusion;                   // the opponent's fusion in progress
        static readonly List<uint> fusionMerged = new List<uint>();   // its merged cards (0 when hidden)
        static int fusionCreated = -1;                   // the card it created, while not identified
        static uint fusionRelated;

        // Felinor adds an Ecaflip Die or a Loaded Die, chosen by a die whose throw is the parent of
        // the hidden card's move: 1 gives the Ecaflip Die, 2 the Loaded Die (all 7 recorded throws).
        const uint Felinor = 193, EcaflipDie = 414, LoadedDie = 278;
        // Remus throws a coin at the end of each turn: 1 gives a Crook Die, 2 gives Cheating (recordings:
        // 4 of 4 identified gifts, in the reverse of the card text's order).
        const uint Remus = 1982, CrookDie = 541, Cheating = 626;

        static uint DiceGift(GameEvent parent, uint related)
        {
            if (!(parent is DiceThrowEvent dt)) return 0;
            if (related == Felinor) return dt.Value == 1 ? EcaflipDie : dt.Value == 2 ? LoadedDie : 0u;
            if (related == Remus) return dt.Value == 1 ? CrookDie : dt.Value == 2 ? Cheating : 0u;
            return 0;
        }

        // Cards put back into a pile, oldest first. A minion that crosses the border (or charges into
        // a Dofus) goes to the bottom of its owner's deck; Paws Off puts it on top (recordings: 129
        // border returns never drawn again, 36 Paws Off returns all drawn next). Indie (the version
        // that "puts them on your deck") puts every Infinite card of the discard pile on top too: in
        // the one recorded, the only Infinite card there moved and was drawn next. Each move names
        // its card, so what came back is known; their order on top is not (no position is sent),
        // so the cards of one Indie share a Group and are shown as a set. Other moves from a
        // discard pile into a pile are only counted, their place unknown.
        const uint PawsOff = 189, PawsOffFoil = 1227, Indie = 557, IndieFoil = 1450;
        public sealed class Returned { public int Instance; public TradingCardAsset Card; public bool Top; public uint Cause; public int Group; }
        static GameEvent indieParent; static int indieGroup, groups;

        // The cards on top drawn next: the newest, with the others of its Indie (any order).
        public static List<Returned> NextGroup(List<Returned> top) =>
            top.Count == 0 ? top : top[0].Group == 0 ? top.Take(1).ToList() : top.TakeWhile(r => r.Group == top[0].Group).ToList();

        // "Phaerys", or "Phaerys or Jiji" for a set whose order is unknown.
        public static string Names(List<Returned> set) => string.Join(" or ", set.Select(r => Name(r.Card)));

        // The cards on top in draw order, sets in brackets: "A, then (B or C), then D".
        public static string Sequence(List<Returned> top)
        {
            var parts = new List<string>();
            for (int i = 0; i < top.Count;)
            {
                var set = NextGroup(top.Skip(i).ToList());
                parts.Add(set.Count > 1 ? "(" + Names(set) + ")" : Name(set[0].Card));
                i += set.Count;
            }
            return string.Join(", then ", parts);
        }

        // What put the next card on top, for the panels: "Paws Off", "Indie".
        public static string TopCause(Returned r) { var c = r.Cause != 0 ? Card(r.Cause) : null; return c != null ? Name(c) : "Paws Off"; }
        public static readonly List<Returned> MyReturned = new List<Returned>(), OppReturned = new List<Returned>();

        // Draw order: the cards on top (last put there first), then the unknown middle, then the
        // cards at the bottom (first put there first).
        public static List<Returned> OnTop(List<Returned> list) { var l = list.Where(r => r.Top).ToList(); l.Reverse(); return l; }
        public static List<Returned> AtBottom(List<Returned> list) => list.Where(r => !r.Top).ToList();

        static Returned TakeReturned(List<Returned> list, int instance)
        {
            int i = list.FindIndex(r => r.Instance == instance);
            if (i < 0) return null;
            var r = list[i]; list.RemoveAt(i);
            return r;
        }

        static uint MergesInto(uint id) =>
            id == OrbCard ? GoldenOrb : id == OrbFoil ? GoldenOrbFoil : id == GoldenOrb ? Necro : id == GoldenOrbFoil ? NecroFoil : 0u;

        // What the fusion made: named by an Orb or Golden Orb among its cards, else by how many
        // merged (2 means Golden Orbs; a third one arriving later switches it to a Golden Orb).
        static uint FusionResult()
        {
            var ids = new List<uint>();
            if (fusion.RelatedTradingCard.HasValue) ids.Add((uint)fusion.RelatedTradingCard.Value);
            ids.Add(fusionRelated);
            ids.AddRange(fusionMerged);
            foreach (var id in ids) { var r = MergesInto(id); if (r != 0) return r; }
            return fusionMerged.Count >= 3 ? GoldenOrb : fusionMerged.Count == 2 ? Necro : 0u;
        }

        static void ResolveFusion()
        {
            if (fusionCreated < 0 || !OppHand.TryGetValue(fusionCreated, out var tag) || tag.Gone) return;
            uint r = FusionResult();
            var asset = Card(r);
            if (asset == null || (tag.Asset != null && (uint)tag.Asset.Id == r)) return;
            tag.Known = true; tag.Asset = asset;
            tag.Label = Name(asset) + " (fusion T" + Math.Max(OppTurn, 1) + ")";
        }

        public static uint Gives(uint source)
        {
            if (source == 0) return 0;
            return knownGives.TryGetValue(source, out var g) ? g : 0u;
        }

        public static void Reset(FightInfo fight, DeckCards deck)
        {
            Fight = fight;
            DeckList = deck;
            Approximate = fight != null && fight.IsReco;
            PileDelta.Clear(); FirstMoveFrom.Clear(); OppHand.Clear(); Seen.Clear();
            fusion = null; fusionMerged.Clear(); fusionCreated = -1; fusionRelated = 0;
            MyReturned.Clear(); OppReturned.Clear(); indieParent = null; groups = 0;
            UnknownLeft = UnknownAdded = 0;
            OppTurn = 0; CursesTaken = CursesPlayed = 0;
            Restored = false; Dirty = false;
            if (fight == null) return;
            if (fight.IsReco) { try { Restored = Load(fight); } catch (Exception e) { Debug.LogWarning("[KrosPlus] load: " + e.Message); } }
            if (Restored) Approximate = false;
            Debug.Log("[KrosPlus] new match" + (fight.IsReco ? " (rejoined, " + (Restored ? "history restored)" : "no saved history)") : ""));
            Dirty = true;
        }

        // What the tracker knows is saved after each change, so a reconnect or a restart of the game
        // in the middle of a match keeps it. Only this match's last state is kept; no player names.
        static string SavePath => System.IO.Path.Combine(Application.persistentDataPath, "KrosPlus-match.txt");

        static string Signature(FightInfo f) =>
            f.Allied.God + "/" + f.Opponent.God + "/" + f.Environment.AllyBoardName + "/" + f.Environment.OpponentBoardName + "/" + f.Environment.BackgroundName;

        public static void Save()
        {
            if (Fight == null || !Dirty || Replayer.Active) return;
            Dirty = false;
            var sb = new StringBuilder();
            sb.Append("v2\t").Append(DateTime.UtcNow.Ticks).Append('\t').Append(Signature(Fight)).Append('\n');
            sb.Append("n\t").Append(OppTurn).Append('\t').Append(CursesTaken).Append('\t').Append(CursesPlayed).Append('\t')
              .Append(UnknownLeft).Append('\t').Append(UnknownAdded).Append('\t').Append(Approximate ? 1 : 0).Append('\n');
            if (DeckList != null) sb.Append("d\t").Append(DeckList.God).Append('\t').Append(string.Join(",", DeckList.Cards)).Append('\n');
            foreach (var kv in OppHand)
            {
                var t = kv.Value;
                sb.Append("h\t").Append(kv.Key).Append('\t').Append(t.Known ? 1 : 0).Append('\t').Append(t.Curse ? 1 : 0).Append('\t')
                  .Append(t.Gone ? 1 : 0).Append('\t').Append(t.Asset == null ? 0u : (uint)t.Asset.Id).Append('\t').Append(t.Source).Append('\t').Append(t.Label).Append('\n');
            }
            foreach (var kv in PileDelta) sb.Append("p\t").Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
            foreach (var kv in FirstMoveFrom) sb.Append("f\t").Append(kv.Key).Append('\t').Append((int)kv.Value).Append('\n');
            foreach (var mine in new[] { true, false })
                foreach (var r in mine ? MyReturned : OppReturned)
                    sb.Append("r\t").Append(mine ? 1 : 0).Append('\t').Append(r.Top ? 1 : 0).Append('\t').Append(r.Instance).Append('\t')
                      .Append(r.Card == null ? 0u : (uint)r.Card.Id).Append('\t').Append(r.Cause).Append('\t').Append(r.Group).Append('\n');
            try { System.IO.File.WriteAllText(SavePath, sb.ToString()); } catch (Exception e) { Debug.LogWarning("[KrosPlus] save: " + e.Message); }
        }

        static bool Load(FightInfo fight)
        {
            if (!System.IO.File.Exists(SavePath)) return false;
            var lines = System.IO.File.ReadAllLines(SavePath);
            if (lines.Length == 0) return false;
            var head = lines[0].Split('\t');
            // Only the match that was in progress: same gods and boards, saved within the last hour.
            if (head.Length < 3 || head[0] != "v2" || head[2] != Signature(fight)) return false;
            if (DateTime.UtcNow - new DateTime(long.Parse(head[1]), DateTimeKind.Utc) > TimeSpan.FromHours(1)) return false;
            foreach (var line in lines.Skip(1))
            {
                var c = line.Split(new[] { '\t' }, 8);
                switch (c[0])
                {
                    case "n":
                        OppTurn = int.Parse(c[1]); CursesTaken = int.Parse(c[2]); CursesPlayed = int.Parse(c[3]);
                        UnknownLeft = int.Parse(c[4]); UnknownAdded = int.Parse(c[5]);
                        if (c[6] == "1") return false;   // the saved state was itself partial
                        break;
                    case "h":
                        OppHand[int.Parse(c[1])] = new HandTag
                        {
                            Known = c[2] == "1", Curse = c[3] == "1", Gone = c[4] == "1",
                            Asset = Card(uint.Parse(c[5])), Source = uint.Parse(c[6]), Label = c[7]
                        };
                        break;
                    case "d":
                        DeckList = new DeckCards { God = int.Parse(c[1]) };
                        DeckList.Cards.AddRange(c[2].Split(',').Select(uint.Parse));
                        break;
                    case "p": PileDelta[c[1]] = int.Parse(c[2]); break;
                    case "f": FirstMoveFrom[int.Parse(c[1])] = (CardLocation)int.Parse(c[2]); break;
                    case "r":
                        (c[1] == "1" ? MyReturned : OppReturned).Add(new Returned { Top = c[2] == "1", Instance = int.Parse(c[3]), Card = Card(uint.Parse(c[4])), Cause = uint.Parse(c[5]), Group = int.Parse(c[6]) });
                        groups = Math.Max(groups, int.Parse(c[6]));
                        break;
                }
            }
            return true;
        }

        public static string Key(TradingCardAsset card) => card == null ? null : card.CardDataAsset.Id.ToString();

        public static TradingCardAsset Card(uint tradingId)
        {
            if (tradingId == 0) return null;
            try { return GameSingleton.Instance.GetTradingCard(tradingId); } catch { return null; }
        }

        public static string Name(TradingCardAsset card)
        {
            if (card == null) return "?";
            try { return i18n.DisplayedName(card.CardDataAsset); } catch { return "#" + (uint)card.Id; }
        }

        static void Bump(TradingCardAsset card, int by)
        {
            var k = Key(card);
            PileDelta.TryGetValue(k, out var v);
            PileDelta[k] = v + by;
        }

        public static void Observe(GameEvent evt, GameEvent parent)
        {
            var fight = OmgMain.FightInfo;
            if (fight == null) return;
            if (!ReferenceEquals(fight, Fight)) Reset(fight, Overlay.TrackedDeck(fight));
            Dirty = true;

            if (evt is FightEndedEvent) { Faces.Clear(); return; }
            if (evt is TurnStartedEvent ts)
            {
                if (!fight.GetSide(ts.ConcernedFighter).IsMine()) OppTurn++;
                return;
            }
            var mv = evt as CardMovedEvent;
            if (mv == null) return;

            var from = CardMovedExecutor.RelativeToMe((CardLocation)mv.CardLocationFrom, mv.ConcernedFighter);
            var to = CardMovedExecutor.RelativeToMe((CardLocation)mv.CardLocationTo, mv.ConcernedFighter);
            if (from == to) return;
            var card = Card(mv.TradingCard);
            // A card seen face up (on the board, in a discard pile...) keeps that identity: if it
            // later moves to the opponent's hand without it, the card is still known.
            if (card != null) Seen[mv.Card] = mv.TradingCard;
            else if (from != CardLocation.OpponentPile && from != CardLocation.OwnPile && from != CardLocation.Nowhere
                     && Seen.TryGetValue(mv.Card, out var seenId)) card = Card(seenId);
            bool mine = fight.GetSide(mv.ConcernedFighter).IsMine();
            uint related = mv.RelatedTradingCard.HasValue ? (uint)mv.RelatedTradingCard.Value : 0u;

            // A card put back into a pile from the board, and leaving it again.
            Returned back = null;
            if (from == CardLocation.OwnPile || from == CardLocation.OpponentPile)
            {
                back = TakeReturned(mine ? MyReturned : OppReturned, mv.Card);
                if (card == null && back != null) card = back.Card;   // same instance: the card put back
            }
            bool toPile = to == CardLocation.OwnPile || to == CardLocation.OpponentPile;
            bool byIndie = (from == CardLocation.OwnGraveyard || from == CardLocation.OpponentGraveyard) && (related == Indie || related == IndieFoil);
            if (toPile && (from == CardLocation.Playground || byIndie))
            {
                var list = mine ? MyReturned : OppReturned;
                TakeReturned(list, mv.Card);
                // From the board, the cause is on the parent event (Paws Off's spell); Indie's move
                // names Indie itself, its parent being Indie's own removal.
                uint cause = byIndie ? related : parent != null && parent.RelatedTradingCard.HasValue ? (uint)parent.RelatedTradingCard.Value : related;
                if (cause == 0) cause = related;
                bool top = cause == PawsOff || cause == PawsOffFoil || cause == Indie || cause == IndieFoil;
                int group = 0;
                if (byIndie) { if (!ReferenceEquals(parent, indieParent) || parent == null) { indieParent = parent; indieGroup = ++groups; } group = indieGroup; }
                list.Add(new Returned { Instance = mv.Card, Card = card, Top = top, Cause = top ? cause : 0u, Group = group });
            }

            // Your pile.
            if (mine && !FirstMoveFrom.ContainsKey(mv.Card)) FirstMoveFrom[mv.Card] = from;
            if (from == CardLocation.OwnPile) { if (card != null) Bump(card, -1); else UnknownLeft++; }
            if (to == CardLocation.OwnPile) { if (card != null) Bump(card, +1); else UnknownAdded++; }

            var fu = parent as CardFusionEvent;

            // The opponent's Orbs merging: what leaves and what arrives belong to one fusion.
            if (fu != null && (from == CardLocation.OpponentHand || to == CardLocation.OpponentHand))
            {
                if (!ReferenceEquals(fu, fusion)) { fusion = fu; fusionMerged.Clear(); fusionCreated = -1; fusionRelated = 0; }
                if (from == CardLocation.OpponentHand)
                {
                    uint id = card != null ? (uint)card.Id : 0u;
                    if (id == 0 && OppHand.TryGetValue(mv.Card, out var merged) && merged.Known && merged.Asset != null) id = (uint)merged.Asset.Id;
                    fusionMerged.Add(id);
                    if (OppHand.TryGetValue(mv.Card, out var m2)) m2.Gone = true;
                    Faces.Drop(mv.Card);
                    ResolveFusion();
                    return;
                }
                if (card == null)
                {
                    OppHand[mv.Card] = new HandTag { Label = "fusion T" + Math.Max(OppTurn, 1) };
                    fusionCreated = mv.Card; fusionRelated = related;
                    ResolveFusion();
                    return;
                }
            }

            // Opponent hand.
            if (from == CardLocation.OpponentHand)
            {
                if (card != null && (uint)card.Id == CurseCard) CursesPlayed++;
                // Keep the tag (the view stays in the hand while it animates out) but drop the
                // face at once, so the game's own reveal is what the player sees.
                if (OppHand.TryGetValue(mv.Card, out var left)) left.Gone = true;
                Faces.Drop(mv.Card);
            }
            if (to == CardLocation.OpponentHand)
            {
                var tag = new HandTag();
                if (card != null)
                {
                    tag.Known = true; tag.Asset = card; tag.Label = Name(card); tag.Curse = (uint)card.Id == CurseCard;
                    tag.Label += from == CardLocation.OpponentGraveyard ? " (from discard)"
                               : from == CardLocation.Playground ? " (returned)"
                               : from == CardLocation.OpponentPile && back != null
                                 ? (back.Top ? " (drawn T" + Math.Max(OppTurn, 1) + ", was on top)" : " (drawn T" + Math.Max(OppTurn, 1) + ", was at the bottom)")
                               : "";
                }
                else if (from == CardLocation.OpponentPile)
                {
                    // A draw caused by a card (a turn's own draw names none): what that card
                    // takes from the deck when its text says ("Bow Meow (Mumbow Meow Jumble T3)").
                    var src = related != 0 ? Card(related) : null;
                    int turn = Math.Max(OppTurn, 1);
                    if (src != null && Gifts.Fetches.TryGetValue(related, out var what))
                        tag.Label = what + " (" + Name(src) + " T" + turn + ")";
                    else if (src != null) tag.Label = "drawn T" + turn + " (" + Name(src) + ")";
                    else tag.Label = OppTurn == 0 ? "opening hand" : "drawn T" + OppTurn;
                }
                else if (from == CardLocation.OwnPile)
                {
                    // Goud Drawr, Meowxchange...: the opponent drew from your deck.
                    var src = related != 0 ? Card(related) : null;
                    tag.Label = "your card (" + (src != null ? Name(src) + " " : "") + "T" + Math.Max(OppTurn, 1) + ")";
                }
                else if (from == CardLocation.Nowhere)
                {
                    int turn = Math.Max(OppTurn, 1);
                    tag.Source = related;
                    uint gives = DiceGift(parent, related);
                    if (gives == 0) gives = Gives(related);
                    var src = Card(related);
                    if (gives != 0 && Card(gives) != null)
                    {
                        tag.Known = true; tag.Asset = Card(gives); tag.Curse = gives == CurseCard;
                        bool prism = src != null && src.CardType == CardType.Aoe;
                        tag.Label = Name(Card(gives)) + (prism ? " (prism T" : " (from " + Name(src) + " T") + turn + ")";
                        if (tag.Curse) CursesTaken++;
                    }
                    else if (related != 0 && Card(related) != null)
                        tag.Label = "from " + Name(Card(related)) + " T" + turn;
                    else tag.Label = "created T" + turn;
                }
                else tag.Label = "unknown T" + Math.Max(OppTurn, 1);
                OppHand[mv.Card] = tag;
            }
        }
    }

    public partial class Overlay : MonoBehaviour
    {
        static Deck lastMenuDeck;
        static FieldInfo selectedDeckField = typeof(MatchMakingState).GetField("m_selectedDeck", BindingFlags.Instance | BindingFlags.NonPublic);
        static FieldInfo handIdsField = typeof(Fighter).GetField("m_handCardInstanceIds", BindingFlags.Instance | BindingFlags.NonPublic);

        bool hooked, showDeck, showTags = true;
        BoardPile hookedPile;
        float nextDeckPoll, nextSave;
        GUIStyle box, boxWrap, small, tagPlain, tagCurse, tagKnown, badge, aiBadge, stackNumber;
        float nextFontLook;
        Vector2 scroll;
        float scale = 1f;
        readonly HashSet<int> logged = new HashSet<int>();
        float W => Screen.width / scale;
        float H => Screen.height / scale;

        // The deck the tracker counts from: the one chosen in the menu, or in a replay the match's own.
        public static DeckCards TrackedDeck(FightInfo fight) =>
            Replayer.Active ? Replayer.Deck : fight == null ? null : MatchDeck(fight.FightConfig.GameType, (int)fight.Allied.God);

        // The deck you play this match with. Null when it is not known: never one of another god.
        public static DeckCards MatchDeck(GameType type, int god)
        {
            var deck = type == GameType.Draft ? draftDeck
                : DeckCards.From(type == GameType.DungeonRoom ? DungeonDeck() : CurrentDeck());
            return deck != null && deck.God == god ? deck : null;
        }

        // A drafted deck is not in the collection: the server sends it with each step of the draft.
        static DeckCards draftDeck;
        public static void OnDraftState(DraftStateEvent m)
        {
            if (m.DeckTradingCards.Count == 0) return;
            var d = new DeckCards { God = (int)m.CurrentGod.GetValueOrDefault(), Name = "Draft" };
            d.Cards.AddRange(m.DeckTradingCards);
            draftDeck = d;
        }

        // Dungeons remember their own choice of deck.
        static Deck DungeonDeck()
        {
            try { return OmgMain.PlayerProfile.GetDeck(PlayerPreferences.LastDungeonDeckId); } catch { return null; }
        }

        static Deck CurrentDeck()
        {
            try
            {
                var mm = UnityEngine.Object.FindObjectOfType<MatchMakingState>();
                var d = mm != null ? selectedDeckField?.GetValue(mm) as Deck : null;
                if (d != null) return d;
            }
            catch { }
            if (lastMenuDeck != null) return lastMenuDeck;
            try { return OmgMain.PlayerProfile.GetDeck(PlayerPreferences.LastSelectedDeckId); } catch { return null; }
        }

        void Update()
        {
            if (!hooked) hooked = HookExecutors();
            Settings.Poll();
            try { Recorder.Update(); } catch (Exception e) { Debug.LogWarning("[KrosPlus] recorder: " + e.Message); }
            try { Replayer.Update(); } catch (Exception e) { Debug.LogWarning("[KrosPlus] replayer: " + e.Message); }
            try { UpdateVersionLabel(); } catch (Exception e) { Debug.LogWarning("[KrosPlus] version label: " + e.Message); }

            var fight = OmgMain.FightInfo;
            bool inFight = fight != null && OmgMain.Playground != null && Ours(fight) && !SafeIsTuto(fight);
            if (!inFight)
            {
                showDeck = false;
                if (Time.unscaledTime > nextDeckPoll)
                {
                    nextDeckPoll = Time.unscaledTime + 1f;
                    try
                    {
                        var mm = FindObjectOfType<MatchMakingState>();
                        var d = mm != null ? selectedDeckField?.GetValue(mm) as Deck : null;
                        if (d != null) lastMenuDeck = d;
                    }
                    catch { }
                }
                return;
            }
            if (!ReferenceEquals(fight, Tracker.Fight)) Tracker.Reset(fight, TrackedDeck(fight));

            try
            {
                var pile = OmgMain.Playground.Board.AllyDrawingPile;
                if (pile != null && pile != hookedPile)
                {
                    hookedPile = pile;
                    var click = pile.gameObject.GetComponent<PileClick>() ?? pile.gameObject.AddComponent<PileClick>();
                    click.Owner = this;
                }
            }
            catch { }

            if (Time.unscaledTime > nextSave) { nextSave = Time.unscaledTime + 1f; Tracker.Save(); }
            if (Input.GetKeyDown(KeyCode.F7)) TogglePile();
            if (!Settings.CardTracker) showDeck = false;
            if (Input.GetKeyDown(KeyCode.F8)) showTags = !showTags;
        }

        public void TogglePile() { showDeck = Settings.CardTracker && !showDeck; }

        void LateUpdate()
        {
            var fight = OmgMain.FightInfo;
            bool inFight = fight != null && OmgMain.Playground != null && OmgMain.FrontGameUI != null && Ours(fight) && !SafeIsTuto(fight)
                           && ReferenceEquals(fight, Tracker.Fight);
            try { if (inFight && showTags && Settings.OpponentHand && !Replayer.OnTheWay) Faces.Update(fight); else Faces.Clear(); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] faces: " + e.Message); Faces.Clear(); }
        }

        // A match the player plays, or one of theirs replayed (watching someone else's match is not).
        static bool Ours(FightInfo f) => !f.IsSpectator || Replayer.Active;

        static bool SafeIsTuto(FightInfo f) { try { return f.FightConfig.IsTuto; } catch { return false; } }

        static bool HookExecutors()
        {
            try
            {
                var field = typeof(GameEventLogic).GetField("m_executors", BindingFlags.Static | BindingFlags.NonPublic);
                var map = field?.GetValue(null) as IDictionary<Type, IEventExecutor>;
                if (map == null) { Debug.LogWarning("[KrosPlus] executor table not found"); return true; }
                foreach (var key in map.Keys.ToList())
                    if (!(map[key] is ObservingExecutor)) map[key] = new ObservingExecutor(map[key]);
                Debug.Log("[KrosPlus] observing " + map.Count + " event types");
            }
            catch (Exception e) { Debug.LogError("[KrosPlus] hook failed: " + e); }
            return true;
        }

        // ---- your pile -------------------------------------------------------------------

        struct PileLine { public TradingCardAsset Card; public int Count; }

        List<PileLine> PileContents(out int total, out string note)
        {
            note = null;
            var fight = Tracker.Fight;
            var deck = Tracker.DeckList;
            var counts = new Dictionary<string, int>();
            var cards = new Dictionary<string, TradingCardAsset>();
            if (deck == null) { total = 0; note = "deck list not found"; return new List<PileLine>(); }

            foreach (var id in deck.Cards)
            {
                var c = GameSingleton.Instance.GetTradingCard(id);
                if (c == null) continue;
                var k = Tracker.Key(c);
                counts.TryGetValue(k, out var n); counts[k] = n + 1;
                if (!cards.ContainsKey(k)) cards[k] = c;
            }

            // Cards dealt before the first event: the opening hand, after the mulligan.
            var hand = handIdsField?.GetValue(fight.Allied) as List<int> ?? new List<int>();
            foreach (var inst in fight.Allied.Deck)
            {
                if (!inst.HasTradingCard) continue;
                int id = inst.Id.Value;
                bool dealt = Tracker.FirstMoveFrom.TryGetValue(id, out var first)
                    ? first == CardLocation.OwnHand
                    : hand.Contains(id);
                if (!dealt) continue;
                var k = Tracker.Key(inst.TradingCard);
                counts.TryGetValue(k, out var n); counts[k] = n - 1;
                if (!cards.ContainsKey(k)) cards[k] = inst.TradingCard;
            }
            foreach (var kv in Tracker.PileDelta)
            {
                counts.TryGetValue(kv.Key, out var n); counts[kv.Key] = n + kv.Value;
            }
            foreach (var kv in Tracker.PileDelta)
                if (!cards.ContainsKey(kv.Key))
                {
                    // A card that was not in the list (shuffled in by an effect): find its asset.
                    foreach (var inst in fight.Allied.Deck) if (inst.HasTradingCard && Tracker.Key(inst.TradingCard) == kv.Key) cards[kv.Key] = inst.TradingCard;
                }
            // A token put back into the pile is in neither list.
            foreach (var r in Tracker.MyReturned)
                if (r.Card != null && !cards.ContainsKey(Tracker.Key(r.Card))) cards[Tracker.Key(r.Card)] = r.Card;

            var lines = counts.Where(kv => kv.Value > 0 && cards.ContainsKey(kv.Key))
                .Select(kv => new PileLine { Card = cards[kv.Key], Count = kv.Value })
                .OrderBy(l => SafeCost(l.Card)).ThenBy(l => Tracker.Name(l.Card)).ToList();
            total = lines.Sum(l => l.Count);
            int shown = fight.Allied.deckCardCount;
            if (Tracker.UnknownLeft > 0 || Tracker.UnknownAdded > 0)
                note = (note == null ? "" : note + "; ") + (Tracker.UnknownLeft + Tracker.UnknownAdded) + " hidden pile moves";
            if (total != shown)
                note = (note == null ? "" : note + "; ") + "tracked " + total + ", the game shows " + shown;
            if (Tracker.Approximate) note = (note == null ? "" : note + "; ") + "rejoined match: approximate";
            else if (Tracker.Restored) note = (note == null ? "" : note + "; ") + "rejoined match: history restored";
            return lines;
        }

        static int SafeCost(TradingCardAsset c) { try { return c.CardData.CostAP; } catch { return 99; } }

        void Styles()
        {
            if (box != null && tagPlain.normal.background != null && badge.normal.background != null && stackNumber != null) return;
            box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 15, richText = true, wordWrap = false };
            box.normal.textColor = Color.white;
            box.padding = new RectOffset(10, 10, 8, 8);
            boxWrap = null;   // remade from box when next needed
            small = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true };
            small.normal.textColor = Color.white;
            tagPlain = MakeTag(new Color(0.12f, 0.12f, 0.16f, 0.88f));
            tagKnown = MakeTag(new Color(0.10f, 0.30f, 0.55f, 0.92f));
            tagCurse = MakeTag(new Color(0.50f, 0.10f, 0.45f, 0.95f));
            badge = MakeTag(new Color(0.12f, 0.12f, 0.16f, 0.88f));
            badge.fontSize = 13; badge.wordWrap = false; badge.padding = new RectOffset(7, 7, 3, 3);
            aiBadge = MakeTag(new Color(0.80f, 0.40f, 0.08f, 0.95f));
            aiBadge.fontSize = 13; aiBadge.wordWrap = false; aiBadge.padding = new RectOffset(7, 7, 3, 3);
            stackNumber = new GUIStyle(GUI.skin.label) { fontSize = 32, alignment = TextAnchor.MiddleCenter, wordWrap = false, clipping = TextClipping.Overflow };
        }

        static GUIStyle MakeTag(Color bg)
        {
            // Kept from the game's unloading of unused assets on loading screens, which otherwise
            // leaves the tags without a background.
            var tex = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave }; tex.SetPixel(0, 0, bg); tex.Apply();
            var s = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleCenter, wordWrap = true, fontStyle = FontStyle.Bold };
            s.normal.background = tex; s.normal.textColor = Color.white;
            s.padding = new RectOffset(3, 3, 2, 2);
            return s;
        }

        void OnGUI()
        {
            Styles();
            // Draw in a 1080-line virtual screen so the text has the same size on every display.
            scale = Mathf.Max(1f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            var fight = OmgMain.FightInfo;
            if (fight == null || OmgMain.Playground == null || OmgMain.FrontGameUI == null || !Ours(fight) || SafeIsTuto(fight)) return;
            if (!ReferenceEquals(fight, Tracker.Fight)) return;
            if (Replayer.Jumping) return;                    // a picture of the board covers it
            try { if (showTags) DrawOpponentTags(fight); } catch (Exception e) { Debug.LogWarning("[KrosPlus] tags: " + e.Message); }
            try { if (Settings.OpponentInfo) DrawAiNote(fight); } catch (Exception e) { Debug.LogWarning("[KrosPlus] ai note: " + e.Message); }
            try { if (Settings.CardTracker) DrawHandSizes(fight); } catch (Exception e) { Debug.LogWarning("[KrosPlus] hand sizes: " + e.Message); }
            try { if (showDeck) DrawPile(fight); } catch (Exception e) { Debug.LogWarning("[KrosPlus] pile: " + e.Message); showDeck = false; }
            try { if (Settings.OpponentInfo) DrawRecordHover(fight); } catch (Exception e) { Debug.LogWarning("[KrosPlus] record: " + e.Message); }   // on top
        }

        void DrawPile(FightInfo fight)
        {
            var lines = PileContents(out int total, out string note);
            // Cards known to be on top or at the bottom: the next card is the top one; otherwise it
            // comes from the rest, the cards at the bottom being drawn last.
            var top = Tracker.OnTop(Tracker.MyReturned).Where(r => r.Card != null).ToList();
            var next = Tracker.NextGroup(top);
            var bottom = Tracker.AtBottom(Tracker.MyReturned).Where(r => r.Card != null).ToList();
            var atBottom = bottom.GroupBy(r => Tracker.Key(r.Card)).ToDictionary(g => g.Key, g => g.Count());
            bool bottomOnly = total <= bottom.Count;
            int pool = bottomOnly ? total : total - bottom.Count;
            int Chance(PileLine l)
            {
                var k = Tracker.Key(l.Card);
                if (next.Count > 0) return next.Count(r => Tracker.Key(r.Card) == k);
                if (bottomOnly) return bottom.Count > 0 && Tracker.Key(bottom[0].Card) == k ? 1 : 0;
                atBottom.TryGetValue(k, out var b);
                return Math.Max(0, l.Count - b);
            }
            int denom = next.Count > 0 ? next.Count : bottomOnly && bottom.Count > 0 ? 1 : pool;
            int summons = 0, spells = 0, other = 0;
            foreach (var l in lines)
            {
                var t = l.Card.CardType; int c = Chance(l);
                if (t == CardType.Summon) summons += c; else if (t == CardType.Spell) spells += c; else other += c;
            }
            var sb = new StringBuilder();
            sb.Append("<b>Your pile: ").Append(total).Append(total == 1 ? " card" : " cards").Append("</b>\n");
            if (next.Count > 0)
                sb.Append("Next card: <b>").Append(Tracker.Names(next)).Append("</b> (put on top by ").Append(Tracker.TopCause(next[0]))
                  .Append(next.Count > 1 ? ", in any order" : "").Append(")\n");
            if (next.Count > 1 || (next.Count == 0 && total > 0))
            {
                sb.Append(next.Count > 1 ? "<b>Minion " : "Next card: <b>minion ").Append(Pct(summons, denom)).Append("</b> · <b>spell ").Append(Pct(spells, denom)).Append("</b>");
                if (other > 0) sb.Append(" · other ").Append(Pct(other, denom));
                sb.Append('\n');
            }
            if (top.Count > next.Count) sb.Append("On top: ").Append(Tracker.Sequence(top)).Append('\n');
            if (bottom.Count > 0)
                sb.Append("<color=#ffcc66>At the bottom, drawn last:</color> ").Append(string.Join(", then ", bottom.Select(r => Tracker.Name(r.Card)))).Append('\n');
            if (note != null) sb.Append("<color=#ffcc66>").Append(note).Append("</color>\n");
            sb.Append('\n');
            foreach (var l in lines)
            {
                string kind = l.Card.CardType == CardType.Summon ? "" : l.Card.CardType == CardType.Spell ? " <color=#99ccff>(spell)</color>" : " <color=#cccccc>(other)</color>";
                sb.Append(SafeCost(l.Card)).Append(" AP  ").Append(Tracker.Name(l.Card)).Append(kind);
                if (l.Count > 1) sb.Append("  ×").Append(l.Count);
                if (atBottom.TryGetValue(Tracker.Key(l.Card), out var nb)) sb.Append(" <color=#ffcc66>(").Append(nb == l.Count ? "bottom" : nb + " at bottom").Append(")</color>");
                if (top.Any(r => Tracker.Key(r.Card) == Tracker.Key(l.Card))) sb.Append(" <color=#88ccff>(top)</color>");
                sb.Append("   <color=#aaaaaa>").Append(Pct(Chance(l), denom)).Append("</color>\n");
            }
            var content = new GUIContent(sb.ToString().TrimEnd('\n'));
            float w = 380f, h = Mathf.Min(box.CalcHeight(content, w) + 6f, H - 40f);
            var area = new Rect(W - w - 20f, (H - h) / 2f, w, h);
            GUI.Box(area, GUIContent.none);
            GUI.Box(area, GUIContent.none);
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, w - 20f, box.CalcHeight(content, w - 20f)));
            GUI.Label(new Rect(0, 0, w - 20f, box.CalcHeight(content, w - 20f)), content, box);
            GUI.EndScrollView();
        }

        static string Pct(int n, int total) => total <= 0 ? "–" : Mathf.RoundToInt(100f * n / total) + "%";

        void DrawOpponentTags(FightInfo fight)
        {
            var hv = OmgMain.FrontGameUI.OpponentHandView;
            if (hv == null) return;
            // Two features: the tags on the cards, and the panel at the top left. The panel lists
            // the same labels, so they are worked out when either is on.
            bool tags = Settings.OpponentHand, panel = Settings.OpponentPanel;
            if (!tags && !panel) return;
            // A replay that shows the cards needs no list of them: it comes when the mouse is on the number of cards.
            bool away = Replayer.Active && ReplayHidden.Shown && tags;
            if (away && !theirCount.Contains(Event.current.mousePosition)) panel = false;
            int known = 0, curses = 0;
            var labels = new List<string>();
            string hoverLabel = null;
            foreach (var view in hv.Cards)
            {
                if (view == null) continue;
                int id = view.CardInstanceId.Value;
                Tracker.OppHand.TryGetValue(id, out var t);
                string label = t?.Label ?? (Tracker.Approximate ? "before rejoin" : Tracker.Restored ? "while disconnected" : "opening hand");
                var asset = Faces.KnownAsset(view, t);
                bool isKnown = asset != null;
                bool isCurse = isKnown && (uint)asset.Id == 1565;
                // Identified by the saved match only (replays): shown in gold, with when it was drawn.
                bool hidden = isKnown && (t == null || !t.Known) && ReplayHidden.Card(id) != null;
                if (hidden) label = Tracker.Name(asset) + " · " + label;
                else if (isKnown && (t == null || !t.Known)) label = Tracker.Name(asset);   // known to the game only
                if (isKnown) known++;
                if (isCurse) curses++;
                labels.Add(isCurse ? "<color=#ff88ee><b>" + label + "</b></color>"
                         : hidden ? "<color=#ffd76a><b>" + label + "</b></color>"
                         : isKnown ? "<color=#88ccff><b>" + label + "</b></color>" : label);
                bool ok = ScreenPoint(view.transform, out var screen);
                if (logged.Add(id))
                {
                    var c = view.transform.GetComponentInParent<Canvas>();
                    Debug.Log("[KrosPlus] opp card " + id + " '" + label + "' active=" + view.gameObject.activeInHierarchy + " pos=" + view.transform.position
                        + " canvas=" + (c == null ? "none" : c.rootCanvas.renderMode + "/" + (c.rootCanvas.worldCamera ? c.rootCanvas.worldCamera.name : "-")) + " screen=" + (ok ? screen.ToString() : "fail")
                        + " size=" + Screen.width + "x" + Screen.height);
                }
                if (!tags || !ok || !view.gameObject.activeInHierarchy) continue;
                float x = screen.x / scale, y = (Screen.height - screen.y) / scale;
                // The opponent's cards sit at the top edge: put the tag just under each card.
                x = Mathf.Clamp(x, 26f, W - 26f); y = Mathf.Clamp(y + 28f, 4f, H - 40f);
                if (Faces.Has(id))
                {
                    // Revealed card: a small eye where the label would be, on the part of the card that
                    // the next card does not cover.
                    GUI.DrawTexture(new Rect(x - 9f, y - 2f, 18f, 18f), Faces.EyeTexture);
                    if (Faces.ScreenRect(view, out var fr) && fr.Contains(Input.mousePosition)) hoverLabel = away ? label : null;
                    continue;
                }
                var tagStyle = t != null && t.Curse ? tagCurse : hidden || (t != null && t.Known) ? tagKnown : tagPlain;
                string shortText = hidden ? Tracker.Name(asset) : ShortLabel(t);
                int fontWas = tagStyle.fontSize;
                tagStyle.fontSize = FitFont(tagStyle, shortText, 34f);
                GUI.Label(new Rect(x - 20f, y, 40f, 40f), shortText, tagStyle);
                tagStyle.fontSize = fontWas;
                // Later cards overlap earlier ones, so the last card under the mouse is the one seen.
                if (Faces.ScreenRect(view, out var hr) && hr.Contains(Input.mousePosition)) hoverLabel = label;
            }
            if (hoverLabel != null)
            {
                // Hovering a hidden card: what is known about it, next to the cursor.
                var m = Event.current.mousePosition;
                var hc = new GUIContent(Capitalize(hoverLabel));
                var sz = box.CalcSize(hc);
                var rect = new Rect(Mathf.Min(m.x + 14f, W - sz.x - 8f), m.y + 18f, sz.x + 4f, sz.y);
                GUI.Box(rect, GUIContent.none);
                GUI.Label(rect, hc, box);
            }
            if (!panel) return;
            var sb = new StringBuilder();
            sb.Append("<b>Opponent hand: ").Append(hv.CardCount).Append("</b>  known ").Append(known);
            if (curses > 0) sb.Append("  ·  <color=#ff88ee><b>").Append(curses).Append(curses > 1 ? " Curses" : " Curse").Append("</b></color>");
            sb.Append('\n');
            // Group identical labels: "drawn T3 ×2".
            foreach (var g in labels.GroupBy(l => l)) sb.Append("• ").Append(g.Key).Append(g.Count() > 1 ? "  ×" + g.Count() : "").Append('\n');
            AppendTheirPile(sb, fight);
            var content = new GUIContent(sb.ToString().TrimEnd('\n'));
            // Long lines ("Brotherhood of the Forgotten (Oropo T5)") wrap.
            if (boxWrap == null) boxWrap = new GUIStyle(box) { wordWrap = true };
            float w = 300f, h = boxWrap.CalcHeight(content, w);
            GUI.Box(new Rect(12f, 60f, w, h), GUIContent.none);
            GUI.Label(new Rect(12f, 60f, w, h), content, boxWrap);
        }

        const int PileShown = 8;

        static void AppendTheirPile(StringBuilder sb, FightInfo fight)
        {
            // Their pile: the minions put back into it, which they will draw first or last.
            var oTop = Tracker.OnTop(Tracker.OppReturned).Where(r => r.Card != null).ToList();
            var oBottom = Tracker.AtBottom(Tracker.OppReturned).Where(r => r.Card != null).ToList();
            sb.Append("<b>Their pile: ").Append(fight.Opponent.deckCardCount).Append("</b>");
            var oNext = Tracker.NextGroup(oTop);
            if (oNext.Count > 0) sb.Append("\n<color=#88ccff>Next draw: <b>").Append(Tracker.Names(oNext)).Append("</b></color> (").Append(Tracker.TopCause(oNext[0])).Append(")")
                                   .Append(oTop.Count > oNext.Count ? ", then " + Tracker.Sequence(oTop.Skip(oNext.Count).ToList()) : "");
            if (oBottom.Count > 0) sb.Append("\n<color=#ffcc66>At the bottom:</color> ").Append(string.Join(", then ", oBottom.Select(r => Tracker.Name(r.Card))));
            // Replays only: the pile as the saved match lists it.
            var pile = ReplayHidden.Pile();
            if (pile.Count > 0)
            {
                int left = fight.Opponent.deckCardCount - Tracker.OppReturned.Count;
                sb.Append("\n<color=#ffd76a>").Append(pile.Count >= left ? "Next draws:" : "In draw order, " + pile.Count + " of " + left + " known:").Append("</color> ")
                  .Append(string.Join(", ", pile.Take(PileShown).Select(Tracker.Name)));
                if (pile.Count > PileShown) sb.Append(" <color=#aaaaaa>+").Append(pile.Count - PileShown).Append(" more</color>");
            }
            sb.Append('\n');
        }


        // "AI" beside the opponent's name in matches against the computer, including the ranked and
        // unranked matches against a hidden AI, which the game shows like a real player.
        void DrawAiNote(FightInfo fight)
        {
            bool hidden = false, ai = false;
            try { hidden = fight.OpponentIsHiddenIA; ai = hidden || fight.OpponentIsIA; } catch { }
            if (!ai) return;
            var content = new GUIContent(hidden ? "AI (hidden)" : "AI");
            var sz = badge.CalcSize(content);
            var name = OmgMain.FrontGameUI.OpponentInfo?.NickName;
            Rect r;
            if (name != null && name.gameObject.activeInHierarchy && TextScreenRect(name, out var tr))
            {
                float x = tr.xMax / scale + 8f, y = (Screen.height - tr.center.y) / scale - sz.y / 2f;
                r = new Rect(Mathf.Min(x, W - sz.x - 4f), Mathf.Clamp(y, 2f, H - sz.y - 2f), sz.x, sz.y);
            }
            else r = new Rect(12f, 30f, sz.x, sz.y);   // no name on screen: above the hand box
            GUI.Label(r, content, aiBadge);
        }

        // The number of cards in each hand, on a small stack of dark cards like the game's own
        // counters: yours left of your hand, the opponent's right of theirs.
        void DrawHandSizes(FightInfo fight)
        {
            // The numbers use the game's title font (Bernard MT Condensed), once it is loaded.
            if (stackNumber.font == null && Time.unscaledTime > nextFontLook)
            {
                nextFontLook = Time.unscaledTime + 2f;
                stackNumber.font = Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault(f => f.name.StartsWith("bernard", StringComparison.OrdinalIgnoreCase));
            }
            var front = OmgMain.FrontGameUI;
            var mine = front.AlliedInfo;
            DrawHandSize(fight.Allied.handCardCount, mine?.CardsHandView, mine?.HandDummy, left: true);
            var theirs = front.OpponentHandView;
            DrawHandSize(theirs != null ? theirs.CardCount : fight.Opponent.handCardCount, theirs, null, left: false);
        }

        const float StackW = 42f, StackH = 56f;
        Rect theirCount;                     // where the number of the opponent's cards is

        void DrawHandSize(int n, HandView hv, Transform dummy, bool left)
        {
            // From the cards resting in the hand: their outer edge, and the middle of their visible
            // part. A card being played stays in the hand's list while it flies to the board: it
            // does not count. A card under the mouse or being dragged counts at its place in the
            // hand, so the counter stays still.
            float edge = left ? float.MaxValue : float.MinValue;
            var cards = new List<(Rect r, float cy)>();
            var raised = new List<Rect>();   // where those cards are drawn meanwhile
            if (hv != null)
                foreach (var view in hv.Cards)
                    if (view != null && view.gameObject.activeInHierarchy && !LeavingHand(view) && Faces.ScreenRect(view, out var r, atRest: true))
                    {
                        float top = Mathf.Max(0f, Screen.height - r.yMax), bottom = Mathf.Min(Screen.height, Screen.height - r.yMin);
                        cards.Add((r, (top + bottom) / 2f));
                        if (Faces.ScreenRect(view, out var drawn) &&
                            (drawn.height > r.height * 1.05f || (drawn.center - r.center).magnitude > r.height * 0.05f)) raised.Add(drawn);
                    }
            float cy;
            if (cards.Count > 0)
            {
                var mid = cards.OrderBy(c => c.cy).ElementAt(cards.Count / 2);
                cy = mid.cy;
                foreach (var c in cards)
                    if (Mathf.Abs(c.cy - cy) < mid.r.height * 0.5f)
                        edge = left ? Mathf.Min(edge, c.r.xMin) : Mathf.Max(edge, c.r.xMax);
            }
            else
            {
                // No card: where the hand would be.
                Vector2 p;
                if (hv != null && ScreenPoint(hv.transform, out p) || dummy != null && ScreenPoint(dummy, out p)) { }
                else p = new Vector2(Screen.width / 2f, left ? 90f : Screen.height - 60f);
                edge = p.x; cy = Screen.height - p.y;
            }
            float x = left ? edge / scale - StackW - 16f : edge / scale + 16f;
            float y = cy / scale - StackH / 2f;
            x = Mathf.Clamp(x, 6f, W - StackW - 12f); y = Mathf.Clamp(y, 8f, H - StackH - 6f);
            if (!left) theirCount = new Rect(x, y - 4f, StackW + 8f, StackH + 6f);

            // A raised card goes over the counter. KrosPlus draws above the whole game, so the
            // counter is left out while one covers it.
            var stack = Rect.MinMaxRect(x * scale, Screen.height - (y + StackH) * scale, (x + StackW + 8f) * scale, Screen.height - (y - 7f) * scale);
            if (raised.Any(c => c.Overlaps(stack))) return;

            // The card behind, turned a little around its own centre. Built on the current matrix,
            // which holds the 1080-line scale (GUIUtility.RotateAroundPivot puts the pivot outside
            // that scale, so the card would land elsewhere on a large screen).
            var was = GUI.matrix;
            var pivot = new Vector3(x + StackW / 2f + 5f, y + StackH / 2f - 4f, 0f);
            GUI.matrix = was * Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 7f)) * Matrix4x4.Translate(-pivot);
            GUI.DrawTexture(new Rect(x + 5f, y - 4f, StackW, StackH), CardShape(false));
            GUI.matrix = was;
            GUI.DrawTexture(new Rect(x, y, StackW, StackH), CardShape(true));
            var text = n.ToString();
            var area = new Rect(x, y + 1f, StackW, StackH);
            stackNumber.normal.textColor = new Color(0f, 0f, 0f, 0.7f);
            GUI.Label(new Rect(area.x + 1.5f, area.y + 2f, area.width, area.height), text, stackNumber);
            stackNumber.normal.textColor = new Color(0.96f, 0.84f, 0.45f);
            GUI.Label(area, text, stackNumber);
        }

        static readonly FieldInfo removedFromHand = typeof(CardView).GetField("m_removedFromHand", BindingFlags.Instance | BindingFlags.NonPublic);

        // A card on its way out of the hand: played (the game's own hand layout skips it too) or
        // marked for removal.
        static bool LeavingHand(CardView view) =>
            view.IsBeingPlayed || removedFromHand != null && removedFromHand.GetValue(view) is bool b && b;

        // A card with rounded corners: dark blue in front, grey behind.
        static Texture2D cardFront, cardBack;

        static Texture2D CardShape(bool frontCard)
        {
            var have = frontCard ? cardFront : cardBack;
            if (have != null) return have;
            const int w = 84, h = 112; const float radius = 14f, border = 2.5f;
            var fill = frontCard ? new Color(0.11f, 0.13f, 0.19f, 0.97f) : new Color(0.24f, 0.26f, 0.31f, 0.95f);
            var edgeColor = frontCard ? new Color(0.27f, 0.31f, 0.42f, 1f) : new Color(0.36f, 0.38f, 0.44f, 1f);
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int py = 0; py < h; py++)
                for (int px = 0; px < w; px++)
                {
                    // Distance inside the rounded rectangle: negative outside.
                    float dx = Mathf.Max(radius - (px + 0.5f), (px + 0.5f) - (w - radius), 0f);
                    float dy = Mathf.Max(radius - (py + 0.5f), (py + 0.5f) - (h - radius), 0f);
                    float inside = radius - Mathf.Sqrt(dx * dx + dy * dy);
                    if (dx == 0f && dy == 0f) inside = Mathf.Min(Mathf.Min(px + 0.5f, w - px - 0.5f), Mathf.Min(py + 0.5f, h - py - 0.5f));
                    var c = inside < border ? edgeColor : fill;
                    c.a *= Mathf.Clamp01(inside + 0.5f);
                    t.SetPixel(px, py, c);
                }
            t.Apply();
            return frontCard ? cardFront = t : cardBack = t;
        }

        // Screen rectangle (pixels, origin bottom-left) of a UI text's visible characters.
        static bool TextScreenRect(UnityEngine.UI.Text text, out Rect r)
        {
            r = default;
            var cam = Faces.CameraFor(text.transform);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            void Add(Vector3 world)
            {
                var p = RectTransformUtility.WorldToScreenPoint(cam, world);
                x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y);
            }
            var gen = text.cachedTextGenerator;
            float ppu = Mathf.Max(text.pixelsPerUnit, 0.0001f);
            if (gen != null && gen.vertexCount > 0 && !string.IsNullOrEmpty(text.text))
                foreach (var v in gen.verts) Add(text.rectTransform.TransformPoint(v.position / ppu));
            else
            {
                var corners = new Vector3[4];
                text.rectTransform.GetWorldCorners(corners);
                foreach (var c in corners) Add(c);
            }
            r = Rect.MinMaxRect(x0, y0, x1, y1);
            return r.width > 1f && r.height > 1f;
        }

        static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        // The tag's font size at which its longest word fits the tag's width (words never break).
        static int FitFont(GUIStyle style, string text, float width)
        {
            float widest = 0f;
            foreach (var word in text.Split(' ')) widest = Math.Max(widest, style.CalcSize(new GUIContent(word)).x - style.padding.horizontal);
            if (widest <= width) return style.fontSize;
            return Math.Max(7, (int)(style.fontSize * width / widest));
        }

        static string ShortLabel(HandTag t)
        {
            if (t == null) return Tracker.Approximate || Tracker.Restored ? "?" : "start";
            if (t.Curse) return "Curse";
            var l = t.Label;
            if (l.StartsWith("drawn ")) { int p = l.IndexOf(" (", 6); return p > 0 ? l.Substring(6, p - 6) : l.Substring(6); }   // "T3"
            if (l == "opening hand") return "start";
            if (l.StartsWith("created ")) return "new " + l.Substring(8);
            if (l.StartsWith("from ")) { int sp = l.LastIndexOf(" T"); return sp > 5 ? l.Substring(5, Math.Min(sp - 5, 9)) : l; }
            int cut = l.IndexOf(" (");
            return cut > 0 ? l.Substring(0, cut) : l;
        }

        static bool ScreenPoint(Transform t, out Vector2 screen)
        {
            screen = Vector2.zero;
            var canvas = t.GetComponentInParent<Canvas>();
            Camera cam = null;
            if (canvas != null)
            {
                canvas = canvas.rootCanvas;
                if (canvas.renderMode != RenderMode.ScreenSpaceOverlay) cam = canvas.worldCamera;
            }
            else cam = Camera.main;
            if (canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                screen = t.position;
                return true;
            }
            if (cam == null) return false;
            Vector3 p = cam.WorldToScreenPoint(t.position);
            if (p.z < 0) return false;
            screen = p;
            return true;
        }
    }

    // Known cards in the opponent's hand drawn face up: a card view made by the game's own factory,
    // attached to the face-down card so it follows the hand layout. Hovering one shows a large copy
    // under the hand. The game's own hand cards are never changed.
    static class Faces
    {
        static readonly Dictionary<int, CardView> faces = new Dictionary<int, CardView>();
        static CardView preview;
        static int previewId = -1;
        static Texture2D eye;

        public static bool Has(int id) => faces.TryGetValue(id, out var f) && f != null;

        // The card behind a hidden card in the opponent's hand, when it is known: from the tracker,
        // or from the game itself (a card it received with its identity, such as one back from the
        // board). Null when it is not known.
        public static TradingCardAsset KnownAsset(CardView view, HandTag t)
        {
            if (t != null && t.Gone) return null;   // being played: the game shows it itself
            if (t != null && t.Known && t.Asset != null) return t.Asset;
            var named = ReplayHidden.Card(view.CardInstanceId.Value);   // replays only
            if (named != null) return named;
            // The game also gives a card its identity just before the opponent plays it; that
            // reveal is the game's to show, so only cards that stay in the hand get a face.
            if (OmgMain.FightInfo != null && !OmgMain.FightInfo.IsMyTurn) return null;
            try { if (view.CardInstance != null && view.CardInstance.HasTradingCard) return view.TradingCard; } catch { }
            return null;
        }



        public static void Drop(int id)
        {
            if (faces.TryGetValue(id, out var f) && f != null) UnityEngine.Object.Destroy(f.gameObject);
            faces.Remove(id);
            if (previewId == id) HidePreview();
        }

        public static void Clear()
        {
            foreach (var id in faces.Keys.ToList()) Drop(id);
            HidePreview();
        }

        static void HidePreview()
        {
            if (preview != null) UnityEngine.Object.Destroy(preview.gameObject);
            preview = null; previewId = -1;
        }

        public static CardView Make(TradingCardAsset asset, int id, Transform parent, Fighter owner)
        {
            var cv = OmgMain.PrefabFactory.CreateCardView(new CardInstance(id, asset), owner);
            cv.name = "KrosPlusFace";
            cv.transform.SetParent(parent, false);
            cv.transform.localPosition = Vector3.zero;
            cv.transform.localRotation = Quaternion.identity;
            cv.transform.localScale = Vector3.one;
            SetLayer(cv.gameObject, parent.gameObject.layer);
            cv.EnableCollider(false);
            var cg = cv.GetComponent<CanvasGroup>();
            if (cg != null) { cg.blocksRaycasts = false; cg.interactable = false; cg.alpha = 1f; }
            cv.gameObject.SetActive(true);
            // The game renders hand cards to textures in a queue; a copy outside the hand would
            // wait forever (blank white), so draw it live.
            cv.SetRttEnable(false);
            return cv;
        }

        static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayer(c.gameObject, layer);
        }

        public static Camera CameraFor(Transform t)
        {
            var canvas = t.GetComponentInParent<Canvas>();
            if (canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) return canvas.rootCanvas.worldCamera;
            return canvas != null ? null : Camera.main;
        }

        // The card's rectangle on screen (pixels, origin bottom-left), from its visual's corners.
        // atRest: at its place in the hand, even while the game shows it enlarged or dragged (the
        // game moves and scales only the card's visual, and puts it back at this position).
        public static bool ScreenRect(CardView view, out Rect r, bool atRest = false)
        {
            r = default;
            var rt = view.Visual != null ? view.Visual.transform as RectTransform : null;
            if (rt == null) rt = view.transform as RectTransform;
            if (rt == null) return false;
            var cam = CameraFor(view.transform);
            var corners = new Vector3[4];
            if (atRest && view.Visual != null && rt == view.Visual.transform && rt.parent != null)
            {
                var q = rt.rect;
                corners[0] = new Vector3(q.xMin, q.yMin); corners[1] = new Vector3(q.xMin, q.yMax); corners[2] = new Vector3(q.xMax, q.yMax); corners[3] = new Vector3(q.xMax, q.yMin);
                for (int i = 0; i < 4; i++) corners[i] = rt.parent.TransformPoint(view.OriginalVisualPosition + corners[i]);
            }
            else rt.GetWorldCorners(corners);
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var c in corners)
            {
                var p = RectTransformUtility.WorldToScreenPoint(cam, c);
                x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y);
            }
            r = Rect.MinMaxRect(x0, y0, x1, y1);
            return r.width > 2f && r.height > 2f;
        }

        public static void Update(FightInfo fight)
        {
            var hv = OmgMain.FrontGameUI.OpponentHandView;
            if (hv == null) { Clear(); return; }
            var present = new HashSet<int>();
            int hovered = -1; CardView hoveredView = null; TradingCardAsset hoveredAsset = null;
            Vector2 mouse = Input.mousePosition;
            var root = hv.transform.GetComponentInParent<Canvas>()?.rootCanvas.transform ?? hv.transform;
            CardView top = null;   // the card drawn on top under the mouse (later cards overlap earlier ones)
            foreach (var view in hv.Cards)
            {
                if (view == null || !view.gameObject.activeInHierarchy) continue;
                if (ScreenRect(view, out var cr) && cr.Contains(mouse)) top = view;
            }
            foreach (var view in hv.Cards)
            {
                if (view == null || !view.gameObject.activeInHierarchy) continue;
                int id = view.CardInstanceId.Value;
                Tracker.OppHand.TryGetValue(id, out var t);
                var asset = KnownAsset(view, t);
                if (asset == null) continue;
                // The game may know a card (Comen Goe back from the board) yet draw it face down,
                // since the opponent's hand faces away: only its visible front counts as shown.
                if (view.Front != null && view.Front.activeInHierarchy) continue;
                present.Add(id);
                if (faces.TryGetValue(id, out var face) && face != null && face.TradingCard != asset) { Drop(id); face = null; }
                if (face == null)
                {
                    // Inside the hidden card's visual: it moves with the hand layout, keeps the fan's
                    // overlap order and goes away with the card.
                    var anchor = view.Visual != null ? view.Visual.transform : view.transform;
                    face = Make(asset, id, anchor, fight.Opponent);
                    if (face.Visual != null) face.Visual.transform.localPosition = Vector3.zero;
                    faces[id] = face;
                    Debug.Log("[KrosPlus] face " + id + " " + Tracker.Name(asset));
                }
                // Same place, size and tilt as the hidden card, upside down like the rest of the hand.
                Fit(face, view, 1f, Vector2.zero);
                if (view == top) { hovered = id; hoveredView = view; hoveredAsset = asset; }
            }
            foreach (var id in faces.Keys.ToList()) if (!present.Contains(id)) Drop(id);

            if (hovered < 0) { HidePreview(); return; }
            if (previewId != hovered)
            {
                HidePreview();
                // Last on the hand's root canvas, so it draws over the board and the other cards.
                preview = Make(hoveredAsset, hovered, root, fight.Opponent);
                preview.name = "KrosPlusPreview";
                preview.transform.SetAsLastSibling();
                previewId = hovered;
            }
            // Large upright copy just under the hovered card.
            if (ScreenRect(hoveredView, out var hr))
            {
                float h = Screen.height * 0.42f;
                var center = new Vector2(Mathf.Clamp(hr.center.x, h * 0.4f, Screen.width - h * 0.4f), hr.yMin - h / 2f - Screen.height * 0.01f);
                Fit(preview, hoveredView, h / Mathf.Max(hr.height, 1f), center - hr.center, upright: true);
            }
        }

        // Turn a copy toward the camera (the opponent's cards face away from it), then scale and move
        // it so its screen rectangle matches the target card's, times zoom, shifted by offset pixels.
        static void Fit(CardView face, CardView target, float zoom, Vector2 offset, bool upright = false)
        {
            var cam = CameraFor(target.transform);
            var anchor = target.Visual != null ? target.Visual.transform : target.transform;
            var fwd = cam != null ? cam.transform.forward : Vector3.forward;
            var up = upright && cam != null ? cam.transform.up : anchor.up;
            face.transform.rotation = Quaternion.LookRotation(fwd, up);
            for (int pass = 0; pass < 2; pass++)
            {
                if (!ScreenRect(target, out var tr) || !ScreenRect(face, out var fr)) return;
                float want = tr.height * zoom;
                float ratio = want / Mathf.Max(fr.height, 1f);
                if (Mathf.Abs(ratio - 1f) > 0.01f) face.transform.localScale *= ratio;
                if (!ScreenRect(face, out fr)) return;
                var goal = tr.center + offset;
                float depth = cam != null ? cam.WorldToScreenPoint(face.transform.position).z : 0f;
                if (cam != null)
                    face.transform.position += cam.ScreenToWorldPoint(new Vector3(goal.x, goal.y, depth)) - cam.ScreenToWorldPoint(new Vector3(fr.center.x, fr.center.y, depth));
                else face.transform.position += (Vector3)(goal - fr.center);
            }
        }

        public static Texture2D EyeTexture
        {
            get
            {
                if (eye != null) return eye;
                const int n = 44;
                eye = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
                var bg = new Color(0.10f, 0.08f, 0.16f, 0.92f); var ring = new Color(0.98f, 0.80f, 0.35f, 1f);
                var white = new Color(0.97f, 0.95f, 0.90f, 1f); var iris = new Color(0.98f, 0.80f, 0.35f, 1f); var clear = new Color(0, 0, 0, 0);
                float c = (n - 1) / 2f;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = x - c, dy = y - c, d = Mathf.Sqrt(dx * dx + dy * dy);
                        Color col = d > c ? clear : d > c - 3f ? ring : bg;
                        // Almond: inside two circular arcs.
                        float a1 = Mathf.Sqrt(dx * dx + (dy - 11f) * (dy - 11f)), a2 = Mathf.Sqrt(dx * dx + (dy + 11f) * (dy + 11f));
                        if (a1 < 19f && a2 < 19f) col = white;
                        if (d < 7f) col = iris;
                        if (d < 3.5f) col = bg;
                        eye.SetPixel(x, y, col);
                    }
                eye.Apply();
                return eye;
            }
        }
    }

    // Added to your draw pile's object so a click on it opens or closes the pile list.
    public class PileClick : MonoBehaviour
    {
        public Overlay Owner;
        void OnMouseUpAsButton() { if (Owner != null && !Covered()) Owner.TogglePile(); }

        static readonly List<RaycastResult> hits = new List<RaycastResult>();

        // Unity tells the pile about a click even when something is drawn over it: a card of the
        // mulligan, a card of the hand, a button or a window. Those clicks are not for the pile.
        bool Covered()
        {
            var ui = UICreator.Instance;
            var mulligan = ui != null ? ui.GetUI<MulliganUI>(ResourcesLoader.UIMenu.MulliganUI) : null;
            if (mulligan != null && mulligan.gameObject.activeInHierarchy) return true;
            var events = EventSystem.current;
            if (events == null) return false;
            hits.Clear();
            events.RaycastAll(new PointerEventData(events) { position = Input.mousePosition }, hits);
            return hits.Any(h => h.gameObject != null && !h.gameObject.transform.IsChildOf(transform) && (h.gameObject.GetComponentInParent<UnityEngine.UI.Selectable>() != null
                                                          || h.gameObject.GetComponentInParent<CardView>() != null));
        }
    }
}
