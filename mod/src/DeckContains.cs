// The deck browser's "contains" filter: the decks that have every card chosen. Cards are found by
// typing part of a name, in a list of the game's own card rows under the field; the chosen ones are
// buttons under the filters, and a click takes one off. The site itself looks for the decks
// (DeckSite.LoadContaining): one request each time the chosen cards change.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using com.ankama.omg.data;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        const int MaxWanted = 5, MaxSuggested = 20;
        const float SuggestScale = 0.76f, SuggestLine = 48f, SuggestW = 372f;

        readonly List<TradingCardAsset> wantedCards = new List<TradingCardAsset>();
        HashSet<string> containing;              // the decks with all of them; null: not known
        bool lookingFor;
        InputField cardField;
        GameObject suggestions, chips;
        TradingCardAsset firstSuggested;
        float suggestDue, cardFieldFocusedAt = -1f;
        bool cardFieldFocused;

        bool HasWanted(SiteDeck d) => wantedCards.Count == 0 || (containing != null && containing.Contains(d.deckId));

        // ---- the field ---------------------------------------------------------------------

        void MakeContains(InputField field)
        {
            cardField = field;
            field.name = "KrosPlus filter contains";
            if (field.placeholder is Text hint) hint.text = "Contains card";
            field.onValueChanged.AddListener(_ => suggestDue = Time.unscaledTime + 0.15f);
            // Enter takes the first card of the list, and leaves the field ready for another.
            field.onEndEdit.AddListener(_ =>
            {
                if (firstSuggested != null && suggestDue <= 0f && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))) Want(firstSuggested);
            });
            ShowWanted();
        }

        void UpdateContains()
        {
            if (cardField == null) return;
            bool focused = cardField.isFocused;
            if (focused) cardFieldFocusedAt = Time.unscaledTime;
            if (focused && !cardFieldFocused && cardField.text.Trim().Length > 0) suggestDue = Time.unscaledTime;
            cardFieldFocused = focused;

            if (suggestDue > 0f && Time.unscaledTime >= suggestDue) { suggestDue = 0f; Suggest(cardField.text.Trim()); }
            if (suggestions != null && Input.GetMouseButtonDown(0) && !Under(suggestions) && !Under(cardField.gameObject)) CloseSuggestions();
        }

        static bool Under(GameObject go) => RectTransformUtility.RectangleContainsScreenPoint((RectTransform)go.transform, Input.mousePosition, null);

        // Esc closes the list of cards, or leaves the field, before it closes the window.
        bool EscapeContains()
        {
            if (suggestions != null) { CloseSuggestions(); return true; }
            return cardFieldFocusedAt >= 0f && Time.unscaledTime - cardFieldFocusedAt < 0.2f;
        }

        // ---- the list while typing ---------------------------------------------------------

        void CloseSuggestions()
        {
            suggestDue = 0f; firstSuggested = null;
            if (suggestions == null) return;
            HideCard();
            Destroy(suggestions);
            suggestions = null;
        }

        void Suggest(string typed)
        {
            CloseSuggestions();
            if (typed.Length == 0 || deckCard == null) return;
            var god = Enum.TryParse(siteGod.Value, out God g) ? g : God.None;
            // Names that start with the words typed, then those with a word that does, then the rest.
            var found = DeckSite.Cards()
                .Where(c => !wantedCards.Contains(c) && (god == God.None || c.CardData.GodType == God.None || c.CardData.GodType == god))
                .Select(c => { var name = Tracker.Name(c); int at = At(name, typed); return new { Card = c, Name = name, Rank = at < 0 ? 3 : at == 0 ? 0 : !char.IsLetterOrDigit(name[at - 1]) ? 1 : 2 }; })
                .Where(c => c.Rank < 3).OrderBy(c => c.Rank).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => Stars(c.Card))
                .Take(MaxSuggested).Select(c => c.Card).ToList();
            firstSuggested = found.FirstOrDefault();

            // Under the field, over everything else in the window.
            float h = Mathf.Clamp(found.Count, 1, 9) * SuggestLine + 16f;
            var field = (RectTransform)cardField.transform;
            float left = field.anchoredPosition.x - field.sizeDelta.x * field.localScale.x / 2f;
            suggestions = Node("Cards", browser.transform);
            Place(suggestions, Mathf.Min(left + SuggestW / 2f, 640f - SuggestW / 2f), 272f - h / 2f, SuggestW, h);
            Frame(suggestions);
            // The game's frame lets things through; what is under this list would confuse.
            var back = Node("Back", suggestions.transform);
            Place(back, 0, 0, SuggestW - 10f, h - 10f);
            back.AddComponent<Image>().color = new Color(0.03f, 0.03f, 0.1f, 0.96f);
            if (found.Count == 0)
            {
                Label(suggestions.transform, "No card has this name.", 20, TextAnchor.MiddleCenter, Pale, 0, 0, SuggestW - 20f, h);
                return;
            }
            var rows = ScrollList(suggestions.transform, 0f, 0f, SuggestW - 12f, h - 16f);
            rows.parent.GetComponent<Image>().color = Color.clear;
            rows.sizeDelta = new Vector2(0, found.Count * SuggestLine);
            for (int i = 0; i < found.Count; i++)
            {
                var card = found[i];
                var row = GameRow(rows, card, 1, 4f, -(i + 0.5f) * SuggestLine, SuggestScale, out float right);
                KeepName(row, right);
                row.OnMouseClick = _ => Want(card);
            }
        }

        // Where a name has the text typed, whatever the case and the accents.
        static int At(string name, string typed)
        {
            try { return CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, typed, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace); }
            catch { return name.IndexOf(typed, StringComparison.OrdinalIgnoreCase); }
        }

        // ---- the chosen cards --------------------------------------------------------------

        void Want(TradingCardAsset card)
        {
            cardField.text = "";
            CloseSuggestions();
            if (wantedCards.Count >= MaxWanted || wantedCards.Contains(card)) return;
            wantedCards.Add(card);
            WantedChanged();
            if (wantedCards.Count < MaxWanted) cardField.ActivateInputField();
        }

        void WantedChanged()
        {
            containing = null;
            ShowWanted();
            if (wantedCards.Count > 0) AskContaining();
            FillDecks();
        }

        // By RESET, which fills the list again itself.
        void ClearContains()
        {
            wantedCards.Clear(); containing = null;
            if (cardField != null) cardField.text = "";
            CloseSuggestions();
            ShowWanted();
        }

        void AskContaining()
        {
            var asked = wantedCards.Select(c => c.CardData.Id.Value).ToList();
            lookingFor = true;
            StartCoroutine(DeckSite.LoadContaining(asked, decks =>
            {
                // An answer about cards that have changed since is of no use.
                if (!asked.SequenceEqual(wantedCards.Select(c => c.CardData.Id.Value))) return;
                lookingFor = false;
                containing = decks;
                FillDecks();
            }));
        }

        // The cards as buttons between the filters and the table, which makes room for them.
        void ShowWanted()
        {
            if (chips != null) Destroy(chips);
            chips = null;
            bool any = wantedCards.Count > 0;
            Place(deckHeader, 0, any ? 199 : 243, 1240, 40);
            var view = (RectTransform)deckRows.parent;
            view.sizeDelta = new Vector2(1240, any ? 496 : 540);
            view.anchoredPosition = new Vector2(0, any ? -74 : -52);
            if (cardField != null)
            {
                cardField.interactable = wantedCards.Count < MaxWanted;
                if (cardField.placeholder is Text hint) hint.text = wantedCards.Count < MaxWanted ? "Contains card" : MaxWanted + " cards max";
            }
            if (!any) return;

            chips = Node("Wanted", browser.transform.Find("Panel"));
            Place(chips, 0, 247, 1240, 42);
            const float gap = 10f;
            float x = -620f, most = (1240f - gap * (wantedCards.Count - 1)) / wantedCards.Count;
            foreach (var card in wantedCards.ToList())
            {
                var text = Btn(chips.transform, NameWithLevel(card) + "   X", 0, 0, 100, 40, () => { wantedCards.Remove(card); WantedChanged(); }, 18);
                float w = Mathf.Min(text.preferredWidth + 44f, most);
                text.rectTransform.offsetMin = new Vector2(16f, 0); text.rectTransform.offsetMax = new Vector2(-16f, 0);
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.resizeTextMaxSize = 18; text.resizeTextMinSize = 10; text.resizeTextForBestFit = true;
                Place(text.GetComponentInParent<Button>().gameObject, x + w / 2f, 0, w, 40);
                x += w + gap;
            }
        }
    }
}
