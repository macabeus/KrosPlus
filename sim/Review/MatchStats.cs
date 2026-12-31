#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Review
{
/// <summary>The numbers shown when a match ends, counted from the messages the server (or the offline match) sent.</summary>
public sealed class MatchStats
{
    public sealed class Side
    {
        /// <summary>Life taken from the enemy's Dofus, and how many of them were destroyed.</summary>
        public int DofusDamage, DofusDestroyed;
        public int Cards, Ap;
        /// <summary>Own minions that died, by whatever cause.</summary>
        public int Lost;
        /// <summary>The card that took the most life from the enemy's Dofus, and how much; null when none did.</summary>
        public string Best;
        public int BestDamage;
        internal readonly Dictionary<string, int> By = new Dictionary<string, int>();
        internal void Credit(string card, int life) { if (card == null) return; By.TryGetValue(card, out int had); By[card] = had + life; }
    }

    /// <summary>By player number.</summary>
    public readonly Side[] Sides = { new Side(), new Side() };
    public int Turns;

    // The Dofus are the objects 92 to 101: five of player 0, then five of player 1.
    static int DofusOwner(int o) => o >= 92 && o <= 96 ? 0 : o >= 97 && o <= 101 ? 1 : -1;
    static int Number(JsonItem e, string k) => (int)e.Number(k, 0);

    public static MatchStats Of(IEnumerable<(int Turn, string Json)> messages)
    {
        var s = new MatchStats();
        var minions = new Dictionary<int, (int Owner, string Card)>();
        var dead = new HashSet<int>();                      // a few minions are removed twice
        var left = new Dictionary<int, int>();              // the life of the Dofus that were hurt
        int playing = -1;
        string card = null;                                 // the card being played: spells do their damage without a name of their own
        foreach (var (turn, json) in messages)
        {
            s.Turns = Math.Max(s.Turns, turn);
            if (json.IndexOf("\"events\"", StringComparison.Ordinal) < 0) continue;
            var empty = new HashSet<int>();                 // the draws from an empty deck: what they hurt is no card's work
            foreach (var e in JsonItem.Parse(json).List("events"))
            {
                int o = Number(e, "int1");
                switch (e.Text("eventType"))
                {
                    case "CARD_TO_BE_PLAYED":
                        playing = Number(e, "int2");
                        card = Name(e, "uint1");
                        if (playing == 0 || playing == 1) s.Sides[playing].Cards++;
                        break;
                    case "TURN_ENDED": case "TURN_STARTED": case "MOVEMENT_PHASE_STARTED": (playing, card) = (-1, null); break;
                    case "ACTION_POINTS_USED":
                        if ((o == 0 || o == 1) && Change(e) is int ap && ap < 0) s.Sides[o].Ap -= ap;
                        break;
                    case "NEW_SUMMON": minions[o] = (Number(e, "int2"), Name(e, "uint1")); dead.Remove(o); break;
                    case "SUMMONING_CHANGED_TEAM": if (minions.TryGetValue(o, out var moved)) minions[o] = (Number(e, "int2"), moved.Card); break;
                    case "NO_MORE_CARD_TO_DRAW": empty.Add(Number(e, "id")); break;
                    case "DAMAGE":
                        int owner = DofusOwner(o), lost = -Change(e);
                        if (owner < 0 || lost <= 0) break;
                        var side = s.Sides[1 - owner];
                        side.DofusDamage += lost;
                        left[o] = Life(e);
                        // The last ones to fall are not removed any more: the match is over.
                        if (Life(e) <= 0 && dead.Add(o)) side.DofusDestroyed++;
                        if (empty.Contains(Number(e, "parentId"))) break;
                        // By a minion of the other side, or by the card that says so, or by the one being played.
                        string by = minions.TryGetValue(Number(e, "int2"), out var m) ? m.Owner != owner ? m.Card : null : Name(e, "relatedTradingCardId") ?? (playing == 1 - owner ? card : null);
                        side.Credit(by, lost);
                        break;
                    case "FIGHT_OBJECT_REMOVED":
                        if (DofusOwner(o) is int of && of >= 0) 
                        {
                            if (!dead.Add(o)) break;
                            s.Sides[1 - of].DofusDestroyed++;
                            // Destroyed outright, by no damage: all the life it still had.
                            int rest = left.TryGetValue(o, out int n) ? n : Game.DOFUS_LIFE;
                            if (rest <= 0 || !e.Is("bool1")) break;
                            s.Sides[1 - of].DofusDamage += rest;
                            s.Sides[1 - of].Credit(Name(e, "relatedTradingCardId") ?? (playing == 1 - of ? card : null), rest);
                        }
                        else if (e.Is("bool1") && minions.TryGetValue(o, out var gone) && dead.Add(o) && (gone.Owner == 0 || gone.Owner == 1)) s.Sides[gone.Owner].Lost++;
                        break;
                }
            }
        }
        foreach (var x in s.Sides)
            if (x.By.Count > 0) { var best = x.By.OrderByDescending(b => b.Value).ThenBy(b => b.Key, StringComparer.Ordinal).First(); (x.Best, x.BestDamage) = (best.Key, best.Value); }
        return s;
    }

    static string Name(JsonItem e, string k) => Registry.NameOf(Number(e, k)) is string n ? Registry.Plain(n) : null;

    static int Life(JsonItem e) => e.TryGetProperty("valueModification1", out var v) ? Number(v, "valueAfter") : 1;
    static int Change(JsonItem e) => e.TryGetProperty("valueModification1", out var v) ? Math.Max(0, Number(v, "valueAfter")) - Number(v, "valueBefore") : 0;
}
}
