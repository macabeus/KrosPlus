// The cards on a deck's page: the rows of the game's own deck editor (DeckCard, from the bundle of
// the collection screen), and the game's own card beside the row under the mouse.

using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using com.ankama.omg.data;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        // The game's row is 450 by 62; three of them fit side by side.
        const float CardRowW = 450f, CardRowH = 62f, CardRowScale = 0.86f, CardColumn = 410f, CardLine = 54f;

        DeckCard deckCard;                       // the game's row, to copy; FilterBar loads it
        RectTransform cardRows;                  // gone with the page it is on

        void CardRows(SiteDeck d, Transform page, float scrolledTo)
        {
            cardRows = ScrollList(page, -2f);
            cardRows.parent.GetComponent<Image>().color = Color.clear;   // still catches the wheel
            var cards = d.cards.Select(c => new { c.count, Asset = DeckSite.Asset(c.id), Mine = DeckSite.Mine(c).Count }).Where(c => c.Asset != null)
                .OrderBy(c => c.Asset.CardData.CostAP).ThenBy(c => Tracker.Name(c.Asset)).ThenBy(c => Stars(c.Asset)).ToList();
            cardRows.sizeDelta = new Vector2(0, (cards.Count + 2) / 3 * CardLine);
            cardRows.anchoredPosition = new Vector2(0, scrolledTo);
            for (int i = 0; i < cards.Count; i++)
                CardRow(d, cards[i].Asset, cards[i].count, cards[i].Mine, (i % 3 - 1) * CardColumn, -(i / 3 + 0.5f) * CardLine);
        }

        void CardRow(SiteDeck d, TradingCardAsset card, int count, int mine, float x, float y)
        {
            var row = GameRow(cardRows, card, count, x, y, CardRowScale, out float right);
            var rt = (RectTransform)row.transform;
            var name = NameOf(row);
            if (mine < count)
            {
                if (name != null) name.color = Lacking;
                // None of them: the row fades, but not what can be done about it.
                if (mine == 0) (row.GetComponent<CanvasGroup>() ?? row.gameObject.AddComponent<CanvasGroup>()).alpha = 0.6f;
                else if (typeof(DeckCard).GetField("m_countText", Field)?.GetValue(row) is Text n) { n.text = mine + "/" + count; n.color = Lacking; n.resizeTextForBestFit = false; n.fontSize = 20; }   // as wide as the game's "x3" at 32

                const float w = 122f;
                float at = CardRowW / 2f - right - w / 2f - 2f;
                string never = NeverSold(card);
                GameObject side = null;
                if (never != null) side = Label(rt, never, 18, TextAnchor.MiddleRight, Bright, at, 0, w, CardRowH).gameObject;
                else if (!buying)
                {
                    var b = Btn(rt, "CREATE " + Price(card), at, 0, w, 42, () => AskToBuy(d, new System.Collections.Generic.List<TradingCardAsset> { card }), 18).GetComponentInParent<Button>();
                    b.interactable = OmgMain.PlayerProfile.Fragments >= Price(card);
                    side = b.gameObject;
                }
                if (side != null)
                {
                    (side.GetComponent<CanvasGroup>() ?? side.AddComponent<CanvasGroup>()).ignoreParentGroups = true;
                    right += w + 6f;
                }
            }
            KeepName(row, right);
        }

        // The game's row for a card, showing the whole card while the mouse is on it. right: the room
        // taken at its right end, by the count (the game's) or by an Infinite card's stars.
        DeckCard GameRow(Transform parent, TradingCardAsset card, int count, float x, float y, float scale, out float right)
        {
            // The row animates itself under the mouse, so its size is set on a holder around it.
            var holder = Node("Card row", parent).GetComponent<RectTransform>();
            holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 1f);
            holder.sizeDelta = new Vector2(CardRowW, CardRowH); holder.anchoredPosition = new Vector2(x, y);
            holder.localScale = Vector3.one * scale;
            var row = Instantiate(deckCard, holder);
            var rt = (RectTransform)row.transform;
            Place(row.gameObject, 0, 0, CardRowW, CardRowH);
            row.gameObject.SetActive(true);
            row.setInfo(card, count);
            row.OnMouseEnter = _ => PointAt(card, rt);
            row.OnMouseExit = _ => { if (pointed == rt) HideCard(); };

            const float star = 21f;
            int stars = Stars(card);
            right = stars > 0 ? 12f + stars * star : count > 1 ? 54f : 12f;
            for (int i = 0; i < stars; i++)
            {
                var img = Node("Star", rt).AddComponent<Image>();
                img.sprite = Icons.Star(); img.color = new Color(1f, 0.82f, 0.25f); img.raycastTarget = false;
                Place(img.gameObject, CardRowW / 2f - 10f - (stars - i - 0.5f) * star, 0, star, star);
            }
            return row;
        }

        static Text NameOf(DeckCard row) => typeof(DeckCard).GetField("m_nameText", Field)?.GetValue(row) as Text;

        // The name keeps clear of what is at the right end.
        static void KeepName(DeckCard row, float right)
        {
            var name = NameOf(row);
            if (name == null) return;
            name.rectTransform.offsetMax = new Vector2(-right - 4f, name.rectTransform.offsetMax.y);
            FilterBar.FitText(name);
        }

        // The stars on an Infinite card, 1 to 3; 0 for any other card. The versions of a character are
        // different cards, most with one name (no other cards share one). The game draws the stars of
        // the card's place in its group of variants (NeutralCardAssetsDefinition).
        static int Stars(TradingCardAsset c)
        {
            if (c == null || c.CardData.Rarity != CardRarity.Infinite) return 0;
            var group = GameSingleton.Instance.GetCardVariantByCardId(c.CardData.Id);
            return group == null ? 0 : Mathf.Clamp(group.Data.CardIds.IndexOf(c.CardData.Id) + 1, 0, 3);
        }

        // ---- the card under the mouse ------------------------------------------------------

        TradingCardAsset pointedCard;
        RectTransform pointed;
        float pointedAt;
        GameObject cardHolder;
        CardView cardShown;

        void PointAt(TradingCardAsset card, RectTransform row)
        {
            HideCard();
            pointedCard = card; pointed = row; pointedAt = Time.unscaledTime;
        }

        void HideCard()
        {
            pointed = null; pointedCard = null; cardShown = null;
            if (cardHolder != null) { Destroy(cardHolder); cardHolder = null; }
        }

        void UpdateCard()
        {
            if (pointed == null || confirm != null) { if (cardHolder != null) HideCard(); return; }
            // Not for every row the mouse only crosses.
            if (Time.unscaledTime - pointedAt < 0.12f) return;
            if (cardShown == null)
            {
                if (cardHolder != null) return;
                cardHolder = Node("Card", canvasRoot.transform);
                Place(cardHolder, 0, 0, 10, 10);
                // A card shows its front to the camera of its layer.
                cardHolder.layer = GameSingleton.Instance.CanvasUI.gameObject.layer;
                cardHolder.AddComponent<CanvasGroup>().blocksRaycasts = false;
                cardShown = Faces.Make(pointedCard, 0, cardHolder.transform, null);
            }
            if (!Faces.ScreenRect(cardShown, out var r)) return;

            // Beside the row, on the side with more room, and whole on the screen.
            float want = Screen.height * 0.46f;
            var corners = new Vector3[4];
            pointed.GetWorldCorners(corners);
            float ratio = want / r.height, w = r.width * ratio, gap = Screen.height * 0.012f;
            bool toRight = Screen.width - corners[2].x >= corners[0].x;
            var goal = new Vector2(toRight ? corners[2].x + gap + w / 2f : corners[0].x - gap - w / 2f,
                                   Mathf.Clamp((corners[0].y + corners[2].y) / 2f, want / 2f + gap, Screen.height - want / 2f - gap));
            if (Mathf.Abs(ratio - 1f) > 0.01f)
            {
                cardShown.transform.localScale *= ratio;
                if (!Faces.ScreenRect(cardShown, out r)) return;
            }
            cardShown.transform.position += (Vector3)(goal - r.center);
        }
    }
}
