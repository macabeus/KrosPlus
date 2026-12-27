// The decks of a saved match, on a page like the deck browser's, over the match history: the
// player's whole deck, saved with the match, and the cards of the opponent's deck that the match
// showed. The game never sends the opponent's deck, so that list is only what was seen, and the
// page says so. For a draft, also the cards offered and taken at each pick.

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

        // The gods drawn in that draft, in order: the ones turned down, then the one kept.
        public static List<string> Gods(Sqlite db, long match)
        {
            var row = db.Query("SELECT d.gods_refused, d.god FROM drafts d JOIN matches m ON m.draft_id = d.id WHERE m.id = ?", match).FirstOrDefault();
            return row == null ? new List<string>()
                : ((row[0] as string) ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Append(row[1] as string).ToList();
        }

        // The picks of the draft a match was played in: the cards taken, then those left.
        public static List<(List<TradingCardAsset> taken, List<TradingCardAsset> left)> Picks(Sqlite db, long match) =>
            db.Query(@"SELECT d.pick, d.card_id, d.picked FROM draft_cards d JOIN matches m ON m.draft_id = d.draft_id
                       WHERE m.id = ? ORDER BY d.pick, d.slot", match)
                .Select(r => (pick: (long)r[0], card: Tracker.Card(Convert.ToUInt32(r[1], CultureInfo.InvariantCulture)), taken: (long)r[2] == 1)).Where(r => r.card != null)
                .GroupBy(r => r.pick).Where(g => g.Any(r => r.taken))
                .Select(g => (g.Where(r => r.taken).Select(r => r.card).ToList(), g.Where(r => !r.taken).Select(r => r.card).ToList())).ToList();
    }

    public partial class ReplayUI
    {
        enum MatchPage { Theirs, Mine, Draft }

        GameObject matchPage;
        Entry matchShown;
        MatchPage matchView;
        bool matchWaits;                         // for the game's card row, which comes with the filters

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
            if (matchWaits && deckCard != null) OpenMatchDecks(matchShown, matchView);
            UpdateCard();
        }

        void OpenMatchDecks(Entry e, MatchPage view)
        {
            bool theirs = view == MatchPage.Theirs, draft = view == MatchPage.Draft;
            CloseMatchDecks();
            historyFilters.CloseList();
            matchShown = e; matchView = view; matchWaits = deckCard == null;
            matchPage = DeckPage(table);
            var p = matchPage.transform;

            string deckName = null, failed = null;
            var cards = new List<(TradingCardAsset card, int count)>();
            var picks = new List<(List<TradingCardAsset> taken, List<TradingCardAsset> left)>();
            var gods = new List<string>();
            try
            {
                using (var db = HistoryDb.Open(readOnly: true))
                {
                    long id = (long)e.Row[0];
                    if ((e.Row[2] as string) == "Draft") picks = MatchDecks.Picks(db, id);
                    if (draft) gods = MatchDecks.Gods(db, id);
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

            string who = draft ? "DRAFT PICKS" : theirs ? "OPPONENT'S DECK" : string.IsNullOrEmpty(deckName) ? "YOUR DECK" : deckName.ToUpperInvariant();
            Label(p, who, 40, TextAnchor.MiddleCenter, titleColor, 0, 378, 1200, 60, title: true);
            Label(p, (theirs ? (e.Theirs ?? "?") + (e.Opponent == "" ? "" : " · " + e.Opponent) : (e.Mine ?? "?") + " · against " + (e.Theirs ?? "?"))
                     + " · " + e.Mode + " · " + When(e.Row[1] as string) + " · " + e.Result,
                  20, TextAnchor.MiddleCenter, Pale, 0, 332, 1200, 30);

            int n = draft ? picks.Count : cards.Sum(c => c.count);
            // Every deck of the game has 45 cards, but a dungeon's opponent may not.
            string of = (e.Row[2] as string) == "DungeonRoom" ? "" : " of 45";
            if (failed == null && (theirs || n > 0))
                Label(p, draft ? n + (n == 1 ? " pick" : " picks") : !theirs ? n + " cards" : n + of + (n == 1 && of == "" ? " card seen" : " cards seen"), 34, TextAnchor.MiddleCenter, Bright, 0, 292, 1200, 42, title: true);

            if (failed != null || matchWaits || n == 0)
                Label(p, failed ?? (n == 0 ? (theirs ? "The match showed no card of this deck." : "Your deck was not saved with this match.") : "Loading the cards..."), 26, TextAnchor.MiddleCenter, Bright, 0, 0, 900, 60);
            else if (draft) PickList(p, gods, picks);
            else
                CardGrid(p, cards, (rows, card, count, x, y) => KeepName(GameRow(rows, card, count, x, y, CardRowScale, out float right), right));

            if (failed == null && theirs)
                Label(p, "Only the cards and copies the match showed. Cards made during the match are left out.", 20, TextAnchor.MiddleCenter, Pale, 0, -306, 1200, 32);
            if (failed == null && draft)
                Label(p, picks.All(k => k.left.Count == 0) ? "Only the cards you took: the ones offered with them were not recorded."
                                                           : "The cards you took come first; what is faded you turned down.", 20, TextAnchor.MiddleCenter, Pale, 0, -306, 1200, 32);

            var buttons = new List<(string, float, Action, bool)>();
            if (!theirs) buttons.Add(("OPPONENT'S DECK", 300f, () => OpenMatchDecks(e, MatchPage.Theirs), true));
            if (view != MatchPage.Mine) buttons.Add(("YOUR DECK", 300f, () => OpenMatchDecks(e, MatchPage.Mine), true));
            if (!draft && picks.Count > 0) buttons.Add(("DRAFT PICKS", 300f, () => OpenMatchDecks(e, MatchPage.Draft), true));
            buttons.Add(("BACK", 190f, CloseMatchDecks, true));
            ButtonRow(p, buttons);
        }

        // The gods drawn, then each pick under its number, in the three columns of the deck pages.
        void PickList(Transform page, List<string> gods, List<(List<TradingCardAsset> taken, List<TradingCardAsset> left)> picks)
        {
            const float head = 40f, gap = 14f, godLine = 96f;
            var rows = ScrollList(page, -2f);
            rows.parent.GetComponent<Image>().color = Color.clear;   // still catches the wheel
            float y = 0f;
            void Head(string text)
            {
                var title = Label(rows, text, 24, TextAnchor.MiddleLeft, new Color(0.55f, 0.75f, 1f), 0, 0, 1200, head, title: true).rectTransform;
                title.anchorMin = title.anchorMax = new Vector2(0.5f, 1f);
                title.anchoredPosition = new Vector2(0, y - head / 2f);
                y -= head;
            }

            if (gods.Count > 0)
            {
                Head("GOD");
                for (int i = 0; i < gods.Count; i++)
                {
                    bool kept = i == gods.Count - 1;
                    var slot = Node("God", rows);
                    Place(slot, 0, 0, CardRowW * CardRowScale, godLine);
                    var at = (RectTransform)slot.transform;
                    at.anchorMin = at.anchorMax = new Vector2(0.5f, 1f);
                    at.anchoredPosition = new Vector2((i - 1) * CardColumn, y - godLine / 2f);
                    var picture = Node("Picture", slot.transform).AddComponent<Image>();
                    picture.sprite = FilterBar.GodPicture(gods[i]); picture.preserveAspect = true; picture.raycastTarget = false;
                    picture.enabled = picture.sprite != null;
                    Place(picture.gameObject, -145, 0, 86, 86);
                    Label(slot.transform, gods[i] ?? "?", 32, TextAnchor.LowerLeft, Color.white, 45, 20, 270, 40, title: true);
                    Label(slot.transform, kept ? "Chosen" : "Turned down", 20, TextAnchor.UpperLeft, kept ? new Color(0.55f, 0.95f, 0.45f) : Pale, 45, -18, 270, 30);
                    if (!kept) slot.AddComponent<CanvasGroup>().alpha = 0.45f;
                }
                y -= godLine + gap;
            }

            for (int k = 0; k < picks.Count; k++)
            {
                Head("PICK " + (k + 1));
                foreach (var (cards, taken) in new[] { (picks[k].taken, true), (picks[k].left, false) })
                {
                    for (int i = 0; i < cards.Count; i++)
                    {
                        var row = GameRow(rows, cards[i], 1, (i % 3 - 1) * CardColumn, y - (i / 3 + 0.5f) * CardLine, CardRowScale, out float right);
                        KeepName(row, right);
                        if (!taken) (row.GetComponent<CanvasGroup>() ?? row.gameObject.AddComponent<CanvasGroup>()).alpha = 0.45f;
                    }
                    y -= (cards.Count + 2) / 3 * CardLine;
                }
                y -= gap;
            }
            rows.sizeDelta = new Vector2(0, -y);
        }
    }
}
