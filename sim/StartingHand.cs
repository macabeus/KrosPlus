#nullable disable
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>
    /// Which starting cards the bot replaces with a deck that wants something else than the common rule (by cost).
    /// Policy.StartingHand names one, by the key of its deck. They follow what Rafuu tells about the deck on its page.
    /// Only those stay here that win more in thousands of matches; what was tried and did not help is in docs/simulator.md.
    /// </summary>
    public sealed class StartingHand
    {
        /// <summary>If any are named, all others are replaced.</summary>
        public string[] Only = { };
        /// <summary>These are replaced; the common rule decides on the rest.</summary>
        public string[] Toss = { };
        /// <summary>Kept only beside a minion for turn 2 or 3.</summary>
        public string[] WithCurve = { };

        public static readonly IReadOnlyDictionary<string, StartingHand> Known = new Dictionary<string, StartingHand>
        {
            // minions first: the spells that strengthen and move them need a board
            ["iop_tofu"] = new StartingHand { Toss = new[] { "Charge", "Jump", "Compulsion", "Hour of Glory" } },
            // minions that draw, and Temporal Dust although it costs 5: it removes one and pays for itself
            ["xelor_rollback"] = new StartingHand
            {
                Only = new[] { "Young Drheller", "Bat", "Alibert#2", "Stubbyob Chopper", "Ghoul", "Miss Night", "Temporal Dust" },
                WithCurve = new[] { "Desynchronization" },
            },
        };

        /// <summary>Must card i of the hand go? null: the common rule decides.</summary>
        public bool? Replaces(List<Card> hand, int i)
        {
            string name = hand[i].Name;
            if (WithCurve.Contains(name)) return !hand.Any(c => c.Def.IsMinion && (c.Def.Cost == 2 || c.Def.Cost == 3));
            if (Only.Length > 0) return !Only.Contains(name);
            return Toss.Contains(name) ? true : (bool?)null;
        }
    }
}
