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
        public static string Of(int trading, CardDef d) => known.TryGetValue(trading, out var x) || byName.TryGetValue(Plain(Registry.NameOf(trading)), out x) ? x : Guess(d);

        /// <summary>Another version of a card has the same icons.</summary>
        static readonly Dictionary<string, string> byName = known.Where(k => Registry.NameOf(k.Key) != null).GroupBy(k => Plain(Registry.NameOf(k.Key))).ToDictionary(g => g.Key, g => g.First().Value);
        static string Plain(string name) => name?.Split('#')[0] ?? "";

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
