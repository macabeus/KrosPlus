#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Review
{
    /// <summary>
    /// What real opponents play: the decks of the recorded ones, as far as the matches showed them. The review deals hidden cards from these and
    /// the built-in decks. Over 163 ranked matches, 77% of the cards that an opponent still played were held possible so; with the built-in decks alone 47%.
    /// </summary>
    public static class MetDecks
    {
        /// <summary>match, god, trading card id, copies seen: the cards that opponents brought. One parameter: the match under review, which must not tell.</summary>
        public const string Sql = @"
SELECT m.id, m.opponent_god, (SELECT MIN(c.id) FROM cards c WHERE c.data_id = k.data_id), k.seen
FROM match_cards k JOIN matches m ON m.id = k.match_id
WHERE k.side = 'opponent' AND k.seen > 0 AND m.watched = 0 AND m.game_type = 'RandomRanked' AND m.id <> ?
  AND m.opponent_god = (SELECT opponent_god FROM matches WHERE id = ?)
ORDER BY m.id, k.data_id";

        const int SIZE = 45, COPIES = 3, LEAST = 6;      // fewer cards seen tell too little of a deck

        /// <summary>The built-in decks and one for each opponent met. What was never seen of a deck is filled with what others of its god played.</summary>
        public static List<Deck> Book(IEnumerable<(long Match, string God, int Card, int Seen)> rows)
        {
            var book = Deck.BuiltIn.ToList();
            var all = rows.Select(r => (r.Match, r.God, Name: Registry.NameOf(r.Card), r.Seen)).Where(r => r.God != null && r.Name != null && Registry.Known(r.Name)).ToList();
            foreach (var god in all.GroupBy(r => r.God))
            {
                var decks = god.GroupBy(r => r.Match).OrderBy(m => m.Key)
                    .Select(m => (Match: m.Key, Cards: m.SelectMany(r => Enumerable.Repeat(r.Name, Math.Min(COPIES, r.Seen))).Take(SIZE).ToList()))
                    .Where(d => d.Cards.Count >= LEAST).ToList();
                foreach (var d in decks)
                {
                    var rng = new Rng((ulong)d.Match * 7919 + 1);
                    var pool = decks.Where(o => o.Match != d.Match).SelectMany(o => o.Cards).OrderBy(n => n, StringComparer.Ordinal).ToList();
                    var cards = d.Cards.ToList();
                    for (int tries = 0; cards.Count < SIZE && pool.Count > 0 && tries < 2000; tries++)
                    {
                        string n = pool[rng.Randrange(pool.Count)];
                        if (cards.Count(c => c == n) < COPIES) cards.Add(n);
                    }
                    if (cards.Count == SIZE) book.Add(new Deck("met_" + d.Match, god.Key, "met", cards));
                }
            }
            return book;
        }
    }
}
