// The deck browser: a FIND DECKS button beside the game's MODIFY and DUPLICATE, on the collection's
// deck screen and on the one that starts a match, opens a window with the decks of krosmaga.tools (DeckSite.cs), and how many of each deck's cards the
// player has. VIEW shows a deck's cards; OPEN IN EDITOR hands the ones the player has to the game's
// own deck editor, as the game's DUPLICATE does. Nothing is saved until the player saves it there.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Assets.Code.Game.Main;
using UnityEngine;
using UnityEngine.UI;
using com.ankama.omg.data;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        const string Newest = "Newest", MostLiked = "Most liked", MostOwned = "Cards I own";
        const float DeckRowH = 60f;
        const int MaxDecks = 150, MaxName = 40;   // 40: the editor's own limit

        GameObject findButton, browser, deckPanel, deckRetry, deckHeader;
        RectTransform deckRows;
        Text deckMessage, deckFooter;
        List<SiteDeck> decksShown = new List<SiteDeck>(), decksFound = new List<SiteDeck>();
        readonly Dictionary<SiteDeck, Text> ownedTexts = new Dictionary<SiteDeck, Text>();
        SiteDeck viewed;
        Deck imported;
        bool wasLoading, sortPending;

        static readonly Filter siteGod = new Filter { Title = "GOD", All = "All gods", Of = e => ((SiteDeck)e).God.ToString(), Gods = true };
        static readonly Filter siteTag = new Filter { Title = "TAG", All = "All tags", Many = e => ((SiteDeck)e).tags.Select(t => t.title) };
        static readonly Filter siteOrder = new Filter { Title = "ORDER", Fixed = new[] { Newest, MostLiked, MostOwned }, Value = Newest, Default = Newest };

        readonly FilterBar deckFilters = new FilterBar
        {
            Hint = "Deck or author", SearchIn = e => ((SiteDeck)e).name + "\n" + ((SiteDeck)e).owner, SearchWidth = 240f, MoreWidth = 230f,
            Filters = new List<Filter> { siteGod, siteTag, siteOrder },
        };

        static readonly Color Pale = new Color(0.6f, 0.64f, 0.78f), Bright = new Color(0.95f, 0.96f, 1f),
            Good = new Color(0.55f, 0.95f, 0.45f), Near = new Color(1f, 0.85f, 0.35f), Lacking = new Color(1f, 0.55f, 0.55f);

        // ---- every frame -------------------------------------------------------------------

        void UpdateBrowser()
        {
            var state = MainStateMachine.Instance != null ? MainStateMachine.Instance.CurrentState : null;
            AskToSave(state);
            if (DeckScreen(state) == null) { if (browser != null && browser.activeSelf) CloseBrowser(); return; }
            if (findButton == null) MakeFindButton();
            EnsureLook();
            if (browser == null || !browser.activeSelf) return;

            deckFilters.Update();
            UpdateContains();
            if (wasLoading != DeckSite.Loading) { wasLoading = DeckSite.Loading; FillDecks(); }
            AskForCards();
            // The game's row comes with the filters; a deck opened before that is waiting for it.
            if (viewed != null && cardRows == null && viewed.cards != null && deckCard != null) OpenDeck(viewed);
            UpdateCard();
        }

        // The two screens where the player's own decks are made: the collection's and the match's.
        // Not those of dungeons, tournaments and challenges to a friend (a kind of MatchMakingState),
        // which have their own rules.
        static IDeckSelectionState DeckScreen(MainStateBehaviour state) =>
            state is DeckSelectionState || state?.GetType() == typeof(MatchMakingState) ? (IDeckSelectionState)state : null;

        // ---- the button on the deck screen -------------------------------------------------

        // Looked for on every frame: the game makes the screen a few frames before it opens it, so
        // the button is there from the start, with the others.
        void MakeFindButton()
        {
            var screen = UICreator.Instance.GetUI<MatchmakingUI>(ResourcesLoader.UIMenu.MatchmakingUI);
            var decks = screen != null ? screen.DeckSelectionUI : null;
            var duplicate = decks != null ? typeof(DeckSelection).GetField("m_cloneButton", Field)?.GetValue(decks) as Button : null;
            // The button with its outline is one element of a row that lays itself out.
            var element = duplicate != null ? duplicate.GetComponentInParent<LayoutElement>(true) : null;
            if (element == null) return;
            findButton = Copy(element.gameObject, element.transform.parent);
            findButton.name = "KrosPlus find decks";
            foreach (var t in findButton.GetComponentsInChildren<Text>(true))
            {
                t.text = "FIND DECKS";
                if (!t.resizeTextForBestFit) { t.resizeTextMaxSize = t.fontSize; t.resizeTextMinSize = 14; t.resizeTextForBestFit = true; }
            }
            foreach (var b in findButton.GetComponentsInChildren<Button>(true)) { b.interactable = true; b.onClick.AddListener(() => OpenBrowser(screen.God)); }
            Debug.Log("[KrosPlus] find decks button added");
        }

        // ---- the list ----------------------------------------------------------------------

        // Only here, on the player's click, is the site first contacted.
        void OpenBrowser(God god)
        {
            EnsureLook();
            if (!looked) return;
            EnsureCanvas();
            if (browser == null) MakeBrowser();
            deckFilters.UI = this;
            deckFilters.Changed = () => FillDecks();
            deckFilters.More = MakeContains;
            deckFilters.MoreFiltering = () => wantedCards.Count > 0;
            deckFilters.MoreReset = ClearContains;
            deckFilters.CloseList();
            siteGod.Value = god == God.None ? null : god.ToString();
            CloseDeck();
            browser.SetActive(true);
            LoadDecks();
            StartCoroutine(deckFilters.Load(browser));
        }

        void LoadDecks()
        {
            DeckSite.AskAgain();
            // The collection may have changed since; a deck that did not come is asked for again.
            foreach (var d in DeckSite.Decks ?? new List<SiteDeck>()) { d.Owned = -1; if (d.Failed) d.Asked = d.Failed = false; }
            StartCoroutine(DeckSite.LoadList());
            if (wantedCards.Count > 0 && containing == null && !lookingFor) AskContaining();
            wasLoading = DeckSite.Loading;
            FillDecks();
        }

        void CloseBrowser() { CloseSuggestions(); deckFilters.CloseList(); CloseDeck(); browser.SetActive(false); }

        void EscapeBrowser()
        {
            if (deckPanel != null) CloseDeck();
            else if (!EscapeContains() && !deckFilters.Escape()) CloseBrowser();
        }

        static List<Col> DeckColumns()
        {
            var list = new List<Col>();
            float x = -620f;
            void Add(string t, float w, TextAnchor a = TextAnchor.MiddleLeft) { list.Add(new Col { Title = t, X = x + w / 2f, W = w, Align = a }); x += w; }
            Add("", 70, TextAnchor.MiddleCenter); Add("DECK", 440); Add("TAGS", 260); Add("DATE", 140);
            Add("LIKES", 80, TextAnchor.MiddleCenter); Add("YOU OWN", 120, TextAnchor.MiddleCenter); Add("", 130, TextAnchor.MiddleCenter);
            return list;
        }

        void MakeBrowser()
        {
            var panel = Window("Decks", 1320, 880, CloseBrowser, out browser);
            Label(panel.transform, "FIND DECKS", 52, TextAnchor.MiddleCenter, titleColor, 0, 375, 900, 70, title: true);
            Btn(panel.transform, "CLOSE", 0, -385, 200, 58, CloseBrowser, 26, pink: true);
            var header = deckHeader = Node("Header", panel.transform);
            Place(header, 0, 243, 1240, 40);
            foreach (var c in DeckColumns()) Label(header.transform, c.Title, 24, c.Align, new Color(0.55f, 0.75f, 1f), c.X, 0, c.W, 40, title: true);
            deckRows = ScrollList(panel.transform);
            deckMessage = Label(panel.transform, "", 26, TextAnchor.MiddleCenter, Bright, 0, -32, 1100, 90);
            Btn(panel.transform, "TRY AGAIN", 0, -115, 200, 54, LoadDecks, 22);
            deckRetry = panel.transform.Find("KrosPlus TRY AGAIN").gameObject;
            deckFooter = Label(panel.transform, "", 16, TextAnchor.MiddleCenter, Pale, 0, -337, 1240, 30);
        }

        void FillDecks(bool fromTop = true)
        {
            foreach (Transform t in deckRows) Destroy(t.gameObject);
            ownedTexts.Clear();
            decksShown = new List<SiteDeck>(); decksFound = new List<SiteDeck>(); sortPending = false;
            var all = DeckSite.Decks;
            if (all != null)
            {
                // The most used tags: the list has to fit the screen.
                siteTag.Fixed = all.SelectMany(d => d.tags.Select(t => t.title)).Where(t => t.Length > 0).GroupBy(t => t)
                    .OrderByDescending(g => g.Count()).Take(12).Select(g => g.Key).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToArray();
                deckFilters.Fill(all);
                decksFound = all.Where(deckFilters.Passes).Where(HasWanted).ToList();
                if (siteOrder.Value == MostLiked) decksFound = decksFound.OrderByDescending(d => d.favoriteCount).ToList();
                else if (siteOrder.Value == MostOwned)
                {
                    // Needs every deck's cards: for one god at a time, to spare the site.
                    sortPending = siteGod.Value != null && !DeckSite.Down && decksFound.Any(d => d.cards == null && !d.Failed);
                    foreach (var d in decksFound) DeckSite.Count(d);
                    if (siteGod.Value != null) decksFound = decksFound.OrderByDescending(d => d.Owned).ToList();
                }
            }

            bool looking = all != null && wantedCards.Count > 0 && containing == null;   // for the decks with those cards
            bool needsGod = siteOrder.Value == MostOwned && siteGod.Value == null;
            deckMessage.text = all == null ? (DeckSite.Loading ? "Loading the decks..." : "krosmaga.tools could not be reached.")
                : looking ? (lookingFor ? "Looking for the decks with these cards..." : "krosmaga.tools could not be reached.")
                : needsGod ? "Choose a god to order the decks by the cards you own."
                : sortPending ? "Checking the decks against your collection..."
                : decksFound.Count == 0 ? "No deck fits these filters." : "";
            deckRetry.SetActive((all == null && !DeckSite.Loading) || (looking && !lookingFor));
            if (looking) { sortPending = false; decksFound.Clear(); }
            else if (!needsGod && !sortPending) decksShown = decksFound.Take(MaxDecks).ToList();
            deckFooter.text = all == null || looking ? "" : (decksFound.Count == all.Count ? "" : decksFound.Count + " of ") + all.Count + " decks from krosmaga.tools"
                + (decksShown.Count > 0 && decksFound.Count > MaxDecks ? " · the first " + MaxDecks + " are listed" : "");

            deckRows.sizeDelta = new Vector2(0, decksShown.Count * DeckRowH);
            if (fromTop) deckRows.anchoredPosition = Vector2.zero;
            for (int i = 0; i < decksShown.Count; i++) DeckRow(decksShown[i], i);
        }

        void DeckRow(SiteDeck d, int i)
        {
            var cols = DeckColumns();
            var row = Row(deckRows, i, DeckRowH).transform;
            Text Cell(int c, string s, int size, Color color, float y = 0f, float h = DeckRowH) =>
                Label(row, s, size, cols[c].Align, color, cols[c].X, y, cols[c].W - 10, h);
            var picture = FilterBar.GodPicture(d.God.ToString());
            if (picture != null)
            {
                var img = Node("God", row).AddComponent<Image>();
                img.sprite = picture; img.preserveAspect = true; img.raycastTarget = false;
                Place(img.gameObject, cols[0].X, 0, DeckRowH - 8f, DeckRowH - 8f);
            }
            Cell(1, d.name, 22, Bright, 11, 30);
            Cell(1, "by " + d.owner, 16, Pale, -15, 24);
            Cell(2, string.Join(", ", d.tags.Select(t => t.title)), 16, Pale);
            Cell(3, d.Date, 18, Bright);
            Cell(4, d.favoriteCount > 0 ? d.favoriteCount.ToString() : "–", 20, Bright);
            ownedTexts[d] = Cell(5, "", 24, Pale);
            ShowOwned(d);
            Btn(row, "VIEW", cols[6].X, 0, 110, 46, () => { DeckSite.AskAgain(); if (d.Failed) d.Asked = d.Failed = false; OpenDeck(d); }, 20);
        }

        void ShowOwned(SiteDeck d)
        {
            if (!ownedTexts.TryGetValue(d, out var t) || t == null) return;
            DeckSite.Count(d);
            t.text = d.cards == null ? (d.Failed ? "–" : "...") : d.Owned + "/" + d.Total;
            t.color = OwnedColor(d);
        }

        static Color OwnedColor(SiteDeck d) => d.cards == null ? Pale : d.Owned == d.Total ? Good : d.Owned * 10 >= d.Total * 9 ? Near : Lacking;

        // The cards of the decks in view, or of every deck found when the order needs them.
        void AskForCards()
        {
            if (DeckSite.Busy || DeckSite.Down) return;
            SiteDeck next = null;
            if (viewed != null && !viewed.Asked) next = viewed;
            else if (sortPending) next = decksFound.FirstOrDefault(d => !d.Asked);
            else if (decksShown.Count > 0)
            {
                int first = Mathf.Max(0, Mathf.FloorToInt(deckRows.anchoredPosition.y / DeckRowH));
                next = decksShown.Skip(first).Take(10).FirstOrDefault(d => !d.Asked);
            }
            if (next != null) StartCoroutine(DeckSite.LoadCards(next, () => CardsCame(next)));
        }

        void CardsCame(SiteDeck d)
        {
            if (browser == null || !browser.activeSelf) return;
            ShowOwned(d);
            if (viewed == d) OpenDeck(d);
            if (!sortPending) return;
            int left = decksFound.Count(x => x.cards == null && !x.Failed);
            if (left == 0 || DeckSite.Down) FillDecks();
            else deckMessage.text = "Checking the decks against your collection... " + (decksFound.Count - left) + " of " + decksFound.Count;
        }

        // ---- one deck ----------------------------------------------------------------------

        void CloseDeck()
        {
            viewed = null;
            CloseConfirm();
            HideCard();
            if (deckPanel != null) { Destroy(deckPanel); deckPanel = null; }
            browser.transform.Find("Panel").gameObject.SetActive(true);
        }

        // In place of the list, which keeps its filters and its place for BACK.
        void OpenDeck(SiteDeck d)
        {
            if (viewed != d && !buying) buyNote = null;
            float at = viewed == d && cardRows != null ? cardRows.anchoredPosition.y : 0f;
            CloseDeck();
            deckFilters.CloseList();
            CloseSuggestions();
            viewed = d;
            browser.transform.Find("Panel").gameObject.SetActive(false);
            deckPanel = Node("Deck", browser.transform);
            Place(deckPanel, 0, 0, 1320, 880);
            Frame(deckPanel);
            deckPanel.AddComponent<Button>().transition = Selectable.Transition.None;
            var p = deckPanel.transform;

            Label(p, d.name.ToUpperInvariant(), 40, TextAnchor.MiddleCenter, titleColor, 0, 378, 1200, 60, title: true);
            Label(p, d.God + " · by " + d.owner + " · " + d.Date + (d.tags.Count > 0 ? " · " + string.Join(", ", d.tags.Select(t => t.title)) : ""),
                  20, TextAnchor.MiddleCenter, Pale, 0, 332, 1200, 30);
            void Buttons(params (string label, float w, Action go, bool usable)[] first) =>
                ButtonRow(p, first.Where(b => b.go != null).Append(("WEBSITE", 190f, () => Application.OpenURL(d.Page), true)).Append(("BACK", 190f, CloseDeck, true)).ToList());

            if (d.cards == null || deckCard == null)
            {
                Label(p, d.Failed ? "The cards could not be loaded." : "Loading the cards...", 26, TextAnchor.MiddleCenter, Bright, 0, 0, 900, 60);
                Buttons();
                return;
            }

            d.Owned = -1; DeckSite.Count(d);
            int missing = d.Total - d.Owned;
            Label(p, "You own " + d.Owned + " of " + d.Total, 34, TextAnchor.MiddleCenter, OwnedColor(d), 0, 292, 1200, 42, title: true);

            CardRows(d, p, at);

            var wanted = Buyable(d);
            long total = wanted.Sum(c => (long)Price(c)), have = OmgMain.PlayerProfile.Fragments;
            Label(p, buyNote ?? (missing == 0 ? "" : wanted.Count == 0 ? "None of the missing cards can be created."
                    : (wanted.Count < missing ? wanted.Count + " of the " + missing + " missing cards can be created: " : "Creating the missing cards: ")
                      + Amount(total) + " · you have " + Amount(have) + (total > have ? " · " + Amount(total - have) + " short" : "")),
                  20, TextAnchor.MiddleCenter, buyNote != null ? Near : Bright, 0, -291, 1240, 30);
            if (buying) { Buttons(); return; }

            string stop = WhyNot(d);
            Label(p, stop ?? (missing > 0 ? "The cards you do not own are left out. Fill the gaps in the editor, then save."
                                          : "You own every card. Save the deck in the editor to keep it."),
                  20, TextAnchor.MiddleCenter, stop != null ? Lacking : Pale, 0, -322, 1200, 32);
            Buttons(("OPEN IN EDITOR", 280f, stop == null ? () => OpenInEditor(d) : (Action)null, true),
                    ("CREATE MISSING", 260f, wanted.Count > 0 ? () => AskToBuy(d, wanted) : (Action)null, total <= have));
        }

        // The buttons at the bottom of a window, side by side around its middle; the last one leaves.
        void ButtonRow(Transform parent, List<(string label, float w, Action go, bool usable)> buttons)
        {
            const float gap = 20f;
            float x = -(buttons.Sum(b => b.w) + gap * (buttons.Count - 1)) / 2f;
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                Btn(parent, b.label, x + b.w / 2f, -385, b.w, 58, b.go, 24, pink: i == buttons.Count - 1).GetComponentInParent<Button>().interactable = b.usable;
                x += b.w + gap;
            }
        }

        static string NameWithLevel(TradingCardAsset c)
        {
            int n = Stars(c);
            return Tracker.Name(c) + (n == 0 ? "" : n == 1 ? " (1 star)" : " (" + n + " stars)");
        }

        // Null when the deck can be opened in the editor.
        static string WhyNot(SiteDeck d)
        {
            var mine = DeckScreen(MainStateMachine.Instance.CurrentState)?.DeckProvider;
            if (mine == null) return "Open the deck screen first.";
            if (!mine.IsGodAvailable(d.God)) return "You have not unlocked " + d.God + " yet.";
            int slots = Math.Min(mine.NumCustomDecks, mine.GetMaxDeckCount()), used = mine.GetCustomDeckCountFor(d.God);
            if (used >= slots) return "Your " + slots + " " + d.God + " decks are all in use. Delete one first.";
            return d.Owned == 0 ? "You own none of these cards." : null;
        }

        // ---- handing it to the game's editor -----------------------------------------------

        void OpenInEditor(SiteDeck d)
        {
            if (WhyNot(d) != null) { OpenDeck(d); return; }
            var name = d.name.Length > MaxName ? d.name.Substring(0, MaxName).TrimEnd() : d.name;
            var deck = Deck.Custom(d.God, name);
            // The editor's own check on every card, as if the player had added it.
            foreach (var id in d.cards.SelectMany(DeckSite.Mine))
                if (DeckValidator.CanAddCard(id, deck) == DeckValidator.CardValidity.Valid) deck.addCard(id);
            Debug.Log("[KrosPlus] deck opened in the editor: " + d.God + ", " + deck.CardGuids.Count + " of " + d.Total + " cards");
            CloseBrowser();
            imported = deck;
            OmgMain.PlayerProfile.EditDeck = deck;
            DeckScreen(MainStateMachine.Instance.CurrentState).GotoDeckBuildingState();
        }

        static readonly FieldInfo originalDeck = typeof(DeckBuildingState).GetField("m_originalDeck", BindingFlags.Instance | BindingFlags.NonPublic);

        // The editor asks to save only what changed since it opened. A deck that came from the site
        // is not saved yet, so it is compared with an empty one: leaving asks, as for any new deck.
        void AskToSave(MainStateBehaviour state)
        {
            if (imported == null || !(state is DeckBuildingState)) return;
            if (!(originalDeck?.GetValue(state) is Deck was) || !Deck.ContentEquals(was, imported)) return;
            originalDeck.SetValue(state, Deck.Custom(imported.God, ""));
            imported = null;
        }
    }
}
