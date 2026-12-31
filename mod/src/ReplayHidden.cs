// Replays only: the opponent's hidden cards that the saved match identifies.
//
// A card keeps its instance id all match, so one they play, or show in any other way, later in the
// saved match is known from the moment they hold it. Some saved messages also name a hidden card.
// Once a match is over that is useful to study it, so a replay shows those cards. During a match it would be
// cheating: this class reads nothing but the saved match of the replay being watched, only when that
// match has a result, and holds nothing at any other time. Keep it that way.

using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Ankama.OMG.Games.Data.Events;
using Ankama.OMG.Games.GamesInitPublicProtocol;
using Assets.Code.Game.Events;
using Assets.Code.Game.Main;
using UnityEngine;
using com.ankama.omg.data;

namespace KrosPlus
{
    static class ReplayHidden
    {
        static readonly Dictionary<int, uint> named = new Dictionary<int, uint>();   // card instance -> card
        static readonly HashSet<int> outOfPile = new HashSet<int>();                 // instances seen outside their pile
        static List<int> order = new List<int>();                                    // the opponent's pile, next draw first
        static readonly List<int> listing = new List<int>();
        static GameEvent listingParent;
        const int MinListing = 3;   // fewer cards say nothing about the order

        // The replay bar's HIDE CARDS button: to watch without knowing. Kept until the game closes.
        public static bool Shown { get; private set; } = true;
        public static void Toggle() { Shown = !Shown; }

        static bool On => Shown && named.Count > 0 && Replayer.Active;

        public static void Clear()
        {
            named.Clear(); outOfPile.Clear(); listing.Clear(); listingParent = null;
            order = new List<int>();
        }

        // Called when a replay starts, with its saved messages.
        public static void Load(long matchId, List<SavedMessage> messages)
        {
            Clear();
            using (var db = HistoryDb.Open(readOnly: true))
            {
                if (db == null) return;
                if (!db.Query("SELECT 1 FROM matches WHERE id = ? AND result IS NOT NULL", matchId).Any()) return;
                // Every card that was moved or played openly. A card made during the match (a Loot, a Curse, an Orb)
                // is named only when it is played, not by its move out of the hand.
                foreach (var row in db.Query("SELECT DISTINCT instance, card_id FROM events WHERE match_id = ? AND type IN ('CardMoved', 'CardToBePlayed', 'CardPlayed') AND instance IS NOT NULL AND card_id IS NOT NULL", matchId))
                    named[System.Convert.ToInt32(row[0])] = System.Convert.ToUInt32(row[1]);
                // A cost change gives the card it applies to.
                Read(db, matchId, "PlayerCardCostModified", "RelatedCardInstance", "RelatedTradingCard");
            }
            foreach (var m in messages)
                if (m.Message is MulliganDoneByOpponentEvent done) foreach (var id in done.FinalCardsIds) outOfPile.Add(id);
            Debug.Log("[KrosPlus] replay: " + named.Count + " cards identified by the saved match");
        }

        static void Read(Sqlite db, long matchId, string type, string instanceField, string cardField)
        {
            var instance = new Regex("\"" + instanceField + "\":(\\d+)");
            var card = new Regex("\"" + cardField + "\":(\\d+)");
            foreach (var row in db.Query("SELECT data FROM events WHERE match_id = ? AND type = ?", matchId, type))
            {
                if (!(row[0] is string json)) continue;
                var i = instance.Match(json); var c = card.Match(json);
                if (!i.Success || !c.Success) continue;
                uint id = uint.Parse(c.Groups[1].Value);
                if (id != 0) named[int.Parse(i.Groups[1].Value)] = id;
            }
        }

        // The card behind an instance, or null.
        public static TradingCardAsset Card(int instance) =>
            On && named.TryGetValue(instance, out var id) ? Tracker.Card(id) : null;

        // The opponent's pile as far as it is known, next draw first.
        public static List<TradingCardAsset> Pile() =>
            On ? order.Select(Card).Where(c => c != null).ToList() : new List<TradingCardAsset>();

        // Follows the replayed events. An effect that changes the cost of every card in the pile goes
        // through it in draw order; the longest such list is kept, less the cards that left since.
        public static void Observe(GameEvent evt, GameEvent parent)
        {
            if (named.Count == 0 || !Replayer.Active) return;
            var fight = OmgMain.FightInfo;
            if (fight == null) return;
            if (evt is CardMovedEvent mv)
            {
                var to = CardMovedExecutor.RelativeToMe((CardLocation)mv.CardLocationTo, mv.ConcernedFighter);
                if (to == CardLocation.OwnPile || to == CardLocation.OpponentPile) outOfPile.Remove(mv.Card);
                else outOfPile.Add(mv.Card);
                order.Remove(mv.Card);   // a card put back is listed by the tracker, on top or at the bottom
                return;
            }
            if (!(evt is PlayerCardCostModifiedEvent cost) || !cost.RelatedCardInstance.HasValue) return;
            if (fight.GetSide(cost.ConcernedPlayer).IsMine()) return;
            if (parent == null || !ReferenceEquals(parent, listingParent)) { listing.Clear(); listingParent = parent; }
            int card = cost.RelatedCardInstance.Value;
            if (outOfPile.Contains(card) || listing.Contains(card) || Tracker.OppReturned.Any(r => r.Instance == card)) return;
            listing.Add(card);
            if (listing.Count >= MinListing && listing.Count >= order.Count) order = new List<int>(listing);
        }
    }
}
