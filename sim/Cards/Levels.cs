#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace KrosPlus.Sim.Cards
{
    /// <summary>
    /// Cards that exist in several star levels: one name, but other numbers or another effect. The bare name is the
    /// level marked with *; the others are "Name#id", with the first id of their line. Also a token or an old card with the
    /// name of a card that decks can hold.
    /// </summary>
    static class Levels
    {
        // name | the trading cards of a level (its foil too) | ...
        public const string Table = @"
Adamai|61 1489|*329 1093|446 1387
Alibert|53 1475|*221 1582|395 1214
Amalia|*215 1598|351 729|459 1351
Arpagone|611 1327|747 1628|*889 1752
Atcham|*143 1096|239 1067|268 1035
Bakara|251 1247|409 899|*523 1028
Bump|727 2665|*769 1636|804 1610
Cleome|*170 1087|244 1924|705 1170
Count Harebourg|*461 1048|511 1319|574 1552
Dathura|610 1419|*822 1635|864 1374
Dragon Pig|*81 676|469 1368|565 831
Drhellzerker|*859 1529|314 787|1199 1842
Echo|*684 1652|914 1866|1856 2051
Evangelyne|*340 656|444 1127|493 1213
Goultard|*185 1449|425 1098
Grougaloragran|*104 779|135 1444|157 873
Indie|440 1162|557 1450|*580 1315
Jahash|*114 1003|919 1263|1578 1719
Joris|288 1251|*480 1132
Julith Jurgen|124 1085|420 1220|*431 1161
Justice|*87 935|345 1276|520 1104
Kabrok|*310 2106|311 934
Katar|*207 968|289 1496|369 1123
Khan Karkass|*161 1390|240 2135|390 745
Kriss Krass|490 1109|*652 2148|879 1453
Lethal Trap|252|*905 1675
Lilotte|*237 1152|249 821|563 1158
Little Ogrest|*795 1561|917 1821|972 1597
Lou|142 874|321 1208|*343 1287
Marline|31 1435|*308 1221|320 1135
Mishell|735 1654|890 1815|*1837 2281
Nox|*141 2256|285 1325
Oropo|744 1391|*811 1665|985 2702
Otomai|*205 636|426 1136|457 1336
Percedal|8 2503|77 700|*109 1024
Phaerys|*667 1605|775 1726|785 1686
Poo|669 1510|*699 1383|912 2713
Qilby|389 1155|*394 1366|579 1518
Remington Smisse|74 1018|*396 590|472 1430
Ruel Stroud|100 781|*147 2417|450 1242
Toxine|764 1679|*800 1588|907 1827
Ush|*132 1189|168 1092|335 730
Vampyro|*631 1458|670 2751
White Gobbly|232|*376 628
Yugo|*134 2537|356 902|525 1228
";

        static CardDef Copy(CardDef of, TradingCard card)
        {
            var d = new CardDef(card.Name + "#" + card.Id, card.Cost, card.Attack, card.Life, card.Mp);
            foreach (var f in typeof(CardDef).GetFields(BindingFlags.Instance | BindingFlags.Public)) if (!f.IsInitOnly) f.SetValue(d, f.GetValue(of));
            d.Keywords = new HashSet<string>(of.Keywords);
            d.Tags = new HashSet<string>(of.Tags);
            return d;
        }

        /// <summary>The levels that do what the bare name does, with other numbers.</summary>
        public static CardSet Set(Func<string, CardDef> named, Func<int, TradingCard> card)
        {
            var set = new CardSet { Name = "Levels" };
            void Like(string name, int id, Action<CardDef> change = null)
            {
                var d = Copy(named(name), card(id));
                change?.Invoke(d);
                set.Cards.Add(d);
            }
            foreach (var (name, ids) in new[]
            {
                ("Arpagone", new[] { 611 }), ("Cleome", new[] { 244, 705 }), ("Dragon Pig", new[] { 469, 565 }), ("Echo", new[] { 1856, 914 }),
                ("Percedal", new[] { 8, 77 }), ("Poo", new[] { 669 }), ("Qilby", new[] { 579 }), ("Ruel Stroud", new[] { 100, 450 }), ("Yugo", new[] { 356, 525 }),
            }) foreach (int id in ids) Like(name, id);

            Like("Adamai", 446, d => d.TargetFilter = (g, p, m) => g.AttackOf(m) <= 3);
            Like("Mishell", 735, d => d.OnPlay = (g, c) => g.TakeFromDeck(c.Player, x => x.IsMinion && x.Cost == 2));
            Like("Mishell", 890, d => d.OnPlay = (g, c) => g.TakeFromDeck(c.Player, x => x.IsMinion && x.Cost == 3));
            Like("Jahash", 919, d => d.OnPlay = (g, c) => Spell(g, c.Player, 3));
            Like("Jahash", 1578, d => d.OnPlay = (g, c) => Spell(g, c.Player, 4));
            Like("Poo", 912, d =>
            {
                var two = d.SelfAura;
                d.SelfAura = (g, me) => two(g, me) == null ? null : new Bonus { Resistance = 1 };
            });
            Like("Bump", 804, d => d.OnPlay = Rally((g, c, m) => m.Row == c.Minion.Row));
            Like("Bump", 727, d => d.OnPlay = Rally((g, c, m) => g.HalfCols(c.Player).Contains(m.Col)));
            Like("Oropo", 985, d => { d.OnDeath = null; d.OnPlay = (g, c) => Forgotten(g, c.Player); });
            Like("Oropo", 744, d => { d.OnDeath = null; d.OnEndOfTurn = (g, me) => Forgotten(g, me.Owner); });
            Like("Lilotte", 563, d => d.OnCardPlayed = (g, me, c) => { if (c.Player != me.Owner && c.Def.IsMinion && me.Alive) g.Charge(me, 1); });
            Like("Toxine", 764, d => d.OnPlay = (g, c) =>
            {
                foreach (var m in g.Front(g.Minions)) if (m != c.Minion && m.OnBoard && m.Def.Rarity == "uncommon") g.Destroy(m, source: c.Minion);
            });
            Like("Bakara", 409, d => d.OnPlay = (g, c) =>
            {
                var pile = g.Players[c.Player].Discard;
                int i = pile.FindLastIndex(n => !g.Def(n).IsMinion);
                if (i >= 0) g.Give(c.Player, pile.TakeAt(i));
            });
            Like("Vampyro", 670, d => d.OnPlay = (g, c) => g.Cheaper(c.Player, x => x.IsMinion));
            Like("Kabrok", 311, d => { d.CostAura = null; d.OnPlay = (g, c) => { for (int i = 0; i < 2; i++) g.Make(c.Player, "Crobak"); }; });
            Like("Justice", 345, d => d.OnPlay = (g, c) => { if (c.Target != null) { g.Silence(c.Target); g.SetAttack(c.Target, 3); } });
            Like("Khan Karkass", 240, d => { d.OnPlay = null; d.OnDamage = (g, me, n, s) => g.Make(me.Owner, "Fan"); });
            Like("Evangelyne", 493, d =>
            {
                var far = d.SelfAura;
                d.SelfAura = (g, me) => far(g, me) == null ? null : new Bonus { Attack = 2 };
            });
            Like("Indie", 440, d => d.OnDeath = (g, me, s) =>
            {
                var pile = g.Players[me.Owner].Discard;
                var at = Enumerable.Range(0, pile.Count).Where(i => g.Def(pile[i]).Rarity == "infinite" && pile[i] != me.Card).ToList();
                if (at.Count > 0 && g.Give(me.Owner, pile.TakeAt(g.Rng.Choice(at))) is Card c) c.CostDelta--;
            });
            Like("Indie", 557, d => d.OnDeath = (g, me, s) =>
            {
                var pl = g.Players[me.Owner];
                foreach (var n in pl.Discard.Where(n => n != me.Card && g.Def(n).Rarity == "infinite").ToList()) { pl.Discard.Remove(n); pl.Deck.Add(g.NewCard(n)); }
            });
            Like("Dathura", 610, d => d.OnPlay = (g, c) =>
            {
                int n = g.Enemies(c.Player).Count(m => g.HalfCols(c.Player).Contains(m.Col));
                g.DealDamageMany(g.Enemies(c.Player), n, c.Minion);
            });
            Like("Count Harebourg", 574, d => d.OnPlay = (g, c) => { for (int i = 0; i < Game.ROWS; i++) g.RemovePrism(1 - c.Player, Game.Direction(c.Player) > 0 ? Game.ROWS - 1 - i : i, c.Player); });
            Like("Count Harebourg", 511, d => { d.OnPlay = null; d.Keywords.Add("prisms_twice"); });
            Like("Alibert", 395, d => d.OnPlay = (g, c) => g.Make(c.Player, "Blanquette"));
            Like("Drhellzerker", 314, d => d.OnPlay = (g, c) => g.Discard(c.Player));
            Like("Drhellzerker", 1199);
            Like("Julith Jurgen", 420, d => { d.OnDofusDamage = null; d.OnAnyEnter = (g, me, o, how) => { if (o.Owner != me.Owner && how != "transform") g.DealDamage(o, 1, me); }; });
            Like("Lilotte", 249, d => { d.OnCardPlayed = null; d.OnPrismGone = (g, me, side, by) => g.Charge(me, 1); });
            Like("Lou", 321, d =>
            {
                d.TargetsFrom = (g, p) => Enumerable.Range(0, Game.ROWS).Select(r => new Cell(Game.SummonCol(p), r)).Where(x => !g.Prisms[p][x.Row] && !g.Grid.Has(x) && !g.Objects.Has(x)).Select(Target.At).ToList();
                d.OnPlay = (g, c) => { if (!c.TargetCell.IsNone) g.RespawnPrisms(c.Player, new[] { c.TargetCell.Row }); };
            });
            Like("Phaerys", 775, d => { d.Target = "row"; d.OnPlay = (g, c) => { foreach (var m in g.RowMinions(c.TargetRow)) if (m != c.Minion) g.Silence(m); }; });
            Like("Remington Smisse", 472, d => d.OnDeath = (g, me, s) => g.PlaceObject(me.Cell, "Bomb", me.Owner));
            Like("Remington Smisse", 74, d =>
            {
                d.OnDeath = null;
                d.TargetsFrom = (g, p) => new[] { 1 - p, p }.SelectMany(s => Enumerable.Range(0, Game.ROWS).Where(r => g.Prisms[s][r]).Select(r => Target.At(new Cell(Game.SummonCol(s), r)))).ToList();
                d.Puts = true;
                d.OnPlay = (g, c) => { if (!c.TargetCell.IsNone) g.PlaceObject(c.TargetCell, "Bomb", c.Player); };
            });
            foreach (int id in new[] { 168, 335 })
                Like("Ush", id, d =>
                {
                    // the Dofus of his row and the one pointed at; never a destroyed one
                    d.TargetsFrom = (g, p) => Enumerable.Range(0, Game.ROWS).Where(r => !g.Dofus[id == 168 ? p : 1 - p][r].Destroyed).Select(r => Target.Dofus(id == 168 ? p : 1 - p, r)).ToList();
                    d.OnPlay = (g, c) =>
                    {
                        if (c.TargetDofus.IsNone || c.TargetDofus.Row == c.Minion.Row || g.Dofus[c.TargetDofus.Owner][c.Minion.Row].Destroyed) return;
                        g.SwapDofus(c.TargetDofus.Owner, c.Minion.Row, c.TargetDofus.Row);
                    };
                });
            Like("White Gobbly", 232);
            set.Notes = new[]
            {
                "The other levels of a card (\"Adamai#446\") are the bare name's code with their own printed numbers; those whose effect is another one, and has no code, are played without it.",
                "Not in any recorded match, written from the card alone: Mishell#735 and #890, Jahash#919 and #1578, Poo#912, Bump#804 and #727, Oropo#985 and #744, Lilotte#563, Toxine#764, Bakara#409, Vampyro#670, Kabrok#311, Justice#345, Khan Karkass#240, Evangelyne#493, Alibert#395, Drhellzerker#314, Julith Jurgen#420, Lilotte#249, Lou#321, Phaerys#775, Remington Smisse#472 and #74, Ush#168 and #335, White Gobbly#232, Count Harebourg#511.",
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
