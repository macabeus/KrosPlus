// Saves the card choices of a draft in the match history. A draft offers eight cards at a time, of
// which the player takes three, until the deck has 45. The server sends the whole state at each step
// (DraftStateEvent): the deck so far, in the order it was picked, and the cards on offer. What the
// deck gained since the last state is what was taken. The same state can come again (coming back to
// the draft, a restart of the game, each fight), so saving one twice changes nothing.
// No Unity code here: the tests run it.

#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus
{
    public static class DraftHistory
    {
        public const int PerPick = 3;

        // Saves a state and returns its draft's id, 0 when no card has been offered yet.
        // newId: the id of the draft when it is a new one.
        public static long Save(Sqlite db, long newId, string now, string god, string godsRefused, IList<uint> deck, IList<uint> offered)
        {
            if (deck.Count == 0 && offered.Count == 0) return 0;

            var last = db.Query("SELECT id, god FROM drafts ORDER BY id DESC LIMIT 1").FirstOrDefault();
            long id = last == null ? 0 : (long)last[0];
            var picked = id == 0 ? new List<uint>() : Cards(db, "draft_id = ? AND picked = 1", id);
            bool same = id != 0 && (last[1] as string) == god && (picked.Count == 0 && deck.Count == 0
                ? Cards(db, "draft_id = ? AND pick = 1", id).SequenceEqual(offered)
                : deck.Count >= picked.Count && Same(deck.Take(picked.Count), picked));
            if (!same)
            {
                id = newId; picked.Clear();
                db.Run("INSERT INTO drafts(id, started_at, god, gods_refused) VALUES (?,?,?,?)", id, now, god, godsRefused);
            }

            for (int at = picked.Count; at < deck.Count; at += PerPick)
            {
                int pick = at / PerPick + 1;
                var taken = deck.Skip(at).Take(PerPick).ToList();
                var offer = Cards(db, "draft_id = ? AND pick = ?", id, pick);
                var slots = new List<int>();
                foreach (var card in taken)
                {
                    int slot = Enumerable.Range(0, offer.Count).Where(i => offer[i] == card && !slots.Contains(i)).DefaultIfEmpty(-1).First();
                    if (slot >= 0) slots.Add(slot);
                }
                if (slots.Count == taken.Count)
                    foreach (int slot in slots) db.Run("UPDATE draft_cards SET picked = 1 WHERE draft_id = ? AND pick = ? AND slot = ?", id, pick, slot);
                else Write(db, id, pick, taken, picked: true);       // the offer was not seen: only what was taken
            }

            if (offered.Count > 0)
            {
                int pick = deck.Count / PerPick + 1;
                if (!Cards(db, "draft_id = ? AND pick = ?", id, pick).SequenceEqual(offered)) Write(db, id, pick, offered, picked: false);
            }
            return id;
        }

        static void Write(Sqlite db, long id, int pick, IList<uint> cards, bool picked)
        {
            db.Run("DELETE FROM draft_cards WHERE draft_id = ? AND pick = ?", id, pick);
            for (int i = 0; i < cards.Count; i++)
                db.Run("INSERT INTO draft_cards(draft_id, pick, slot, card_id, picked) VALUES (?,?,?,?,?)", id, pick, i, (long)cards[i], picked ? 1 : 0);
        }

        static List<uint> Cards(Sqlite db, string where, params object[] args) =>
            db.Query("SELECT card_id FROM draft_cards WHERE " + where + " ORDER BY pick, slot", args).Select(r => (uint)(long)r[0]).ToList();

        static bool Same(IEnumerable<uint> a, IEnumerable<uint> b) => a.OrderBy(x => x).SequenceEqual(b.OrderBy(x => x));
    }
}
