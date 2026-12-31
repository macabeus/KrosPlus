#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>The names, ids and numbers of the game's cards (CardTable.g.cs).</summary>
    public static partial class CardTable
    {
        static readonly Dictionary<char, string> keywords = new Dictionary<char, string>
        {
            ['w'] = "wall", ['f'] = "first_strike", ['u'] = "untargetable", ['n'] = "necro", ['b'] = "pile_of_bones",
            ['i'] = "irremovable", ['p'] = "piercing", ['r'] = "rallying", ['s'] = "shield",
        };

        static readonly Dictionary<string, List<string>> familiesOf = ReadFamilies();

        static Dictionary<string, List<string>> ReadFamilies()
        {
            var of = new Dictionary<string, List<string>>();
            foreach (var line in Lines(families))
            {
                var parts = line.Split('|');
                foreach (var name in parts.Skip(1))
                {
                    if (!of.TryGetValue(name, out var tags)) of[name] = tags = new List<string>();
                    tags.Add(parts[0]);
                }
            }
            return of;
        }

        /// <summary>Their death makes the HORDE of their player cheaper.</summary>
        static readonly string[] horde = { "Bat", "Beefy Bat", "Garghoul", "Ghoul", "Ghoul Ash", "Ghoul Dorak", "Ghoul Taka", "Ghourmand", "Vampyro", "Wagnar" };

        /// <summary>What lies on the ground or stands for something hidden, and test switches: never a card of a hand. What the ground does is in Rest.</summary>
        static readonly string[] notCards = { "AP Prism", "Curse Prism", "Deck Prism", "Loot", "Kwismas Gift", "Seed Reserve", "Trap", "Disable prisms repop", "Enable Prisms Repop" };

        static readonly Dictionary<int, (int First, int Second)> aimsOf = ReadAims();

        static Dictionary<int, (int, int)> ReadAims()
        {
            var of = new Dictionary<int, (int, int)>();
            foreach (var line in Lines(aims))
            {
                var f = line.Split('|');
                int first = int.Parse(f[1]), second = int.Parse(f[2]);
                foreach (var id in f[3].Split(' ')) of[int.Parse(id)] = f[0] == "m" ? (second, 0) : (first, second);
            }
            return of;
        }

        /// <summary>What a trading card points at when played, the cell of a minion aside: codes of Game.Aimed, 0 for nothing.</summary>
        public static (int First, int Second) Aims(int id) => aimsOf.TryGetValue(id, out var a) ? a : (0, 0);

        static IEnumerable<string> Lines(string s) => s.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l != "");

        /// <summary>The family tags of a card name; "Name#2" and "Name@123" too.</summary>
        public static IEnumerable<string> Families(string name) =>
            familiesOf.TryGetValue(Registry.Plain(name), out var tags) ? tags : Enumerable.Empty<string>();

        /// <summary>Every trading card with what stands for it when no code defines it. `Main`: the one that
        /// its name alone means.</summary>
        public static IEnumerable<(TradingCard Card, CardDef Fallback, bool Main)> Read()
        {
            foreach (var line in Lines(cards))
            {
                var f = line.Split('|');
                int N(int i) => f[i] == "" ? 0 : int.Parse(f[i], System.Globalization.CultureInfo.InvariantCulture);
                bool Flag(char c) => f[2].IndexOf(c) >= 0;
                var card = new TradingCard
                {
                    Id = N(0), Name = f[1], IsMinion = Flag('M'), Token = Flag('T'), Foil = Flag('F'), Usual = Flag('S'),
                    Cost = N(3), Attack = N(4), Life = N(5), Mp = N(6), God = f[7] == "" ? null : f[7], Rarity = f[8],
                };
                var d = card.IsMinion ? new CardDef(card.Name, card.Cost, card.Attack, card.Life, card.Mp) : new CardDef(card.Name, card.Cost) { TargetRequired = false };
                d.God = card.God; d.Rarity = card.Rarity; d.Token = card.Token; d.Fallback = true; d.EffectIgnored = Flag('E') && Array.IndexOf(notCards, card.Name) < 0 && !card.Name.StartsWith("[DBG]");
                foreach (char k in f[9]) d.Keywords.Add(keywords[k]);
                if (f[10] != "") d.Range = N(10);
                d.Resistance = N(11);
                if (d.God != null) d.Tags.Add(d.God.ToLowerInvariant());
                if (d.Keywords.Contains("pile_of_bones")) d.Tags.Add("chafer");
                if (Array.IndexOf(horde, card.Name) >= 0) d.Tags.Add("horde");
                d.Tags.UnionWith(Families(card.Name));
                yield return (card, d, Flag('1'));
            }
        }
    }
}
