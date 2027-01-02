#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>45 cards and how the bot plays them.</summary>
    public sealed partial class Deck
    {
        /// <summary>For a built-in deck: iop_tofu, cra_mid...</summary>
        public readonly string Key;
        public readonly string God, Name;
        /// <summary>The card whose picture stands for the deck, or null.</summary>
        public readonly string Face;
        /// <summary>Who made a built-in deck, and its page on krosmaga.tools; or null.</summary>
        public readonly string Author, Page;
        public readonly List<string> Cards;
        public readonly Policy Policy = new Policy();
        HashSet<string> names;
        /// <summary>Is this card in it?</summary>
        internal bool Has(string card) => (names ??= new HashSet<string>(Cards)).Contains(card);

        public Deck(string key, string god, string name, IEnumerable<string> cards) { Key = key; God = god; Name = name; Cards = cards.ToList(); }

        Deck(string key, string god, string name, string face, string author, string page, string policy, string cards)
        {
            Key = key; God = god; Name = name; Face = face; Author = author; Page = "https://krosmaga.tools/decks/view/" + page;
            Cards = cards.Split('|').SelectMany(x => Enumerable.Repeat(x.Substring(2), x[0] - '0')).ToList();
            foreach (var knob in policy.Split(' ')) { var kv = knob.Split('='); if (kv.Length == 2) Policy.Set(kv[0], kv[1]); }
        }

        public static IReadOnlyList<Deck> BuiltIn => builtIn;
        public static Deck Find(string key) => BuiltIn.FirstOrDefault(d => d.Key == key);

        /// <summary>How the bot plays a deck of this god that brings no policy of its own.</summary>
        public static Policy PolicyFor(string god)
        {
            var policy = (BuiltIn.LastOrDefault(d => d.God == god)?.Policy ?? new Policy()).Clone();
            policy.StartingHand = "none";                // that, and the style, are for the cards of one deck
            policy.Push = policy.Guard = policy.Hoard = 0;
            return policy;
        }

        /// <summary>What the game would refuse in this list: the size, the copies, the rarities, another god's cards.</summary>
        public List<string> Problems()
        {
            var bad = new List<string>();
            if (Cards.Count != 45) bad.Add($"the deck has {Cards.Count} cards, not 45");
            var unknown = Cards.Distinct().Where(n => !Registry.Known(n)).ToList();
            bad.AddRange(unknown.Select(n => "unknown card: " + n));
            var known = Cards.Where(n => !unknown.Contains(n)).ToList();
            foreach (var g in known.GroupBy(n => n).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var d = Registry.Get(g.Key);
                int cap = d.Rarity == "krosmic" || d.Rarity == "infinite" ? 1 : 3;
                if (g.Count() > cap) bad.Add($"{g.Key}: {g.Count()} copies (at most {cap} of a {d.Rarity} card)");
            }
            if (!string.IsNullOrEmpty(God))
                bad.AddRange(known.Distinct().Where(n => !string.IsNullOrEmpty(Registry.Get(n).God) && Registry.Get(n).God != God).Select(n => $"{n} is a card of {Registry.Get(n).God}"));
            int Of(string rarity) => known.Count(n => Registry.Get(n).Rarity == rarity);
            if (Of("krosmic") > 7) bad.Add($"{Of("krosmic")} krosmic cards (at most 7)");
            if (Of("infinite") > 5) bad.Add($"{Of("infinite")} infinite cards (at most 5)");
            return bad;
        }

        /// <summary>The cards whose effect the simulator does not play.</summary>
        public List<string> NotSimulated() => Cards.Distinct().Where(n => Registry.Known(n) && Registry.Get(n).EffectIgnored).ToList();
    }
}
