#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>
    /// How a built-in deck plays, measured in matches of the bot of an offline match against itself, every deck against
    /// every other (`krosplus sim styles`, which writes DeckStyles.g.cs). Measure again when the bot or a deck changes.
    /// </summary>
    public sealed partial class DeckStyle
    {
        public string Key;
        public int Matches;
        /// <summary>The share of matches won against the other built-in decks (a draw is half a win).</summary>
        public double WinRate;
        /// <summary>How long its matches are; what it holds and has on the board when it ends a turn.</summary>
        public double Turns, Hand, Minions;
        /// <summary>The life it took from the enemy Dofus before its eighth turn. This is what orders the decks from cautious to aggressive.</summary>
        public double Early;
        /// <summary>The cards that took the most life from the Dofus, with their share of all it took. Without Curse, which the Prisms give to every deck.</summary>
        public List<(string Card, double Share)> Threats = new List<(string, double)>();
        /// <summary>The cards it plays most reliably: in this share of the matches in which it drew them.</summary>
        public List<(string Card, double Share)> Favourites = new List<(string, double)>();
        /// <summary>Two cards played in the same turn: how often, of the matches in which both were played, and how many times as often as chance would have it.</summary>
        public List<(string First, string Second, double Share, double Times)> Combos = new List<(string, string, double, double)>();

        static Dictionary<string, DeckStyle> all;
        static Dictionary<string, DeckStyle> All => all ??= measured.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(Parse).ToDictionary(s => s.Key);

        /// <summary>Null for a deck that was not measured.</summary>
        public static DeckStyle Of(Deck deck) => deck?.Key != null && All.TryGetValue(deck.Key, out var s) ? s : null;

        /// <summary>1 (the most cautious fifth of the built-in decks) to 5 (the most aggressive fifth).</summary>
        public int Aggression => 1 + 5 * All.Values.Count(s => s.Early < Early) / All.Count;
        public static readonly string[] Names = { "Very cautious", "Cautious", "Balanced", "Aggressive", "Very aggressive" };
        public string Name => Names[Aggression - 1];
        /// <summary>1: the easiest fifth of the built-in decks to beat, to 5: the hardest.</summary>
        public int Difficulty => 1 + 5 * All.Values.Count(s => s.WinRate < WinRate) / All.Count;

        // ---- one line per deck -----------------------------------------------------------------

        static string N(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
        static double N(string x) => double.Parse(x, CultureInfo.InvariantCulture);

        public override string ToString() => string.Join("\t", Key, Matches.ToString(CultureInfo.InvariantCulture), N(WinRate), N(Turns), N(Hand), N(Minions), N(Early),
            string.Join("|", Threats.Select(c => c.Card + "=" + N(c.Share))), string.Join("|", Favourites.Select(c => c.Card + "=" + N(c.Share))),
            string.Join("|", Combos.Select(c => c.First + "+" + c.Second + "=" + N(c.Share) + "=" + N(c.Times))));

        static DeckStyle Parse(string line)
        {
            var p = line.TrimEnd('\r').Split('\t');
            string[][] Items(string text) => text.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', '+')).ToArray();
            return new DeckStyle
            {
                Key = p[0], Matches = int.Parse(p[1], CultureInfo.InvariantCulture), WinRate = N(p[2]), Turns = N(p[3]), Hand = N(p[4]), Minions = N(p[5]), Early = N(p[6]),
                Threats = Items(p[7]).Select(x => (x[0], N(x[1]))).ToList(), Favourites = Items(p[8]).Select(x => (x[0], N(x[1]))).ToList(),
                Combos = Items(p[9]).Select(x => (x[0], x[1], N(x[2]), N(x[3]))).ToList(),
            };
        }
    }
}
