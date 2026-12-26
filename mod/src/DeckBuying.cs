// Creating the cards a deck is missing, from the deck browser. It is the game's own CREATE button:
// the same rules decide what can be created (CanBeCrafted), the price is the game's, and the same
// command goes to the server. This is the only thing KrosPlus ever sends there, and only after the
// player has confirmed the cards and their price. One copy at a time: the next is asked for once
// the server has added the last one to the collection, and one with no answer is never repeated.

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Ankama.Framework.Helpers.Extensions;
using Assets.Code.Game.Main;
using UnityEngine;
using com.ankama.omg.data;

namespace KrosPlus
{
    public partial class ReplayUI
    {
        const float BuyWait = 10f;

        bool buying;
        string buyNote;                          // what happened, on the deck's page

        static int Price(TradingCardAsset c) => OmgMain.DeckConfiguration.GetBuyingPrice(c.CardData.Rarity, c.Data.IsFoil);
        static string Amount(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + (n == 1 ? " fragment" : " fragments");

        // Why the game never lets this card be created; null when it does, given the fragments.
        static string NeverSold(TradingCardAsset c)
        {
            if (c == null) return "unknown";
            switch (c.CanBeCrafted())
            {
                case CraftAvailability.Ok:
                case CraftAvailability.NotEnoughResources: return Price(c) > 0 ? null : "missing";
                case CraftAvailability.OnlyAvailableThroughOfferingPageCompletion: return "offering reward";
                case CraftAvailability.CantCraftDungeonCards: return "dungeon reward";
                case CraftAvailability.CantCraftTournamentCards: return "tournament reward";
                case CraftAvailability.CantCraftTreasureCards: return "treasure reward";
                case CraftAvailability.CantCraftPromotionalCards: return "promotional";
                case CraftAvailability.CantCraftCommunityCards: return "community card";
                default: return "missing";
            }
        }

        // Each missing copy that can be created, in its normal print.
        static List<TradingCardAsset> Buyable(SiteDeck d)
        {
            var list = new List<TradingCardAsset>();
            foreach (var c in d.cards)
            {
                var card = DeckSite.Asset(c.id);
                int missing = c.count - DeckSite.Mine(c).Count;
                if (missing > 0 && NeverSold(card) == null) list.AddRange(Enumerable.Repeat(card, missing));
            }
            return list;
        }

        void AskToBuy(SiteDeck d, List<TradingCardAsset> cards)
        {
            if (buying || cards.Count == 0) return;
            long total = cards.Sum(c => (long)Price(c)), have = OmgMain.PlayerProfile.Fragments;
            if (total > have) return;
            Ask(browser, cards.Count == 1 ? "CREATE THIS CARD?" : "CREATE " + cards.Count + " CARDS?",
                (cards.Count == 1 ? NameWithLevel(cards[0]) + " for " : "All the missing cards that can be created, for ") + Amount(total)
                + "\n<color=#9aa6c8>You will have " + Amount(have - total) + " left. This cannot be undone.</color>",
                "CREATE", () => StartCoroutine(Buy(d, cards)));
        }

        static int Copies(TradingCardAsset c) => OmgMain.PlayerProfile.Cards.TryGetValue(c.Id, out var n) ? n : 0;

        IEnumerator Buy(SiteDeck d, List<TradingCardAsset> cards)
        {
            if (buying) yield break;
            buying = true;
            int done = 0;
            string problem = null;
            foreach (var card in cards)
            {
                // Leaving the deck's page stops the rest. The game's rules are asked again each time.
                if (viewed != d || browser == null || !browser.activeSelf) { problem = "stopped"; break; }
                if (Replayer.Active || DeckScreen(MainStateMachine.Instance.CurrentState) == null || card.CanBeCrafted() != CraftAvailability.Ok) { problem = NameWithLevel(card) + " could not be created"; break; }
                buyNote = "Creating " + NameWithLevel(card) + "... " + (done + 1) + " of " + cards.Count;
                OpenDeck(d);

                int before = Copies(card);
                try { OmgMain.PlayerProfileSynchroFrame.createBuyCardCmd(card.Data); }
                catch (System.Exception e) { Debug.LogWarning("[KrosPlus] create card: " + e.Message); problem = "the game is not connected"; break; }
                float until = Time.unscaledTime + BuyWait;
                while (Copies(card) <= before && Time.unscaledTime < until) yield return null;
                if (Copies(card) <= before) { problem = "the server did not answer. Check your collection before trying again"; break; }
                done++;
            }
            // The fragments come in a message of their own.
            yield return new WaitForSecondsRealtime(0.4f);
            buying = false;
            buyNote = (done == 0 ? "No card was created" : done + (done == 1 ? " card created" : " cards created")) + (problem != null ? ": " + problem : "") + ".";
            Debug.Log("[KrosPlus] cards created for a deck: " + done + " of " + cards.Count + (problem != null ? ", " + problem : ""));

            foreach (var other in DeckSite.Decks ?? new List<SiteDeck>()) other.Owned = -1;
            if (browser == null || !browser.activeSelf) yield break;
            foreach (var shown in ownedTexts.Keys.ToList()) ShowOwned(shown);
            if (viewed != null) OpenDeck(viewed);
        }
    }
}
