#nullable disable
// The STATS side of an opponent's deck (DeckCards.cs shows the page): how the deck plays, as measured in
// matches of the bot against itself (sim/DeckStyle.cs), and what its cards cost. A deck that was not
// measured, like the player's own, has only its costs.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using com.ankama.omg.data;
using KrosPlus.Sim;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        static readonly Color statHead = new Color(0.55f, 0.75f, 1f), statBar = new Color(0.36f, 0.62f, 0.98f), statEmpty = new Color(1f, 1f, 1f, 0.12f);

        static string Percent(double share) => Mathf.RoundToInt((float)(100 * share)) + "%";
        static string Tenths(double x) => x.ToString("0.0", CultureInfo.InvariantCulture);
        static TradingCardAsset CardNamed(string name) => Registry.IdOf(name) is int id && id > 0 ? Tracker.Card((uint)id) : null;

        // The page under the tabs. Its parent is gone with the tab.
        void StatsPage(Transform p, DeckStyle style, List<(TradingCardAsset card, int count)> cards)
        {
            var area = Node("Stats", p);
            Place(area, 0, -27f, 1240, 590);
            area.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.3f);
            var a = area.transform;
            if (style == null)
            {
                Costs(a, cards, 0, 200, 640, 260);
                Label(a, "How a deck plays is measured only for the built-in decks.", 20, TextAnchor.MiddleCenter, Pale, 0, -190, 1000, 30);
                return;
            }

            const float left = -CardColumn, right = CardColumn;
            Gauge(a, "STYLE", style.Name, style.Aggression, Tenths(style.Early) + " Dofus life taken by turn 7", left, 272);
            Gauge(a, "DIFFICULTY", style.Difficulty + " of 5", style.Difficulty, "Wins " + Percent(style.WinRate) + " against the built-in decks", left, 162);
            Head(a, "PACE", left, 52);
            Label(a, Tenths(style.Turns) + " turns per match", 22, TextAnchor.MiddleLeft, Bright, left, 22, 360, 30);
            Label(a, "Keeps " + Tenths(style.Hand) + " cards, " + Tenths(style.Minions) + " minions", 18, TextAnchor.MiddleLeft, Pale, left, -4, 360, 26);
            Costs(a, cards, left, -46, 360, 190);

            // The game's own rows, with the numbers beside them.
            float y = 272;
            void Rows(string title, IEnumerable<(string Card, double Share)> list, int most)
            {
                Head(a, title, 0, y);
                y -= 40;
                foreach (var (name, share) in list.Where(c => CardNamed(c.Card) != null).Take(most))
                {
                    StatRow(a, name, 0, y);
                    Label(a, Percent(share), 22, TextAnchor.MiddleRight, Bright, 160, y, 70, 30, title: true);
                    y -= StatLine;
                }
                y -= 14;
            }
            Rows("DAMAGE TO THE DOFUS", style.Threats, 5);
            Rows("PLAYED ALMOST ALWAYS", style.Favourites, 5);

            y = 272;
            Head(a, "PLAYED TOGETHER", right, y);
            y -= 40;
            var pairs = style.Combos.Where(c => CardNamed(c.First) != null && CardNamed(c.Second) != null).Take(4).ToList();
            foreach (var (first, second, share, _) in pairs)
            {
                StatRow(a, first, right, y);
                StatRow(a, second, right, y - StatLine + 4);
                Label(a, Percent(share), 22, TextAnchor.MiddleRight, Bright, right + 160, y - StatLine / 2f + 2, 70, 30, title: true);
                y -= 2 * StatLine + 14;
            }
            if (pairs.Count == 0) Label(a, "No two cards stand out.", 20, TextAnchor.UpperLeft, Pale, right, y - 10, 360, 40);
            Label(a, "Measured in " + style.Matches.ToString("N0", CultureInfo.InvariantCulture) + " matches of the KrosPlus AI against itself.", 17, TextAnchor.MiddleCenter, Pale, 0, -311, 1200, 26);
        }

        const float StatScale = 0.68f, StatLine = 46f;

        // The game's row of a card, by itself: pointing at it shows the card.
        void StatRow(Transform a, string name, float x, float y)
        {
            var row = GameRow(a, CardNamed(name), 1, 0, 0, StatScale, out float right);
            KeepName(row, right);
            var holder = (RectTransform)row.transform.parent;
            holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 0.5f);
            holder.anchoredPosition = new Vector2(x - 180f + CardRowW * StatScale / 2f, y);
        }

        void Head(Transform a, string text, float x, float y) => Label(a, text, 22, TextAnchor.MiddleLeft, statHead, x, y, 360, 32, title: true);

        // A word, five marks of which some are lit, and what stands behind them.
        void Gauge(Transform a, string title, string word, int lit, string why, float x, float y)
        {
            Head(a, title, x, y);
            Label(a, word, 22, TextAnchor.MiddleRight, Bright, x, y, 360, 32, title: true);
            for (int i = 0; i < 5; i++)
            {
                var mark = Node("Mark", a);
                Place(mark, x - 144f + i * 72f, y - 30f, 66, 12);
                var image = mark.AddComponent<Image>();
                image.color = i < lit ? statBar : statEmpty; image.raycastTarget = false;
            }
            Label(a, why, 18, TextAnchor.MiddleLeft, Pale, x, y - 56f, 380, 26);
        }

        // How many cards there are of each cost.
        void Costs(Transform a, List<(TradingCardAsset card, int count)> cards, float x, float top, float w, float h)
        {
            Head(a, "ACTION POINTS", x - w / 2f + 180f, top);
            const int columns = 11;                          // 0 to 10
            var of = new int[columns];
            foreach (var (card, count) in cards) of[Mathf.Clamp(card.CardData.CostAP, 0, columns - 1)] += count;
            float step = w / columns, foot = top - h + 10f, room = h - 76f;
            int most = Mathf.Max(1, of.Max());
            for (int i = 0; i < columns; i++)
            {
                float at = x - w / 2f + (i + 0.5f) * step, tall = Mathf.Max(3f, room * of[i] / most);
                var bar = Node("Bar", a);
                Place(bar, at, foot + 12f + tall / 2f, step - 8f, tall);
                var image = bar.AddComponent<Image>();
                image.color = of[i] > 0 ? statBar : statEmpty; image.raycastTarget = false;
                if (of[i] > 0) Label(a, of[i].ToString(), 17, TextAnchor.MiddleCenter, Bright, at, foot + 24f + tall, step, 22);
                Label(a, i.ToString(), 17, TextAnchor.MiddleCenter, Pale, at, foot - 2f, step, 22);
            }
        }
    }
}
