// The decks of a saved match, on a page like the deck browser's, over the match history: the
// player's whole deck, saved with the match, and the cards of the opponent's deck that the match
// showed. The game never sends the opponent's deck, so that list is only what was seen, and the
// page says so.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using com.ankama.omg.data;

namespace KrosPlus
{
    static class MatchDecks
    {
        // The cards of the opponent's deck that a match showed, with the copies seen (the view
        // match_cards, in HistorySchema.cs, tells them from the cards made during the match).
        public static List<(TradingCardAsset card, int count)> Seen(Sqlite db, long match) =>
            db.Query("SELECT data_id, seen FROM match_cards WHERE match_id = ? AND side = 'opponent' AND seen > 0", match)
                .Select(r => (card: DeckSite.Asset(Convert.ToUInt32(r[0], CultureInfo.InvariantCulture)), Convert.ToInt32(r[1], CultureInfo.InvariantCulture)))
                .Where(c => c.card != null).ToList();

        // A deck as the history saves it (matches.deck_cards). The prints of a card count together.
        public static List<(TradingCardAsset card, int count)> Saved(string json) =>
            JsonConvert.DeserializeObject<List<SiteCard>>(json).Select(c => (card: Tracker.Card(c.id), c.count)).Where(c => c.card?.CardData != null)
                .GroupBy(c => c.card.CardData.Id.Value).Select(g => (g.Last().card, g.Sum(c => c.count))).ToList();
    }

    public partial class ReplayUI
    {
        GameObject matchPage;
        Entry matchShown;
        bool matchTheirs, matchWaits;            // for the game's card row, which comes with the filters

        void CloseTable()
        {
            CloseMatchDecks();
            CloseConfirm();
            table.SetActive(false);
        }

        void CloseMatchDecks()
        {
            matchShown = null; matchWaits = false;
            if (matchPage == null) return;
            HideCard();
            Destroy(matchPage);
            matchPage = null;
            table.transform.Find("Panel").gameObject.SetActive(true);
        }

        void UpdateMatchDecks()
        {
            if (matchPage == null) return;
            if (matchWaits && deckCard != null) OpenMatchDecks(matchShown, matchTheirs);
            UpdateCard();
        }

        void OpenMatchDecks(Entry e, bool theirs)
        {
            CloseMatchDecks();
            historyFilters.CloseList();
            matchShown = e; matchTheirs = theirs; matchWaits = deckCard == null;
            matchPage = DeckPage(table);
            var p = matchPage.transform;

            string deckName = null, failed = null;
            var cards = new List<(TradingCardAsset card, int count)>();
            try
            {
                using (var db = HistoryDb.Open(readOnly: true))
                {
                    long id = (long)e.Row[0];
                    if (theirs) cards = MatchDecks.Seen(db, id);
                    else
                    {
                        var row = db.Query("SELECT deck_name, deck_cards FROM matches WHERE id = ?", id).First();
                        deckName = row[0] as string;
                        if (row[1] is string saved) cards = MatchDecks.Saved(saved);
                    }
                }
            }
            catch (Exception x) { failed = "The deck could not be read."; Debug.LogWarning("[KrosPlus] match decks: " + x); }

            string who = theirs ? "OPPONENT'S DECK" : string.IsNullOrEmpty(deckName) ? "YOUR DECK" : deckName.ToUpperInvariant();
            Label(p, who, 40, TextAnchor.MiddleCenter, titleColor, 0, 378, 1200, 60, title: true);
            Label(p, (theirs ? (e.Theirs ?? "?") + (e.Opponent == "" ? "" : " · " + e.Opponent) : (e.Mine ?? "?") + " · against " + (e.Theirs ?? "?"))
                     + " · " + e.Mode + " · " + When(e.Row[1] as string) + " · " + e.Result,
                  20, TextAnchor.MiddleCenter, Pale, 0, 332, 1200, 30);

            int n = cards.Sum(c => c.count);
            // Every deck of the game has 45 cards, but a dungeon's opponent may not.
            string of = (e.Row[2] as string) == "DungeonRoom" ? "" : " of 45";
            if (failed == null && (theirs || n > 0))
                Label(p, !theirs ? n + " cards" : n + of + (n == 1 && of == "" ? " card seen" : " cards seen"), 34, TextAnchor.MiddleCenter, Bright, 0, 292, 1200, 42, title: true);

            if (failed != null || matchWaits || n == 0)
                Label(p, failed ?? (n == 0 ? (theirs ? "The match showed no card of this deck." : "Your deck was not saved with this match.") : "Loading the cards..."), 26, TextAnchor.MiddleCenter, Bright, 0, 0, 900, 60);
            else
                CardGrid(p, cards, (rows, card, count, x, y) => KeepName(GameRow(rows, card, count, x, y, CardRowScale, out float right), right));

            if (failed == null && theirs)
                Label(p, "Only the cards and copies the match showed. Cards made during the match are left out.", 20, TextAnchor.MiddleCenter, Pale, 0, -306, 1200, 32);
            ButtonRow(p, new List<(string, float, Action, bool)>
            {
                (theirs ? "YOUR DECK" : "OPPONENT'S DECK", 300f, () => OpenMatchDecks(e, !theirs), true),
                ("BACK", 190f, CloseMatchDecks, true),
            });
        }
    }
}
