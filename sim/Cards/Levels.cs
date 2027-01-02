#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace KrosPlus.Sim.Cards
{
    /// <summary>
    /// Different cards of one name. Those with stars are "Adamai#1", "Adamai#2" and "Adamai#3", the number of stars on the
    /// card; "Adamai" alone is no card. Without stars (a token or an old card with the name of a card that decks can hold)
    /// the name is the card of the decks, and "Drhellzerker@314" the trading card 314.
    /// </summary>
    static class Levels
    {
        // name | the trading cards with 1 star (its foil too) | 2 stars | 3 stars; empty: no card of this name has so many
        const string Stars = @"
Adamai|446 1387|329 1093|61 1489
Alibert|395 1214|53 1475|221 1582
Amalia|351 729|215 1598|459 1351
Arpagone|611 1327|889 1752|747 1628
Atcham|143 1096|268 1035|239 1067
Bakara|409 899|523 1028|251 1247
Bump|804 1610|727 2665|769 1636
Cleome|244 1924|705 1170|170 1087
Count Harebourg|461 1048|511 1319|574 1552
Dathura|864 1374|822 1635|610 1419
Dragon Pig|81 676|469 1368|565 831
Echo|684 1652|1856 2051|914 1866
Evangelyne|444 1127|493 1213|340 656
Goultard|185 1449|425 1098|
Grougaloragran|157 873|135 1444|104 779
Indie|580 1315|440 1162|557 1450
Jahash|114 1003|919 1263|1578 1719
Joris|288 1251|480 1132|
Julith Jurgen|420 1220|124 1085|431 1161
Justice|87 935|345 1276|520 1104
Kabrok|311 934|310 2106|
Katar|207 968|369 1123|289 1496
Khan Karkass|161 1390|240 2135|390 745
Kriss Krass|490 1109|879 1453|652 2148
Lilotte|563 1158|249 821|237 1152
Little Ogrest|917 1821|795 1561|972 1597
Lou|321 1208|343 1287|142 874
Marline|320 1135|31 1435|308 1221
Mishell|735 1654|890 1815|1837 2281
Nox||141 2256|285 1325
Oropo|811 1665|985 2702|744 1391
Otomai|457 1336|426 1136|205 636
Percedal|8 2503|77 700|109 1024
Phaerys|775 1726|667 1605|785 1686
Poo|912 2713|669 1510|699 1383
Qilby|579 1518|394 1366|389 1155
Remington Smisse|472 1430|396 590|74 1018
Ruel Stroud|100 781|147 2417|450 1242
Toxine|907 1827|764 1679|800 1588
Ush|132 1189|168 1092|335 730
Vampyro||670 2751|631 1458
Yugo|134 2537|525 1228|356 902
";
        // name | its trading cards | another card of this name | ...
        const string SameName = @"
Drhellzerker|859 1529|314 787|1199 1842
Lethal Trap|905 1675|252
White Gobbly|376 628|232
";

        /// <summary>The simulator's name of every trading card listed here, the card's usual printing first.</summary>
        public static IEnumerable<(string Name, List<int> Ids)> Names()
        {
            foreach (var (table, stars) in new[] { (Stars, true), (SameName, false) })
                foreach (var line in table.Split('\n').Select(l => l.Trim()).Where(l => l != ""))
                {
                    var parts = line.Split('|');
                    for (int i = 1; i < parts.Length; i++)
                    {
                        if (parts[i] == "") continue;
                        var ids = parts[i].Split(' ').Select(int.Parse).ToList();
                        yield return (stars ? parts[0] + "#" + i : i == 1 ? parts[0] : parts[0] + "@" + ids[0], ids);
                    }
                }
        }

        static CardDef Copy(CardDef of, string name, TradingCard card)
        {
            var d = new CardDef(name, card.Cost, card.Attack, card.Life, card.Mp);
            foreach (var f in typeof(CardDef).GetFields(BindingFlags.Instance | BindingFlags.Public)) if (!f.IsInitOnly) f.SetValue(d, f.GetValue(of));
            d.Keywords = new HashSet<string>(of.Keywords);
            d.Tags = new HashSet<string>(of.Tags);
            return d;
        }

        /// <summary>The cards that do what another one of their name does, with other numbers, or nearly.</summary>
        public static CardSet Set(Func<string, CardDef> named, Func<string, TradingCard> card)
        {
            var set = new CardSet { Name = "Levels" };
            void Like(string of, string name, Action<CardDef> change = null)
            {
                var d = Copy(named(of), name, card(name));
                change?.Invoke(d);
                set.Cards.Add(d);
            }
            foreach (var (of, names) in new[]
            {
                ("Arpagone#2", new[] { "Arpagone#1" }), ("Cleome#3", new[] { "Cleome#1", "Cleome#2" }), ("Dragon Pig#1", new[] { "Dragon Pig#2", "Dragon Pig#3" }), ("Echo#1", new[] { "Echo#2", "Echo#3" }), ("Percedal#3", new[] { "Percedal#1", "Percedal#2" }), ("Poo#3", new[] { "Poo#2" }), ("Qilby#2", new[] { "Qilby#1" }), ("Ruel Stroud#2", new[] { "Ruel Stroud#1", "Ruel Stroud#3" }), ("Yugo#1", new[] { "Yugo#3", "Yugo#2" }),
            }) foreach (var name in names) Like(of, name);

            Like("Adamai#2", "Adamai#1", d => d.TargetFilter = (g, p, m) => g.AttackOf(m) <= 3);
            Like("Mishell#3", "Mishell#1", d => d.OnPlay = (g, c) => g.TakeFromDeck(c.Player, x => x.IsMinion && x.Cost == 2));
            Like("Mishell#3", "Mishell#2", d => d.OnPlay = (g, c) => g.TakeFromDeck(c.Player, x => x.IsMinion && x.Cost == 3));
            Like("Jahash#1", "Jahash#2", d => d.OnPlay = (g, c) => Spell(g, c.Player, 3));
            Like("Jahash#1", "Jahash#3", d => d.OnPlay = (g, c) => Spell(g, c.Player, 4));
            Like("Poo#3", "Poo#1", d =>
            {
                var two = d.SelfAura;
                d.SelfAura = (g, me) => two(g, me) == null ? null : Given.Resistance1;
            });
            Like("Bump#3", "Bump#1", d => d.OnPlay = Rally((g, c, m) => m.Col == c.Minion.Col));
            Like("Bump#3", "Bump#2", d => d.OnPlay = Rally((g, c, m) => g.HalfCols(c.Player).Contains(m.Col)));
            Like("Oropo#1", "Oropo#2", d => { d.OnDeath = null; d.OnPlay = (g, c) => Forgotten(g, c.Player); });
            Like("Oropo#1", "Oropo#3", d => { d.OnDeath = null; d.OnEndOfTurn = (g, me) => Forgotten(g, me.Owner); });
            Like("Lilotte#3", "Lilotte#1", d => d.OnCardPlayed = (g, me, c) => { if (c.Player != me.Owner && c.Def.IsMinion && me.Alive) g.Charge(me, 1); });
            Like("Toxine#3", "Toxine#2", d => d.OnPlay = (g, c) =>
            {
                foreach (var m in g.Front(g.Minions)) if (m != c.Minion && m.OnBoard && m.Def.Rarity == "uncommon") g.Destroy(m, source: c.Minion);
            });
            Like("Bakara#2", "Bakara#1", d => d.OnPlay = (g, c) =>
            {
                var pile = g.Players[c.Player].Discard;
                int i = pile.FindLastIndex(n => !g.Def(n).IsMinion);
                if (i >= 0) g.Give(c.Player, pile.TakeAt(i));
            });
            Like("Vampyro#3", "Vampyro#2", d => d.OnPlay = (g, c) => g.Cheaper(c.Player, x => x.IsMinion));
            Like("Kabrok#2", "Kabrok#1", d => { d.CostAura = null; d.OnPlay = (g, c) => { for (int i = 0; i < 2; i++) g.Make(c.Player, "Crobak"); }; });
            Like("Justice#1", "Justice#2", d => d.OnPlay = (g, c) => { if (c.Target != null) { g.Silence(c.Target); g.SetAttack(c.Target, 3); } });
            Like("Khan Karkass#1", "Khan Karkass#2", d => { d.OnPlay = null; d.OnDamage = (g, me, n, s) => g.Make(me.Owner, "Fan"); });
            Like("Evangelyne#3", "Evangelyne#2", d =>
            {
                var far = d.SelfAura;
                d.SelfAura = (g, me) => far(g, me) == null ? null : Given.Attack2;
            });
            Like("Indie#1", "Indie#2", d => d.OnDeath = (g, me, s) =>
            {
                var pile = g.Players[me.Owner].Discard;
                var at = Enumerable.Range(0, pile.Count).Where(i => g.Def(pile[i]).Rarity == "infinite" && pile[i] != me.Card).ToList();
                if (at.Count > 0 && g.Give(me.Owner, pile.TakeAt(g.Rng.Choice(at))) is Card c) c.CostDelta--;
            });
            Like("Indie#1", "Indie#3", d => d.OnDeath = (g, me, s) =>
            {
                var pl = g.Players[me.Owner];
                foreach (var n in pl.Discard.Where(n => n != me.Card && g.Def(n).Rarity == "infinite").ToList()) { pl.Discard.Remove(n); pl.Deck.Add(g.NewCard(n)); }
            });
            Like("Dathura#2", "Dathura#3", d => d.OnPlay = (g, c) =>
            {
                int n = g.Enemies(c.Player).Count(m => g.HalfCols(c.Player).Contains(m.Col));
                g.DealDamageMany(g.Enemies(c.Player), n, c.Minion);
            });
            Like("Count Harebourg#1", "Count Harebourg#3", d => d.OnPlay = (g, c) => { for (int i = 0; i < Game.ROWS; i++) g.RemovePrism(1 - c.Player, Game.Direction(c.Player) > 0 ? Game.ROWS - 1 - i : i, c.Player); });
            Like("Count Harebourg#1", "Count Harebourg#2", d => { d.OnPlay = null; d.Keywords.Add("prisms_twice"); });
            Like("Alibert#3", "Alibert#1", d => d.OnPlay = (g, c) => g.Make(c.Player, "Blanquette"));
            Like("Drhellzerker", "Drhellzerker@314", d => d.OnPlay = (g, c) => g.Discard(c.Player));
            Like("Drhellzerker", "Drhellzerker@1199");
            Like("Julith Jurgen#3", "Julith Jurgen#1", d => { d.OnDofusDamage = null; d.OnAnyEnter = (g, me, o, how) => { if (o.Owner != me.Owner && how != "transform") g.DealDamage(o, 1, me); }; });
            Like("Lilotte#3", "Lilotte#2", d => { d.OnCardPlayed = null; d.OnPrismGone = (g, me, side, by) => g.Charge(me, 1); });
            Like("Lou#2", "Lou#1", d =>
            {
                d.TargetsFrom = (g, p) => Enumerable.Range(0, Game.ROWS).Select(r => new Cell(Game.SummonCol(p), r)).Where(x => !g.Prisms[p][x.Row] && !g.Grid.Has(x) && !g.Objects.Has(x)).Select(Target.At).ToList();
                d.OnPlay = (g, c) => { if (!c.TargetCell.IsNone) g.RespawnPrisms(c.Player, new[] { c.TargetCell.Row }); };
            });
            Like("Phaerys#2", "Phaerys#1", d => { d.Target = "row"; d.OnPlay = (g, c) => { foreach (var m in g.RowMinions(c.TargetRow)) if (m != c.Minion) g.Silence(m); }; });
            Like("Remington Smisse#2", "Remington Smisse#1", d => d.OnDeath = (g, me, s) => g.PlaceObject(me.Cell, "Bomb", me.Owner));
            Like("Remington Smisse#2", "Remington Smisse#3", d =>
            {
                d.OnDeath = null;
                d.TargetsFrom = (g, p) => new[] { 1 - p, p }.SelectMany(s => Enumerable.Range(0, Game.ROWS).Where(r => g.Prisms[s][r]).Select(r => Target.At(new Cell(Game.SummonCol(s), r)))).ToList();
                d.Puts = true;
                d.OnPlay = (g, c) => { if (!c.TargetCell.IsNone) g.Transmute(c.TargetCell, () => g.PlaceObject(c.TargetCell, "Bomb", c.Player), c.Player); };
            });
            foreach (var name in new[] { "Ush#2", "Ush#3" })
                Like("Ush#1", name, d =>
                {
                    // the Dofus of his row and the one pointed at; never a destroyed one
                    d.TargetsFrom = (g, p) => Enumerable.Range(0, Game.ROWS).Where(r => !g.Dofus[name == "Ush#2" ? p : 1 - p][r].Destroyed).Select(r => Target.Dofus(name == "Ush#2" ? p : 1 - p, r)).ToList();
                    d.OnPlay = (g, c) =>
                    {
                        if (c.TargetDofus.IsNone || c.TargetDofus.Row == c.Minion.Row || g.Dofus[c.TargetDofus.Owner][c.Minion.Row].Destroyed) return;
                        g.SwapDofus(c.TargetDofus.Owner, c.Minion.Row, c.TargetDofus.Row);
                    };
                });
            Like("White Gobbly", "White Gobbly@232");
            set.Notes = new[]
            {
                "Bump#1 gives its armor to the allies in its own column, not its row (recorded 2027-01-02).",
                "The number after # is the stars on the card. A level whose effect has no code is played without it.",
                "Not in any recorded match, written from the card alone: Mishell#1, Mishell#2, Jahash#2, Jahash#3, Poo#1, Bump#2, Oropo#2, Oropo#3, Lilotte#1, Toxine#2, Bakara#1, Vampyro#2, Kabrok#1, Justice#2, Khan Karkass#2, Evangelyne#2, Alibert#1, Drhellzerker@314, Julith Jurgen#1, Lilotte#2, Lou#1, Phaerys#1, Remington Smisse#1, Remington Smisse#3, Ush#2, Ush#3, White Gobbly@232, Count Harebourg#2.",
            };
            return set;
        }

        static void Spell(Game g, int p, int less)
        {
            var c = g.TakeFromDeck(p, x => !x.IsMinion);
            if (c != null) c.CostDelta -= less;
        }

        static void Forgotten(Game g, int p) => g.TakeFromDeck(p, x => x.Tags.Contains("forgotten"));

        static Action<Game, PlayCtx> Rally(Func<Game, PlayCtx, Minion, bool> who) => (g, c) =>
        {
            var me = c.Minion;
            if (c.How == "play" && me != null && me.Alive && g.HasKw(me, "rallying")) g.Rally(me);
            if (me == null || !me.Alive) return;
            foreach (var m in g.Allies(c.Player)) if (m != me && who(g, c, m)) g.AddArmor(m, 2);
        };
    }
}
