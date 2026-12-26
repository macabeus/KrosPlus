// The decks of krosmaga.tools, the community's deck site, read the way its own pages read them.
// Nothing is asked before the player opens the deck browser. One request brings the name, author,
// god and tags of every public deck; the cards of a deck are asked for only when it comes into
// view. Both are kept until the game closes. No account, and nothing about the player is sent.
//
// The site's card ids are the game's card ids (CardDataId), whatever the print, foil or not.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;
using com.ankama.omg.data;

namespace KrosPlus
{
#pragma warning disable CS0649   // filled by the JSON reader
    sealed class SiteCard { public uint id; public int count; }
    sealed class SiteTag { public string title; }

    sealed class SiteDeck
    {
        public string deckId, name, owner, god, creationDate;
        public int version, minorVersion, favoriteCount;
        public List<SiteTag> tags;
        public List<SiteCard> cards;             // null until asked for

        [JsonIgnore] public God God;
        [JsonIgnore] public bool Asked, Failed;
        [JsonIgnore] public int Owned = -1;      // how many of its cards the player has; -1: not counted

        public int Total => cards == null ? 0 : cards.Sum(c => c.count);
        public string Page => DeckSite.Site + "/decks/view/" + deckId + "/" + version + "/" + minorVersion;
        public string Date => DateTime.TryParse(creationDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
    }

#pragma warning restore CS0649

    static class DeckSite
    {
        public const string Site = "https://krosmaga.tools";
        const string Api = "https://psalles.ovh:8443/api/public";
        const float KeepFor = 600f;              // the list is asked for again after ten minutes
        const int AtOnce = 3;                    // decks asked for at the same time

        sealed class Page { public List<SiteDeck> content = null; }

        public static List<SiteDeck> Decks;      // null until the list has come
        public static bool Loading, Failed;
        static float loadedAt;
        static int running, failures;

        public static bool Busy => running >= AtOnce;
        // After five failures in a row the site is left alone until the player asks again.
        public static bool Down => failures >= 5;
        public static void AskAgain() => failures = 0;

        public static IEnumerator LoadList()
        {
            if (Loading || (Decks != null && Time.realtimeSinceStartup - loadedAt < KeepFor)) yield break;
            Loading = true; Failed = false;
            yield return Search("", page =>
            {
                if (page?.content == null) { Failed = Decks == null; return; }   // an older list is still good
                var known = (Decks ?? new List<SiteDeck>()).Where(d => d.cards != null).ToDictionary(d => d.Page);
                var list = new List<SiteDeck>();
                foreach (var d in page.content)
                {
                    // The id goes into addresses: only a real one.
                    if (d == null || !Guid.TryParse(d.deckId, out _) || !Enum.TryParse(d.god, true, out God god) || god == God.None) continue;
                    d.God = god; d.name = Clean(d.name); d.owner = Clean(d.owner);
                    foreach (var t in d.tags ?? (d.tags = new List<SiteTag>())) t.title = Clean(t.title);
                    if (known.TryGetValue(d.Page, out var old)) { d.cards = old.cards; d.Asked = true; }
                    list.Add(d);
                }
                Decks = list;
                loadedAt = Time.realtimeSinceStartup;
                Debug.Log("[KrosPlus] deck site: " + list.Count + " decks");
            });
            Loading = false;
        }

        // The ids of the decks that have every one of these cards; null when the site does not answer.
        public static IEnumerator LoadContaining(IEnumerable<uint> cards, Action<HashSet<string>> done)
        {
            yield return Search(",\"cards\":[" + string.Join(",", cards) + "]",
                page => done(page?.content == null ? null : new HashSet<string>(page.content.Where(d => d?.deckId != null).Select(d => d.deckId))));
        }

        // The site's own search, on one page large enough for every deck.
        static IEnumerator Search(string filter, Action<Page> done)
        {
            var body = "{\"language\":\"EN\",\"searchBy\":\"RECENT\",\"orderBy\":\"DESC\",\"page\":0,\"pageSize\":1000" + filter + "}";
            using (var r = new UnityWebRequest(Api + "/decks", "POST"))
            {
                r.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)) { contentType = "application/json" };
                r.downloadHandler = new DownloadHandlerBuffer();
                r.SetRequestHeader("Content-Type", "application/json");
                r.timeout = 25;
                yield return r.SendWebRequest();
                done(Read<Page>(r, "deck list"));
            }
        }

        public static IEnumerator LoadCards(SiteDeck d, Action done)
        {
            if (d.Asked) yield break;
            d.Asked = true; d.Failed = false;
            running++;
            using (var r = UnityWebRequest.Get(Api + "/decks/" + d.deckId + "/language/EN/version/" + d.version))   // the whole number only
            {
                r.timeout = 20;
                yield return r.SendWebRequest();
                var full = Read<SiteDeck>(r, "deck");
                if (full?.cards == null) { d.Failed = true; failures++; }
                else { d.cards = full.cards.Where(c => c != null && c.count > 0).ToList(); failures = 0; }
            }
            running--;
            done();
        }

        static T Read<T>(UnityWebRequest r, string what) where T : class
        {
            if (r.result != UnityWebRequest.Result.Success) { Debug.LogWarning("[KrosPlus] deck site, " + what + ": " + r.error); return null; }
            try { return JsonConvert.DeserializeObject<T>(r.downloadHandler.text); }
            catch (Exception e) { Debug.LogWarning("[KrosPlus] deck site, " + what + ": " + e.Message); return null; }
        }

        // Text other people wrote: on one line, and never read as markup by the game's text.
        static string Clean(string s) =>
            s == null ? "" : System.Net.WebUtility.HtmlDecode(s).Replace('<', '‹').Replace('>', '›').Replace('\n', ' ').Replace('\r', ' ').Trim();

        // ---- against the player's collection -----------------------------------------------

        static Dictionary<uint, List<TradingCardAsset>> prints;

        // The prints of a card, the foil first.
        static List<TradingCardAsset> Prints(uint card)
        {
            if (prints == null)
                prints = GameSingleton.Instance.AllTradingCards.Where(c => c != null && c.CardData != null && c.IsVisibleInCollection)
                    .GroupBy(c => c.CardData.Id.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Data.IsFoil).ToList());
            return prints.TryGetValue(card, out var list) ? list : new List<TradingCardAsset>();
        }

        // Every card a deck can have, once each.
        public static IEnumerable<TradingCardAsset> Cards() { Prints(0); return prints.Values.Select(p => p.Last()); }

        public static TradingCardAsset Asset(uint card) => Prints(card).LastOrDefault();

        // The copies of a deck's card the player has, up to what the deck asks for.
        public static List<TradingCardId> Mine(SiteCard c)
        {
            var mine = new List<TradingCardId>();
            var collection = OmgMain.PlayerProfile.Cards;
            foreach (var p in Prints(c.id))
                if (collection.TryGetValue(p.Id, out var n))
                    for (int i = 0; i < n && mine.Count < c.count; i++) mine.Add(p.Id);
            return mine;
        }

        public static void Count(SiteDeck d) { if (d.Owned < 0 && d.cards != null) d.Owned = d.cards.Sum(c => Mine(c).Count); }
    }
}
