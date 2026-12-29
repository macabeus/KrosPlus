#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>A trading card of the game: its printed values. Several can share a name (levels, foils).</summary>
    public sealed class TradingCard
    {
        public int Id, Cost, Attack, Life, Mp;
        public string Name, God, Rarity;
        public bool IsMinion, Token, Foil;
        /// <summary>Seen most, among the cards of this name, in recorded matches.</summary>
        public bool Usual;
    }

    /// <summary>
    /// Every card by name. A card is defined in code in Cards/*.cs; any other card of the game is played
    /// as a plain minion, or as a spell that does nothing (CardDef.Fallback).
    ///
    /// "Name#123" is the trading card 123 when several share a name.
    /// </summary>
    public static class Registry
    {
        static readonly object gate = new object();
        static volatile Dictionary<string, CardDef> defs;
        static readonly Dictionary<string, ObjectEnter> objects = new Dictionary<string, ObjectEnter>();
        static readonly Dictionary<string, CardDef> plain = new Dictionary<string, CardDef>();
        static readonly Dictionary<int, TradingCard> trading = new Dictionary<int, TradingCard>();
        static readonly Dictionary<string, int> ids = new Dictionary<string, int>();
        static readonly Dictionary<int, string> levels = new Dictionary<int, string>();                 // trading card -> "Name" or "Name#id"
        static readonly Dictionary<string, HashSet<int>> bare = new Dictionary<string, HashSet<int>>();  // the trading cards of a bare name
        public static readonly List<CardSet> Sets = new List<CardSet>();

        /// <summary>Other files of cards, added before the first match (tests, experiments). A later one
        /// replaces cards of the same name.</summary>
        public static void Add(CardSet set) { lock (gate) { Load(); Take(set, new Dictionary<string, CardDef>(defs)); } }

        static void Take(CardSet set, Dictionary<string, CardDef> into)
        {
            Sets.Add(set);
            foreach (var c in set.Cards)
            {
                c.DefinedIn = set.Name;
                c.Tags.UnionWith(CardTable.Families(c.Name));
                into[c.Name] = c;
            }
            foreach (var o in set.Objects) objects[o.Key] = o.Value;
            defs = into;
        }

        static void Load()
        {
            if (defs != null) return;
            foreach (var (card, fallback, main) in CardTable.Read())
            {
                trading[card.Id] = card;
                plain["#" + card.Id] = fallback;
                if (main) plain[card.Name] = fallback;
            }
            var usual = new HashSet<int>(CardTable.Read().Where(c => c.Main).Select(c => c.Card.Id));
            var all = new Dictionary<string, CardDef>();
            foreach (var set in CardLibrary.All()) Take(set, all);
            Take(Cards.Rest.Set(n => plain[n.IndexOf('#') < 0 ? n : n.Substring(n.IndexOf('#'))]), all);
            Take(Cards.Levels.Set(n => all[n], id => trading[id]), all);
            foreach (var line in Cards.Levels.Table.Split('\n').Select(l => l.Trim()).Where(l => l != ""))
            {
                var parts = line.Split('|');
                foreach (var level in parts.Skip(1))
                {
                    var of = level.TrimStart('*').Split(' ').Select(int.Parse).ToList();
                    if (level[0] == '*') bare[parts[0]] = of.ToHashSet();
                    foreach (int id in of) levels[id] = level[0] == '*' ? parts[0] : parts[0] + "#" + of[0];
                }
            }
            foreach (var card in trading.Values.OrderBy(t => t.Usual).ThenBy(t => usual.Contains(t.Id)).ThenByDescending(t => t.Id))   // the last word is the usual printing's
            {
                var name = levels.TryGetValue(card.Id, out var level) ? level : card.Name;
                if (all.TryGetValue(name, out var d) && d.IsMinion == card.IsMinion) (d.Aim, d.Aim2) = CardTable.Aims(card.Id);
                (plain["#" + card.Id].Aim, plain["#" + card.Id].Aim2) = CardTable.Aims(card.Id);
            }
        }

        /// <summary>The card of this name. Throws KeyNotFoundException when the game has none.</summary>
        public static CardDef Get(string name)
        {
            var d = defs;
            if (d != null && d.TryGetValue(name, out var found)) return found;
            lock (gate)
            {
                Load();
                if (defs.TryGetValue(name, out found)) return found;
                int hash = name.IndexOf('#');
                if (!(hash >= 0 && plain.TryGetValue(name.Substring(hash), out found)) && !plain.TryGetValue(hash < 0 ? name : name.Substring(0, hash), out found))
                    throw new KeyNotFoundException("unknown card: " + name);
                var c = new CardDefCopy(found, name).Def;
                defs = new Dictionary<string, CardDef>(defs) { [name] = c };
                return c;
            }
        }

        readonly struct CardDefCopy
        {
            public readonly CardDef Def;
            public CardDefCopy(CardDef d, string name)
            {
                Def = d.IsMinion ? new CardDef(name, d.Cost, d.Attack, d.Life, d.Mp) : new CardDef(name, d.Cost) { TargetRequired = false };
                Def.Keywords = d.Keywords; Def.Tags = d.Tags; Def.Range = d.Range; Def.Resistance = d.Resistance;
                Def.God = d.God; Def.Rarity = d.Rarity; Def.Token = d.Token; Def.Fallback = true; Def.EffectIgnored = d.EffectIgnored; Def.Aim = d.Aim; Def.Aim2 = d.Aim2;
            }
        }

        public static bool Known(string name) { try { Get(name); return true; } catch (KeyNotFoundException) { return false; } }
        public static ObjectEnter Object(string name) => objects.TryGetValue(name, out var o) ? o : null;

        /// <summary>The cards defined in code.</summary>
        public static IEnumerable<CardDef> Defined { get { lock (gate) { Load(); return defs.Values.Where(d => !d.Fallback).ToList(); } } }

        /// <summary>Every trading card of the game.</summary>
        public static IEnumerable<TradingCard> TradingCards { get { lock (gate) { Load(); return trading.Values; } } }
        public static TradingCard Trading(int id) { lock (gate) { Load(); return trading.TryGetValue(id, out var c) ? c : null; } }

        /// <summary>The simulator's name of a trading card, its star level included: "Adamai#446". Null when there is none.</summary>
        public static string NameOf(int id) { lock (gate) { Load(); return levels.TryGetValue(id, out var n) ? n : trading.TryGetValue(id, out var c) ? c.Name : null; } }

        /// <summary>The trading card that best matches a card of the simulator.</summary>
        public static int IdOf(string name)
        {
            lock (gate)
            {
                Load();
                if (ids.TryGetValue(name, out int id)) return id;
                string real = name;
                int hash = real.IndexOf('#');
                if (hash >= 0 && int.TryParse(real.Substring(hash + 1), out int forced) && trading.ContainsKey(forced)) return ids[name] = forced;
                string b = hash < 0 ? real : real.Substring(0, hash);
                var d = Get(name);
                var best = trading.Values.Where(c => c.Name == b && (hash >= 0 || !bare.TryGetValue(b, out var of) || of.Contains(c.Id))).OrderBy(c => c.Cost != d.Cost)
                    .ThenBy(c => d.IsMinion && (c.Attack != d.Attack || c.Life != d.Life || c.Mp != d.Mp)).ThenBy(c => !c.Usual).ThenBy(c => c.Foil).ThenBy(c => c.Id).FirstOrDefault();
                if (best == null) throw new KeyNotFoundException("no trading card named " + name);
                return ids[name] = best.Id;
            }
        }
    }
}
