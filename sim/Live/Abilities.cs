#nullable disable
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Live
{
    /// <summary>The abilities that a minion shows as icons.</summary>
    static partial class Abilities
    {
        static readonly Dictionary<int, string> known = recorded.Split(',').ToDictionary(x => int.Parse(new string(x.TakeWhile(char.IsDigit).ToArray())), x => new string(x.SkipWhile(char.IsDigit).ToArray()));

        /// <summary>One letter each, as in the table.</summary>
        public static string Of(int trading, CardDef d) => known.TryGetValue(trading, out var x) || Registry.NameOf(trading) is string name && ByName(name, d, out x) ? x : Guess(d);

        /// <summary>Another card with as many stars has the same icons; one with other stars too, unless its effect comes at another time (Katar).</summary>
        static bool ByName(string name, CardDef d, out string icons)
        {
            if (versions.TryGetValue(name, out icons)) return true;
            foreach (var v in versions)
                if (Registry.Plain(v.Key) == Registry.Plain(name) && Registry.Known(v.Key) && Guess(Registry.Get(v.Key)) == Guess(d)) { icons = v.Value; return true; }
            return false;
        }
        static readonly Dictionary<string, string> versions = known.Where(k => Registry.NameOf(k.Key) != null).GroupBy(k => Registry.NameOf(k.Key)).ToDictionary(g => g.Key, g => g.First().Value);

        /// <summary>For a card in no recorded match: from what its effect listens to.</summary>
        public static string Guess(CardDef d)
        {
            string x = "";
            if (d.OnPlay != null) x += "s";
            if (d.OnDeath != null || d.Keywords.Contains("pile_of_bones")) x += "D";
            if (d.OnDamage != null) x += "H";
            if (d.OnKill != null) x += "B";
            if (d.OnEndOfTurn != null || d.OnStartOfTurn != null || d.OnAfterWalk != null || d.OnAllyEnter != null || d.OnAnyEnter != null || d.OnAnyDeath != null
                || d.OnAnyDamage != null || d.OnAnyReturn != null || d.OnPrismGone != null || d.OnDraw != null || d.OnCardAnnounced != null || d.OnCardPlayed != null
                || d.OnDofusDamage != null || d.OnAnyHeal != null || d.OnRallied != null || d.OnAttack != null || d.OnCardLost != null || d.OnThrow != null
                || d.OnLeave != null || d.OnDestroyDofus != null || d.StandingArmor != null || d.Aura != null || d.SelfAura != null || d.CostAura != null || d.ReplaceEntering != null) x += "S";
            return x;
        }
    }
}
