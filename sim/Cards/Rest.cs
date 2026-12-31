#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Cards
{
    /// <summary>
    /// The other cards. Their numbers come from the card table, so only the effect is written here:
    /// Card(name, d => ...). Those checked against recorded matches come first.
    /// </summary>
    static class Rest
    {
        // ---- small words ---------------------------------------------------------------------

        static IEnumerable<Minion> Mine(Game g, int p, string tag = null, Minion but = null) =>
            g.Front(g.Minions.Where(m => m.Owner == p && m != but && (tag == null || g.HasTag(m, tag))));
        static IEnumerable<Minion> Foes(Game g, int p) => g.Enemies(p);
        static IEnumerable<Minion> Others(Game g, Minion me) => g.Front(g.Minions.Where(m => m != me));
        static bool Hurt(Minion m) => m.Life < m.MaxLife;

        static IEnumerable<Minion> Beside(Game g, Minion me) =>
            g.Minions.Where(m => m != me && Math.Abs(m.Col - me.Col) <= 1 && Math.Abs(m.Row - me.Row) <= 1).ToList();

        /// <summary>The first minion ahead on the row of `me`, whose ever it is.</summary>
        static Minion Ahead(Game g, Minion me)
        {
            int way = Game.Direction(me.Owner);
            return g.RowMinions(me.Row).Where(m => (m.Col - me.Col) * way > 0).OrderBy(m => m.Col * way).FirstOrDefault();
        }

        static List<Target> At(Game g, Func<GroundObject, bool> which) =>
            g.Objects.Items().Where(x => which(x.Value) && !g.Grid.Has(x.Cell)).OrderBy(x => x.Cell).Select(x => Target.At(x.Cell)).ToList();
        static List<Target> At(Game g, int p, string name) => At(g, o => o.Name == name && o.Owner == p);

        static IEnumerable<Cell> Where(Game g, string name, int? owner = null) =>
            g.Objects.Items().Where(x => x.Value.Name == name && (owner == null || x.Value.Owner == owner)).Select(x => x.Cell).ToList();

        static void Banish(Game g, int p, int n) => g.Banish(p, n);

        /// <summary>"Srams" are the minions of that family, not every card of the god (recorded with Army of Shadows).</summary>
        static bool Sram(CardDef d) => d.IsMinion && d.Tags.Contains("sram");

        /// <summary>The last matching card of a discard pile goes to a hand.</summary>
        static Card Retrieve(Game g, int p, Func<CardDef, bool> which, int? to = null)
        {
            var pile = g.Players[p].Discard;
            int i = pile.FindLastIndex(n => which(g.Def(n)));
            return i < 0 ? null : g.Give(to ?? p, pile.TakeAt(i));
        }

        static void Recycle(Game g, int p)
        {
            var pl = g.Players[p];
            foreach (var n in pl.Discard) pl.Deck.Add(g.NewCard(n));
            pl.Discard.Clear();
            g.Reshuffle(p);
        }

        static Dictionary<int, List<string>> byCost;
        static string RandomMinion(Game g, int cost)
        {
            byCost ??= Registry.TradingCards.Where(c => c.IsMinion && !c.Token && !c.Foil).Select(c => Registry.NameOf(c.Id)).Distinct().Where(n => n.IndexOf('@') < 0)
                .Select(n => g.Def(n)).GroupBy(d => d.Cost).ToDictionary(x => x.Key, x => x.Select(d => d.Name).OrderBy(n => n, StringComparer.Ordinal).ToList());
            return g.Rng.Choice(byCost[cost]);
        }

        static Action<Game, PlayCtx> Rally(Action<Game, PlayCtx> then = null) => (g, c) =>
        {
            if (c.How == "play" && g.HasKw(c.Minion, "rallying")) g.Rally(c.Minion);
            if (c.Minion.Alive) then?.Invoke(g, c);
        };

        static Func<Game, Minion, Minion, Bonus> Leader(string tag, int attack = 0, int mp = 0)
        {
            var gives = new Bonus { Attack = attack, Mp = mp };
            return (g, me, o) => o != me && o.Owner == me.Owner && g.HasTag(o, tag) ? gives : null;
        }

        /// <summary>BODYGUARD: the damage of the ally the player points at goes to this minion.</summary>
        static void Bodyguard(CardDef d)
        {
            d.Target = "ally";
            d.OnPlay = (g, c) => { if (c.Target != null) c.Minion.Counters["guards"] = c.Target.Uid; };
            d.ModifyDamage = (g, me, m, n, s) =>
            {
                if (m == me || !me.Counters.On("guards") || me.Counters.Int("guards") != m.Uid) return n;
                int takes = Math.Min(n, g.Toughness(me));                // the rest still reaches the ally
                using (g.Guarding(m, me)) g.DealDamage(me, takes, s);
                return n - takes;
            };
        }

        static void Shuffle(Game g, int p, int cards)
        {
            var pl = g.Players[p];
            int n = pl.Hand.Count;
            foreach (var c in pl.Hand) pl.Deck.Insert(0, c);
            pl.Hand.Clear();
            g.Draw(p, n + cards);
        }

        /// <summary>The free cells beside a dead minion on its column, and the one behind it.</summary>
        static void SummonTwo(Game g, Minion me, string name)
        {
            for (int i = 0; i < 2; i++)
            {
                var free = new[] { new Cell(me.Col, me.Row - 1), new Cell(me.Col, me.Row + 1), new Cell(me.Col - Game.Direction(me.Owner), me.Row) }
                    .Where(c => c.Playable && !g.Grid.Has(c)).ToList();
                if (free.Count > 0) g.Summon(me.Owner, name, g.Rng.Choice(free), false);
            }
        }

        static void ChargeAll(Game g, int p, IEnumerable<Minion> minions, int n)
        {
            g.Together(() => { foreach (var m in minions.OrderBy(m => -m.Col * Game.Direction(p)).ToList()) if (m.Alive) g.Charge(m, n); });
        }

        static List<Target> Columns(Game g, int p) => Enumerable.Range(1, 8).Select(c => Target.At(c, 0)).ToList();

        static void Discount(Game g, Card c, int n) { if (c != null) c.CostDelta -= n; }

        /// <summary>Every Chafer Pile of Bones, Seed, Loot, Glyph and Bomb that a card can point at.</summary>
        static readonly string[] things = { "Seed", "Bomb", "Loot", "Glyph", "Pile of Bones" };

        static bool GiftEnter(Game g, GroundObject o, Minion m)
        {
            g.Objects.Remove(m.Cell);                        // recorded: gone before it acts
            switch (g.Rng.Randrange(4))
            {
                case 0: g.Buff(m, attack: 1); break;
                case 1: g.Buff(m, armor: 1); break;
                case 2: g.Buff(m, mp: 1); break;
                default: g.DealDamage(m, 1, "Kwismas Gift"); break;
            }
            return false;
        }

        /// <summary>n Bombs on free cells beside a dead minion. The cell of the enemy that dies in the same fight is free (recorded).</summary>
        public static void Bombs(Game g, Minion me, int n)
        {
            for (; n > 0; n--)
            {
                var free = new[] { new Cell(me.Col - 1, me.Row), new Cell(me.Col + 1, me.Row), new Cell(me.Col, me.Row - 1), new Cell(me.Col, me.Row + 1) }
                    .Where(c => c.Playable && !(g.MinionAt(c.Col, c.Row) is Minion m && m.Life > 0) && !g.Objects.Has(c)).ToList();
                if (free.Count > 0) g.PlaceObject(g.Rng.Choice(free), "Bomb", me.Owner);
            }
        }

        /// <summary>A Bomb hurts enemies; a minion of its owner takes it back to the hand unharmed (recorded).</summary>
        static bool BombEnter(Game g, GroundObject o, Minion m)
        {
            if (m.Owner == o.Owner) { g.ToHand(m.Cell, o.Owner); return true; }
            g.DealDamage(m, 2, "Bomb");
            return false;
        }

        // ---- the cards -----------------------------------------------------------------------

        public static CardSet Set(Func<string, CardDef> table)
        {
            var set = new CardSet { Name = "Rest", Notes = notes };
            void Card(string name, Action<CardDef> effect)
            {
                var of = table(name);
                var d = of.IsMinion ? new CardDef(name, of.Cost, of.Attack, of.Life, of.Mp) : new CardDef(name, of.Cost);
                d.Keywords = new HashSet<string>(of.Keywords); d.Tags = new HashSet<string>(of.Tags);
                d.Range = of.Range; d.Resistance = of.Resistance; d.God = of.God; d.Rarity = of.Rarity; d.Token = of.Token;
                effect(d);
                if (!d.IsMinion && d.Target == null && d.TargetsFrom == null) d.TargetRequired = false;
                set.Cards.Add(d);
            }
            void Play(string name, string target, Action<Game, PlayCtx> does) =>
                Card(name, d => { d.Target = target; d.OnPlay = target == "minion" || target == "ally" || target == "enemy" ? (g, c) => { if (c.Target != null) does(g, c); } : does; });
            void Lay(string name, Action<Game, Minion> trap)
            {
                Card(name, d =>
                {
                    d.TargetsFrom = (g, p) => g.FreeCells().Where(x => g.HalfCols(p).Contains(x.Col)).Select(Target.At).ToList();
                    d.OnPlay = (g, c) => { if (!c.TargetCell.IsNone) g.PlaceObject(c.TargetCell, name, c.Player); };
                });
                set.Objects[name] = (g, o, m) => { if (m.Owner == o.Owner) return true; trap(g, m); return false; };
            }

            // seen in recorded matches
            Play("Activated Lethal Trap", "ally", (g, c) => g.Destroy(c.Target, "Activated Lethal Trap"));
            set.Cards[0].Token = true;
            Trap(set.Cards[0], 1);
            Card("Amsrad Cipici", d => d.PileCost = d.Banishes = 5);
            Card("Ancestral Crackler", d => { d.Resistance = 1; d.OnDeath = (g, me, s) => g.Summon(me.Owner, "Crackrock", me.Cell); });
            Card("Ancestral Treechnid", d => d.OnDeath = (g, me, s) => { SummonTwo(g, me, "Crobak"); ChargeAll(g, me.Owner, Mine(g, me.Owner).Where(m => m.Def.Name == "Crobak"), 1); });
            Card("Artheon", d =>
            {
                d.Target = "ally_dofus";
                d.OnPlay = Rally((g, c) => { if (!c.TargetDofus.IsNone) g.Dofus[c.TargetDofus.Owner][c.TargetDofus.Row].Counters["guard"] = c.Minion.Uid; });
            });
            Card("Arty", d => { d.OnPlay = Rally(); d.OnRallied = (g, me, o) => o.EnteredTurn = Math.Min(o.EnteredTurn, g.TurnId - 1); });
            Play("Asprogik Fousand", "minion", (g, c) => { int a = c.Target.Attack; g.SetAttack(c.Target, c.Minion.Attack); g.SetAttack(c.Minion, a); });
            Card("Atcham#1", d => d.ModifyDamage = (g, me, m, n, s) => m == me && s.Minion == null ? 0 : n);
            foreach (var name in new[] { "Atcham#2", "Atcham#3" }) Card(name, d => d.ModifyDamage = (g, me, m, n, s) => m == me && s.Minion == null ? 0 : n);
            Card("Baby Sadlygrove", d => d.OnPlay = (g, c) => { foreach (var m in Others(g, c.Minion)) if (!g.HasTag(m, "tofu_brotherhood")) g.Stun(m); });
            Card("Badskin", d => { d.Range = 2; d.OnEndOfTurn = (g, me) => g.RemovePrism(1 - me.Owner, me.Row, me.Owner); });
            Card("Boney Tiwabbit", d => d.OnPlay = (g, c) => { if (g.CountTag(c.Player, "cawotte") > 0) g.Charge(c.Minion, 1); });
            Card("Bould Erdash", Bodyguard);
            Card("Silas the Solitary", Bodyguard);
            Card("Breath", d => d.OnPlay = (g, c) => g.Draw(c.Player, g.Allies(c.Player).Count < g.Enemies(c.Player).Count ? 2 : 1));
            Card("Cancane", d => d.OnPlay = (g, c) =>
            {
                var first = Ahead(g, c.Minion);
                if (first == null) return;
                g.DealDamage(first, 1, c.Minion);
                var pile = g.Players[first.Owner].Discard;
                if (first.Dead && g.Discarded(first) && pile.LastIndexOf(first.Card) is int at && at >= 0) using (g.DeathOf(first)) g.Give(c.Player, pile.TakeAt(at));
            });
            Card("Celestial Gobball", d => d.OnDeath = (g, me, s) => Retrieve(g, me.Owner, x => x.IsMinion && x.Cost <= 6 && x.Tags.Contains("gobbal")));
            Card("Chafer Foot Soldier", d => { d.TargetsFrom = (g, p) => At(g, p, "Pile of Bones"); d.OnPlay = (g, c) => Bones(g, c.Player, c.TargetCell); });
            Card("Chafer King", d => d.OnPlay = (g, c) => { foreach (var cell in Where(g, "Pile of Bones", c.Player)) Bones(g, c.Player, cell); });
            Card("Chuck Briskitt", d => { d.SeesFallen = true; d.OnAnyDeath = (g, me, dead, s) => { if (dead.Owner != me.Owner) g.TakeFromDeck(me.Owner, x => x.Tags.Contains("pig")); }; });
            Card("Clot the Crapulous", d => d.OnPlay = (g, c) => g.TakeFromDeck(c.Player, x => x.IsMinion && x.Tags.Contains("sacrier")));
            Card("Craps", d => d.OnPlay = (g, c) =>
            {
                for (int n = g.FlipCoin(c.Player, "Craps") ? 6 : 3; n > 0 && g.Winner == null; n--)
                {
                    var up = Enumerable.Range(0, Game.ROWS).Where(r => !g.Dofus[1 - c.Player][r].Destroyed).ToList();
                    if (up.Count > 0) g.DamageDofus(1 - c.Player, g.Rng.Choice(up), 1, "Craps");
                }
            });
            Card("Cursed Rose", d => d.OnAnyDamage = (g, me, m, n, s) =>
            {
                if (g.Fighting && m.Owner == me.Owner && s.Minion != null && s.Minion.Owner != me.Owner && s.Minion.Alive) g.DealDamage(s.Minion, 1, me);
            });
            Play("Dastardly Dandelion", "ally_dofus", (g, c) => { if (!c.TargetDofus.IsNone) g.Dofus[c.TargetDofus.Owner][c.TargetDofus.Row].Counters["shield"] = 1; });
            Card("Davy Contest", d => d.OnPlay = (g, c) => g.Charge(c.Minion, g.RollDie(6, c.Minion)));
            Play("Dodge", "ally", (g, c) => g.Push(c.Target, 4));
            Card("Dodu", d => { d.TargetsFrom = (g, p) => At(g, p, "Seed"); d.OnPlay = (g, c) => { if (Lies(g, c, "Seed")) g.Transmute(c.TargetCell, () => g.Summon(c.Player, "Madoll", c.TargetCell)); }; });
            Card("Selk Ator", d => { d.TargetsFrom = (g, p) => At(g, p, "Seed"); d.OnPlay = (g, c) => { if (Lies(g, c, "Seed")) g.Transmute(c.TargetCell, () => g.PlaceObject(c.TargetCell, "Bush", c.Player)); }; });
            Card("Bush", d => { d.TargetsFrom = (g, p) => At(g, p, "Seed"); d.OnPlay = (g, c) => { if (Lies(g, c, "Seed")) g.Transmute(c.TargetCell, () => g.PlaceObject(c.TargetCell, "Bush", c.Player)); }; });
            Card("Elely", d => d.OnPlay = (g, c) => g.Charge(c.Minion, g.Enemies(c.Player).Count));
            Card("Emma Sacker", d => d.OnPlay = (g, c) =>
            {
                Banish(g, c.Player, 1);
                g.Players[c.Player].NextCheaper++;               // also with an empty pile, and on a later turn (both recorded)
            });
            Card("Empress Gallantine", d => d.OnHandDeath = (g, p, card, dead) => { if (dead.Owner != p) card.CostDelta--; });
            Card("First Blood", d =>
            {
                d.Target = "minion"; d.PileCost = d.Banishes = 1;
                d.OnPlay = (g, c) => { g.DealDamage(c.Target, 2, "First Blood"); };
            });
            Card("Full Moon", d =>
            {
                // Its armor does not add up, however many there are.
                d.Aura = (g, me, o) => o == me || o.Owner != me.Owner || !g.HasTag(o, "mulou") ? null
                    : new Bonus { Attack = 1, Resistance = g.Minions.First(m => m.Card == me.Card && m.Owner == me.Owner && !m.Silenced && m != o) == me ? 1 : 0 };
            });
            Play("Fumfamfim", "ally", (g, c) => g.Swap(c.Minion, c.Target));
            Card("Grufon", d => d.OnPlay = (g, c) => { if (g.FlipCoin(c.Player, c.Minion)) for (int r = 0; r < Game.ROWS; r++) g.RevealDofus(1 - c.Player, r); });
            Play("Haven Bag", "dofus", (g, c) => g.DamageDofus(c.TargetDofus.Owner, c.TargetDofus.Row, Where(g, "Loot").Count(), "Haven Bag"));
            Play("Homing Arrow", "minion", (g, c) =>
            {
                g.DealDamage(c.Target, 1, "Homing Arrow");
                if (!c.Target.Dead) return;
                c.Keep = true;
                c.KeptBy = c.Target;
                c.KeepDearer = c.Card == null ? 1 : c.Card.CostDelta + 1;
            });
            Play("Jabs", "minion", (g, c) => g.Buff(c.Target, attack: 2));
            Card("Kralamore", d => d.OnAnyDeath = (g, me, dead, s) => { if (dead.Owner == me.Owner) g.HealMany(g.Minions.Where(m => m.Owner == me.Owner && m != me), 2); });
            Card("Kwismas Queen", d => d.OnPlay = (g, c) =>
            {
                for (int i = 0; i < 4; i++)
                {
                    // four and three gifts were recorded: a try on a cell that is taken is lost
                    if (g.LoadedCells?.Count == 0) break;
                    var at = g.LoadedCells?.Dequeue() ?? new Cell(g.Rng.Randint(2, 7), g.Rng.Randrange(Game.ROWS));
                    if (!g.Objects.Has(at)) g.PlaceObject(at, "Kwismas Gift", c.Player);
                }
            });
            Card("Lagertha", d => d.OnEndOfTurn = (g, me) => { if (Mine(g, me.Owner).Any(Hurt)) g.Buff(me, 1, 1); });
            Card("Lethal Trap", d => { d.Hint.NeedsRoom = true; d.OnPlay = (g, c) => g.Make(1 - c.Player, "Activated Lethal Trap"); });
            foreach (var (name, hits) in new[] { ("Little Ogrest#2", 3), ("Little Ogrest#1", 2), ("Little Ogrest#3", 4) })
                Card(name, d => d.OnAfterWalk = (g, me) => g.DealDamageMany(Beside(g, me).Where(m => m.Owner != me.Owner), hits, me));
            Card("Martingale", d => d.OnPlay = (g, c) => Shuffle(g, c.Player, 0));
            Play("Nidas's Hand", "minion", (g, c) => { var at = c.Target.Cell; g.Transmute(c.Target, () => g.PlaceObject(at, "Loot", c.Player), "Nidas's Hand"); });
            Card("Noximilian the Clockmaker", d => d.OnDeath = (g, me, s) => g.GainReserve(me.Owner, 2));
            Card("Offended Oracle", d => d.OnPlay = (g, c) => { foreach (var m in Mine(g, c.Player).Where(Hurt)) g.Buff(m, m.Def.God == "Sacrieur" ? 1 : 0, 1); });
            Card("Otomai#3", d =>
            {
                d.OnPlay = Rally();
                d.OnDeath = (g, me, s) => { foreach (var m in g.Minions.ToList()) if (m.Alive) g.Transform(m, RandomMinion(g, 5), source: me); };
            });
            Card("Raging Drheller", d => d.OnDraw = (g, me, p) => { if (p == me.Owner) g.Buff(me, 1); });
            Card("Rider Bwork", d => d.OnKill = (g, me, v) => g.ChangeRow(me));
            Card("Scaraboss", d => { d.OnPlay = (g, c) => g.AddArmor(c.Minion, 4); d.Aura = Leader("scara", 1); });
            Card("Shosanne", d => { d.OnPlay = Rally(); d.OnRallied = (g, me, o) => g.Buff(me, 1); });
            Card("Sigrun", d => d.OnCardPlayed = (g, me, c) => { if (c.Player != me.Owner && c.Def.Rarity == "krosmic") g.TakeFromDeck(me.Owner, x => x.Rarity == "krosmic"); });
            Card("Spear Shark", d => d.OnAnyDamage = (g, me, m, n, s) => g.Buff(me, 1));
            Card("Bomb", d =>                                    // recorded: any cell of the own half without a minion; a prism there goes
            {
                d.TargetsFrom = (g, p) => (from c in g.HalfCols(p) from r in Enumerable.Range(0, Game.ROWS) where g.MinionAt(c, r) == null select Target.At(c, r)).ToList();
                d.Puts = true;
                d.OnPlay = (g, c) => { if (!c.TargetCell.IsNone) g.PlaceObject(c.TargetCell, "Bomb", c.Player); };
            });
            Card("Spectral Arachnee", d => d.OnDamage = (g, me, n, s) => { if (me.Alive && me.Life == 1) g.ReturnToHand(me); });
            Card("Stubbyob Bruiser", d => d.OnPlay = (g, c) => { if (g.FirstEnemyAhead(c.Minion).Minion != null) g.GiveKeyword(c.Minion, "shield"); });
            Card("Stubbyob Hammerer", d => d.OnAttack = (g, me, aim) =>
            {
                int col = me.Col + Game.Direction(me.Owner);
                g.DealDamageMany(Foes(g, me.Owner).Where(m => m.Col == col && Math.Abs(m.Row - me.Row) == 1), g.AttackOf(me), me);
            });
            Card("Stubbyob Slinger", d => { d.Range = 2; d.OnPlay = (g, c) => { foreach (var m in Others(g, c.Minion)) if (m.Row == c.Minion.Row) g.Silence(m); }; });
            Play("Tears of Blood", "ally", (g, c) => { g.GiveKeyword(c.Target, "shield"); g.Charge(c.Target, 1); });
            Card("Tex Alyckn", d => d.SelfAura = (g, me) => Hurt(me) ? new Bonus { Attack = 2 } : null);
            Card("Trank", d => d.OnAnyDamage = (g, me, m, n, s) =>
            {
                if (s.Is(me) && m.Alive && Mine(g, me.Owner, "vigilante", me).Any()) g.Destroy(m, me);
            });
            Play("Trool", "minion", (g, c) => g.Push(c.Target, 3));
            Card("Wagnar", d => d.OnPlay = (g, c) => { foreach (var x in g.Players[c.Player].Deck.Concat(g.Players[c.Player].Hand)) if (!x.Def.IsMinion) x.CostDelta--; });
            Card("Welsh", d => d.OnAnyEnter = (g, me, o, how) => { if (o.Owner != me.Owner && how != "transform") g.Buff(me, 1, 1); });
            Card("Wobot 01", d => d.Aura = Leader("wabbit", 1));

            // not in any recorded match: written from the card alone

            // other levels
            Card("Goultard#2", d => d.OnDeath = (g, me, s) => g.Summon(me.Owner, "Dark Vlad", me.Cell));
            foreach (var name in new[] { "Katar#2", "Katar#3" }) Card(name, d => d.OnStartOfTurn = (g, me) => Attract(g, me));
            Card("Otomai#2", d => { d.OnPlay = Rally(); d.OnDamage = (g, me, n, s) => { if (me.Alive) g.Transform(me, RandomMinion(g, 6)); }; });
            Card("Otomai#1", d => { d.OnPlay = Rally(); d.OnDamage = (g, me, n, s) => { if (me.Alive) g.Transform(me, RandomMinion(g, 4)); }; });
            Card("Joris#1", d => d.Aura = (g, me, o) => o != me && o.Owner == me.Owner ? new Bonus { Keywords = new[] { "untargetable" } } : null);
            Card("Grougaloragran#2", d => d.OnDamage = (g, me, n, s) => { if (me.Alive && me.Life <= 2) g.ReturnToHand(me); });
            Card("Grougaloragran#1", d => d.OnStartOfTurn = (g, me) => { for (int r = 0; r < Game.ROWS; r++) g.HealDofus(me.Owner, r, 1); });

            // spells
            Play("Hook", "enemy", (g, c) => g.DealDamage(c.Target, 3, "Hook"));
            Play("Goodbye", "minion", (g, c) => g.Destroy(c.Target, "Goodbye"));
            Play("Ambush", "ally", (g, c) => g.MoveTo(c.Target, SecondCell(g, c.Player, g.HalfCols(c.Player))));
            Play("Army of Shadows", null, (g, c) => { foreach (var _ in g.Players[c.Player].Discard.ToList()) if (Retrieve(g, c.Player, Sram) == null) break; });
            Card("Backlash", d =>
            {
                d.Target = "enemy_dofus";
                d.DynamicCost = (g, p, n) => n - 2 * Where(g, "Glyph", p).Count();
                d.OnPlay = (g, c) =>                        // recorded: the Dofus first, then the Glyphs from the far one back
                {
                    g.DestroyDofus(c.TargetDofus.Owner, c.TargetDofus.Row, "Backlash");
                    foreach (var x in Where(g, "Glyph", c.Player).OrderBy(x => -(x.Col * 8 + x.Row) * Game.Direction(c.Player)).ToList()) { g.Told(); g.Objects.Remove(x); }
                };
            });
            Play("Timekeeper", "enemy_dofus", (g, c) => g.DestroyDofus(c.TargetDofus.Owner, c.TargetDofus.Row, "Timekeeper"));
            Play("Blanquette", "minion", (g, c) => g.Heal(c.Target, 99));
            Play("Healing Potion", "minion", (g, c) => g.Heal(c.Target, 5));
            Play("Healing Word", "minion", (g, c) => g.Heal(c.Target, 6));
            Card("Fortifying Word", d =>                 // a minion or a Dofus
            {
                d.TargetsFrom = (g, p) => Enumerable.Range(0, Game.ROWS).Where(r => !g.Dofus[p][r].Destroyed).Select(r => Target.Dofus(p, r)).Concat(g.Minions.Select(m => (Target)m)).ToList();
                d.OnPlay = (g, c) => { if (c.Target != null) g.Heal(c.Target, 2); else if (!c.TargetDofus.IsNone) g.HealDofus(c.TargetDofus.Owner, c.TargetDofus.Row, 2); };
            });
            Play("Bled Dry", null, (g, c) => { foreach (var m in g.Minions.ToList()) if (m.Life > 1) g.SetLife(m, 1); });
            Play("Blood Bath", "minion", (g, c) => { int n = g.Minions.Count(Hurt); if (n == 0) return; g.DealDamage(c.Target, n, "Blood Bath"); g.Charge(c.Target, n); });
            Play("Blood Punch", "minion", (g, c) => g.Buff(c.Target, attack: c.Target.Life));
            Play("Bloody Mistake", null, (g, c) => { for (int p = 0; p < 2; p++) for (int r = 0; r < Game.ROWS; r++) g.RevealDofus(p, r); });
            Play("Unmasked", "enemy_dofus", (g, c) => g.RevealDofus(c.TargetDofus.Owner, c.TargetDofus.Row));
            Play("Bribery", null, (g, c) => { foreach (var x in Where(g, "Loot", c.Player)) if (!g.Grid.Has(x)) g.Transmute(x, () => g.Summon(c.Player, "Armored Young Drheller", x)); });
            Play("Camouflage", "minion", (g, c) => g.GiveKeyword(c.Target, "irremovable"));
            Play("Phase Difference", "minion", (g, c) => g.GiveKeyword(c.Target, "untargetable"));
            Play("Clock", null, (g, c) => Retrieve(g, c.Player, x => x.Name == "Sinistro"));
            Card("Con", d =>
            {
                d.Target = "enemy_dofus";
                d.OnPlay = (g, c) =>
                {
                    var mine = Enumerable.Range(0, Game.ROWS).Where(r => !g.Dofus[c.Player][r].Destroyed).ToList();
                    // the player gives up a fake one while there is one
                    g.DestroyDofus(c.Player, mine.OrderBy(r => g.Dofus[c.Player][r].Real).ThenBy(r => g.Dofus[c.Player][r].Life).First(), "Con");
                    if (g.Winner == null) g.DestroyDofus(c.TargetDofus.Owner, c.TargetDofus.Row, "Con");
                };
            });
            Play("Coneys", null, (g, c) => { g.SummonAll(c.Player, "Coney", Enumerable.Range(0, Game.ROWS).Select(r => new Cell(Game.SummonCol(c.Player), r)).Where(x => !g.Grid.Has(x)).ToList()); });
            Play("Destroy Them All", null, (g, c) => { foreach (var m in Mine(g, c.Player)) g.GiveKeyword(m, "first_strike"); });
            Play("Iop Head", null, (g, c) => { foreach (var m in Mine(g, c.Player)) g.GiveKeyword(m, "first_strike"); });
            Play("Discovery", null, (g, c) => g.RespawnPrisms(c.Player));
            Play("Elite Archer", "minion", (g, c) => { g.Buff(c.Target, range: -1); g.Told(); g.Buff(c.Target, attack: 2); });   // told in this order
            Play("Even Trade", "minion", (g, c) =>
            {
                var o = g.SecondMinion(c, g.Minions.Where(m => m != c.Target).OrderByDescending(m => m.Armor * (m.Owner == c.Target.Owner ? 0 : 1)).ToList(), "Even Trade");
                if (o != null) (o.Armor, c.Target.Armor) = (c.Target.Armor, o.Armor);
            });
            Play("Execution", "row", (g, c) => { foreach (var m in g.RowMinions(c.TargetRow)) g.Destroy(m, "Execution"); });
            Play("Explosive Trap", null, (g, c) => g.Make(1 - c.Player, "Activated Explosive Trap"));
            set.Cards[set.Cards.Count - 1].Hint.NeedsRoom = true;
            Play("Unsettling Trap", null, (g, c) => g.Make(1 - c.Player, "Activated Unsettling Trap"));
            set.Cards[set.Cards.Count - 1].Hint.NeedsRoom = true;
            Play("Activated Explosive Trap", null, (g, c) => g.DealDamageMany(Mine(g, c.Player), 3, "Activated Explosive Trap"));
            Trap(set.Cards[set.Cards.Count - 1], 1);
            Play("Activated Unsettling Trap", null, (g, c) => g.Draw(c.Player, 2));
            Trap(set.Cards[set.Cards.Count - 1], 1);
            Play("Fear", null, (g, c) => PushAll(g, Foes(g, c.Player), 4));
            Play("Retreat Arrow", "enemy", (g, c) => g.Push(c.Target, 5));
            Play("Flurry", "minion", (g, c) => g.Charge(c.Target, 2));
            Play("Swiftness Potion", "minion", (g, c) => g.Charge(c.Target, 3));
            Play("Funeral", null, (g, c) =>
            {
                var pl = g.Players[c.Player];
                for (int i = 0; i < 3; i++) if (g.FindInDeck(c.Player, Sram) is Card s) { pl.Deck.Remove(s); g.ToPile(c.Player, s.Name); }
            });
            Play("Grave Reaper", null, (g, c) => { var from = g.Players[1 - c.Player].Discard; g.Players[c.Player].Discard.AddRange(from); from.Clear(); });
            Play("Harassment", null, (g, c) => { for (int r = 0; r < Game.ROWS && g.Winner == null; r++) if (!g.Dofus[1 - c.Player][r].Destroyed) g.DamageDofus(1 - c.Player, r, 1, "Harassment"); });
            Play("Natural Attack", null, (g, c) => { foreach (var m in Mine(g, c.Player)) if (m.Armor > 0 && g.Winner == null) g.DamageDofus(1 - c.Player, m.Row, 1, "Natural Attack"); });
            Card("Hollowed", d => { d.TargetsFrom = Columns; d.OnPlay = (g, c) => g.DealDamageMany(Foes(g, c.Player).Where(m => m.Col == c.TargetCell.Col), 2, "Hollowed"); });
            Card("Truce", d => { d.TargetsFrom = Columns; d.OnPlay = (g, c) => { foreach (var m in g.Minions.Where(m => m.Col == c.TargetCell.Col).ToList()) g.ReturnToHand(m, source: "Truce"); }; });
            Play("Iop's Strength", "minion", (g, c) => g.Buff(c.Target, attack: 3));
            Play("It's Mine!", null, (g, c) => { foreach (var m in g.Minions.ToList()) g.ReturnToHand(m, c.Player, "It's Mine!"); });
            Play("Last Resort", "minion", (g, c) => { c.Target.Range = 1; c.Target.Counters["no_range"] = 1; g.SetAttack(c.Target, c.Target.Attack * 2); });
            Play("Mental Control", "enemy", (g, c) => g.Seduce(c.Target, c.Player));
            Play("Seduction", "enemy", (g, c) => g.Seduce(c.Target, c.Player));
            Play("My Anger Is Limitless", null, (g, c) => g.DealDamageMany(Foes(g, c.Player), 3, "My Anger Is Limitless"));
            Play("Purge", null, (g, c) => g.DealDamageMany(Foes(g, c.Player), 1, "Purge"));
            Play("Are We There Yet?", null, (g, c) => { PushAll(g, Foes(g, c.Player), 7); g.DealDamageMany(Foes(g, c.Player), 1, "Are We There Yet?"); });
            Play("Now, I'm Winning", null, (g, c) => { foreach (var m in Mine(g, c.Player)) g.Buff(m, 1); ChargeAll(g, c.Player, Mine(g, c.Player), 2); });
            Play("Power", null, (g, c) => { var half = g.HalfCols(c.Player); foreach (var m in Mine(g, c.Player)) if (half.Contains(m.Col)) g.Buff(m, 1); });
            Play("Prime of Life", "minion", (g, c) => { int n = Mine(g, c.Player).Count(m => m.Def.God == "Enutrof"); g.Buff(c.Target, n, n); });
            Play("Punishment", "ally_dofus", (g, c) =>
            {
                var on = SecondDofus(g, 1 - c.Player);
                g.DestroyDofus(c.TargetDofus.Owner, c.TargetDofus.Row, "Punishment");
                if (g.Winner == null && on >= 0) using (g.AnsweringDofus(c.TargetDofus.Owner, c.TargetDofus.Row)) g.DamageDofus(1 - c.Player, on, 3, "Punishment");
            });
            Play("Rebate", null, (g, c) => g.Afterwards(() =>       // once it lies in the discard pile (recorded)
            {
                var pl = g.Players[c.Player];
                var srams = pl.Hand.Where(x => x.Def.God == "Sram").ToList();
                foreach (var x in srams) { pl.Hand.Remove(x); pl.Deck.Add(x); }
                int me = pl.Discard.LastIndexOf("Rebate");              // it goes back too (recorded), and counts
                if (me >= 0) { pl.Discard.RemoveAt(me); pl.Deck.Add(g.NewCard("Rebate")); }
                g.Reshuffle(c.Player);
                g.Draw(c.Player, srams.Count + 1);
            }));
            Play("Sacrifice", "ally", (g, c) =>
            {
                int n = g.AttackOf(c.Target);
                var on = g.SecondMinion(c, Foes(g, c.Player).Where(m => !g.HasKw(m, "untargetable")).OrderBy(m => Math.Abs(n - g.Toughness(m))).ToList(), "Sacrifice");
                if (on != null) g.DealDamage(on, n, "Sacrifice");          // recorded twice: the hit and its death come first
                if (c.Target.OnBoard) g.Destroy(c.Target, "Sacrifice");
            });
            Card("Sanction", d =>
            {
                d.Target = "enemy_dofus"; d.PileCost = d.Banishes = 10;
                d.OnPlay = (g, c) => { var x = g.Dofus[c.TargetDofus.Owner][c.TargetDofus.Row]; x.Life = Math.Min(x.Life, 1); };
            });
            Card("Soul Switch", d =>
            {
                d.TargetsFrom = (g, p) => Target.List(g.SummonCells(p)); d.PileCost = d.Banishes = 2;
                d.OnPlay = (g, c) => { g.Summon(c.Player, RandomMinion(g, 6), c.TargetCell, appearance: false); };       // recorded: a Deserboss that hurt nobody
            });
            Play("Sanguine Armor", "minion", (g, c) => g.AddArmor(c.Target, 4));
            Play("Silencing Word", null, (g, c) => g.SilenceAll(g.Minions, true));
            Play("So What Next?", null, (g, c) => { foreach (var m in Foes(g, c.Player)) g.Silence(m); });
            Play("Slowdown", null, (g, c) => Dearer(g, 1 - c.Player, 2, _ => true));
            Play("Only Rushu Rush", null, (g, c) => Dearer(g, 1 - c.Player, 4, x => x.Cost <= 5));
            Play("Sram Ritual", null, (g, c) => { g.Mill(c.Player, 3); g.Mill(1 - c.Player, 3); });
            Play("Start Over", null, (g, c) => { for (int p = 0; p < 2; p++) { foreach (var x in g.Players[p].Hand.ToList()) g.Discard(p, x); g.Draw(p, 4); } });
            Play("Subversion", "ally", (g, c) =>
            {
                var free = g.FreeCells().Where(x => x.Col == c.Target.Col).ToList();
                if (free.Count == 0) return;
                var to = free.Contains(g.Pointed) ? g.Pointed : g.Rng.Choice(free);
                g.SecondPlace(to);
                g.MoveTo(c.Target, to);
            });
            Play("Tattooed Blood", null, (g, c) => g.Draw(c.Player, Mine(g, c.Player).Count(Hurt)));
            Play("Teleglyph", "minion", (g, c) => { var at = Where(g, "Glyph", c.Player).Where(x => !g.Grid.Has(x)).ToList(); if (at.Count == 0) return; var to = at.Contains(g.Pointed) ? g.Pointed : at.OrderByDescending(x => x.Col * Game.Direction(c.Target.Owner)).First(); g.SecondPlace(to); g.MoveTo(c.Target, to); });
            Play("Time Waster", null, (g, c) => { foreach (var m in Foes(g, c.Player)) m.Counters["vulnerability"] = m.Counters.Int("vulnerability") + 1; });
            Play("To Me, My Cuties", null, (g, c) => { for (int i = 0; i < 5; i++) g.TakeFromDeck(c.Player, x => x.IsMinion && x.Cost <= 5); Recycle(g, c.Player); });
            Play("Let's Start Well", null, (g, c) => { for (int i = 0; i < 2; i++) Discount(g, g.TakeFromDeck(c.Player, x => !x.IsMinion), 1); Recycle(g, c.Player); });
            // laid on an empty cell of one's own half, for the first enemy who comes
            Lay("Weakening Trap", (g, m) => g.SetAttack(m, 1));
            Lay("Boomerang Trap", (g, m) => { g.DealDamage(m, 2, "Boomerang Trap"); if (g.Players[1 - m.Owner].Discard.Count >= 3) g.Give(1 - m.Owner, "Boomerang Trap"); });
            Lay("Tricky Trap", (g, m) => { if (g.Players[1 - m.Owner].Discard.Count >= 3) g.DealDamage(m, 3, "Tricky Trap"); });
            Lay("Lethal Trap@252", (g, m) => { if (g.Players[1 - m.Owner].Discard.Count >= 10) g.Destroy(m, "Lethal Trap"); });
            Play("Xelor's Sandglass", null, (g, c) => { var pl = g.Players[c.Player]; int n = pl.Reserve; pl.Reserve = 0; g.GainAp(c.Player, n); g.Told(); g.GainAp(c.Player, n); });       // recorded: twice the reserve, one after the other
            Play("Xelorium", null, (g, c) => { int n = g.Players[1 - c.Player].Reserve; g.Players[1 - c.Player].Reserve = 0; g.GainReserve(c.Player, n); });
            Play("Bluff", "ally_dofus", (g, c) =>
            {
                // without a second place: a real one trades with the healthiest fake one, a fake one with the weakest real one
                var d = g.Dofus[c.Player];
                int one = c.TargetDofus.Row, other = g.Pointed.IsNone ? -1 : g.Pointed.Row;
                if (other < 0 || other == one || d[other].Destroyed)
                    other = Enumerable.Range(0, Game.ROWS).Where(r => r != one && !d[r].Destroyed).OrderBy(r => d[r].Real == d[one].Real).ThenBy(r => d[one].Real ? -d[r].Life : d[r].Life).DefaultIfEmpty(-1).First();
                if (other < 0) return;
                g.SecondPlace(new Cell(Game.DofusCol(c.Player), other));
                g.SwapDofus(c.Player, one, other);
            });
            Play("Dolly Sacrifice", null, (g, c) =>
            {
                for (int r = 0; r < Game.ROWS && g.Winner == null; r++)
                {
                    var dolls = Mine(g, c.Player, "doll").Where(m => m.Row == r).ToList();
                    if (dolls.Count == 0) continue;
                    var foe = g.RowMinions(r).Where(m => m.Owner != c.Player).OrderBy(m => m.Col * Game.Direction(c.Player)).FirstOrDefault();
                    if (foe != null) g.DealDamage(foe, 2 * dolls.Count, "Dolly Sacrifice");
                    else if (!g.Dofus[1 - c.Player][r].Destroyed) g.DamageDofus(1 - c.Player, r, 2 * dolls.Count, "Dolly Sacrifice");
                    foreach (var m in dolls) g.Destroy(m, "Dolly Sacrifice");
                }
            });
            Card("Aggressive Glyph", d =>
            {
                d.TargetsFrom = (g, p) => g.FreeCells().Where(x => g.HalfCols(p).Contains(x.Col) && !g.Objects.Has(x)).Select(Target.At).ToList();
                d.OnPlay = (g, c) =>
                {
                    g.PlaceObject(c.TargetCell, "Glyph", c.Player);
                    foreach (var m in g.Minions.ToList())
                        if (Math.Abs(m.Col - c.TargetCell.Col) <= 1 && Math.Abs(m.Row - c.TargetCell.Row) <= 1) g.Buff(m, m.Armor);
                };
            });

            // minions
            Card("Aggressive Blibli", d => d.Aura = Leader("gligli", 0, 1));
            Card("Blimprat", d => d.Aura = Leader("rat", 1, 1));
            Card("Crobak Chief", d => d.Aura = Leader("corbac", 0, 1));
            Card("Gobball War Chief", d => d.Aura = Leader("gobbal", 1, 1));
            Card("Royal Tofu", d => d.Aura = Leader("tofu", 1, 1));
            Card("Royal Piwi", d => { d.Aura = Leader("piwi", 1); d.CostAura = (g, me, p, x, n) => p == me.Owner && x.Tags.Contains("piwi") ? n - 2 : n; });
            Card("Royal Strich", d => { d.Aura = Leader("truche", 1, 1); d.OnAnyEnter = ChangesRow; d.OnCardPlayed = ChangesRowLast; });
            Card("Trubout", d => { d.OnAnyEnter = ChangesRow; d.OnCardPlayed = ChangesRowLast; });
            Card("Impartial Hero", d => d.Aura = (g, me, o) => o != me ? new Bonus { Attack = 2 } : null);
            Card("White Gobbly", d =>
            {
                // recorded: once, with the first other minion of his player, whichever of them came last, and for good.
                // The card says Gobball, but it grew twice beside a Razetime only (and not when alone).
                void Join(Game g, Minion me)
                {
                    if (me.Counters.On("joined") || !Mine(g, me.Owner, null, me).Any()) return;
                    me.Counters["joined"] = 1;
                    g.Buff(me, 1);
                }
                d.Counts = true;
                d.OnPlay = (g, c) => Join(g, c.Minion);
                d.OnAllyEnter = (g, me, o, how) => { if (o != me) Join(g, me); };
            });
            Card("Feeled Rat", d => d.SelfAura = (g, me) => g.Allies(me.Owner).Any(m => m.Def.Name == "Uptown Rat") ? new Bonus { Attack = 1 } : null);
            Card("Black Snoofle", d => d.SelfAura = (g, me) => g.Minions.Any(m => g.HasTag(m, "chest")) ? new Bonus { Mp = 2, Keywords = new[] { "untargetable" } } : null);
            Card("Arachnee", d => d.SelfAura = (g, me) => Hurt(me) ? new Bonus { Mp = 1 } : null);
            Card("Grambo", d => d.SelfAura = (g, me) => Hurt(me) ? new Bonus { Attack = 1, Keywords = new[] { "first_strike" } } : null);
            Card("Felida", d => d.CostAura = (g, me, p, x, n) => p != me.Owner ? n : x.IsMinion ? n - 1 : n + 1);
            Card("Golden Mummy (Patek Tag)", d => d.CostAura = (g, me, p, x, n) => p == me.Owner ? n - 1 : n);
            Card("Mummy (Corum)", d => d.CostAura = (g, me, p, x, n) => p != me.Owner && x.IsMinion ? n + 1 : n);
            Card("Eternal Heroine", d => d.CostAura = (g, me, p, x, n) => p != me.Owner && x.IsMinion && g.Players[me.Owner].Reserve >= 5 ? n + 2 : n);
            Card("Oscar Kass", d => d.DynamicCost = (g, p, n) => n - 2 * g.Players[p].Discard.Count);
            Card("Raku Kapi", d => d.DynamicCost = (g, p, n) => n - Mine(g, p).Count(Hurt));

            Card("Blibli", d => d.OnPlay = Charges);
            Card("Moogrroon", d => d.OnPlay = (g, c) => g.Charge(c.Minion, 2));
            Card("Moogrr", d => d.OnPlay = (g, c) => { if (Mine(g, c.Player, "moogrr", c.Minion).Any()) g.Charge(c.Minion, 2); });
            Card("Boney Wabbit", d => d.OnPlay = (g, c) => { int n = 2 * g.CountTag(c.Player, "cawotte"); if (n > 0) g.Charge(c.Minion, n); });
            Card("Stubbyob Knight", d => d.OnPlay = (g, c) => { if (g.FirstEnemyAhead(c.Minion).Minion != null) g.Charge(c.Minion, 1); });
            Card("Royal Blibli", d => d.OnPlay = (g, c) => ChargeAll(g, c.Player, Mine(g, c.Player, "gligli", c.Minion), 2));
            Card("Celestial Moogrr", d => d.OnPlay = (g, c) =>
            {
                g.SummonAll(c.Player, "Moogrroon", new[] { -1, 1 }.Select(r => new Cell(c.Minion.Col, c.Minion.Row + r)));
                g.Charge(c.Minion, 2);
                ChargeAll(g, c.Player, Mine(g, c.Player).Where(m => m.Def.Name == "Moogrroon"), 2);
            });
            Card("Dominant Moogrr", d => d.OnAllyEnter = (g, me, o, how) => { if (o != me && g.HasTag(o, "moogrr")) { g.Buff(me, 1); g.Charge(me, 1); } });
            // recorded: after what the other Iop does on arrival (Djaycy Awooare makes her charge first)
            Card("Gzenah", d => { d.AnswersLast = true; d.OnAllyEnter = (g, me, o, how) => { if (o != me && o.Def.God == "Iop") g.Buff(me, 1, 1); }; });
            Card("Tofurby", d => { d.AnswersLast = true; d.OnAllyEnter = (g, me, o, how) => { if (o != me && how != "transform" && g.HasTag(o, "tofu")) g.AddArmor(me, 1); }; });
            Card("Shin Larva", d => d.OnAllyEnter = (g, me, o, how) => { if (o != me && g.HasTag(o, "larva")) { g.Buff(o, 1); g.Charge(o, g.MpOf(o)); } });
            Card("Ancestral Blibli", d => d.OnStartOfTurn = (g, me) => ChargeAll(g, me.Owner, Mine(g, me.Owner, null, me), 2));
            Card("Hairy Princess", d => d.OnKill = (g, me, v) => ChargeAll(g, me.Owner, Mine(g, me.Owner, null, me), 1));
            Card("Goultard#1", d => d.OnKill = (g, me, v) => { if (me.Alive) g.Charge(me, g.MpOf(me)); });
            Card("Tsu Tsu Tsar", d => d.OnKill = (g, me, v) => g.Buff(me, 2, 2));
            Card("Boowerewolf", d => d.OnKill = (g, me, v) => g.Heal(me, 2));
            Card("Alpha Boowolf", d => d.OnKill = (g, me, v) => { if (me.Alive) g.Transform(me, "Boowerewolf"); });
            Card("Miliboowolf", d => d.OnKill = (g, me, v) => { if (me.Alive) g.Transform(me, "Miliboowerewolf"); });
            Card("Miliboowerewolf", d => d.OnKill = (g, me, v) => { if (me.Alive) g.Transform(me, "Boowolf"); });
            Card("Sphincter Cell", d => d.OnKill = (g, me, v) => Retrieve(g, me.Owner, x => x.Tags.Contains("rat")));
            Card("Clustus, King of Bonta", d => d.OnKill = (g, me, v) => { for (int i = 0; i < 2; i++) g.TakeFromDeck(me.Owner, x => x.Tags.Contains("chest")); });

            Card("Ancestral Drheller", d => d.OnPlay = (g, c) => { g.Banish(1 - c.Player, 2, c.Player); g.Banish(c.Player, 2, c.Player); });
            Card("Ancient Heroine", d => d.OnPlay = (g, c) =>
            {
                for (int r = 0; r < Game.ROWS; r++) if (!g.Grid.Has(c.Minion.Col, r)) g.Summon(c.Player, "Armored Young Drheller", new Cell(c.Minion.Col, r));
            });
            Card("Armored Young Drheller", d => d.OnAnyDeath = (g, me, x, s) => { if (x.Owner == me.Owner && g.HasTag(x, "phorreur")) g.Buff(me, 1, 1); });
            Card("Arachnee Embroiderer", d => { d.Target = "ally"; d.TargetFilter = (g, p, m) => g.AttackOf(m) <= 2; d.OnPlay = (g, c) => { if (c.Target != null) g.ReturnToHand(c.Target, 1 - c.Player, c.Minion); }; });
            Card("Zaldior", d => { d.Target = "minion"; d.TargetFilter = (g, p, m) => g.AttackOf(m) <= 3; d.OnPlay = (g, c) => { if (c.Target != null) g.ReturnToHand(c.Target, c.Player, c.Minion); }; });
            Play("Baraklud", "minion", (g, c) => g.Heal(c.Target, 3));
            Play("Kralove", "minion", (g, c) => g.Heal(c.Target, 2));
            Play("Buffy Rynn", "ally_dofus", (g, c) => { if (!c.TargetDofus.IsNone) g.HealDofus(c.TargetDofus.Owner, c.TargetDofus.Row, 1); });
            Play("Dark Rose", "minion", (g, c) => g.GiveKeyword(c.Target, "irremovable"));
            Play("Orange Larva", "minion", (g, c) => c.Target.Armor = 0);
            Play("Skhul", "minion", (g, c) => g.Push(c.Target, 4));
            Card("Moskito", d => { d.Target = "ally"; d.TargetFilter = (g, p, m) => g.AttackOf(m) <= 3; d.OnPlay = (g, c) => { if (c.Target != null) g.Swap(c.Minion, c.Target); }; });
            Card("Mutant Tofu", d => { d.Target = "ally"; d.TargetFilter = (g, p, m) => g.HasTag(m, "tofu"); d.OnPlay = (g, c) => { if (c.Target == null) return; int a = g.AttackOf(c.Target), mp = g.MpOf(c.Target); g.Buff(c.Minion, a, 0, mp); g.Destroy(c.Target, c.Minion); }; });
            Card("Pampastuc", d => { d.Target = "ally"; d.TargetRequired = true; d.OnPlay = (g, c) => { if (c.Target != null) g.DealDamage(c.Target, 1, c.Minion); }; });
            Card("Wa Wabbit", d => { d.Target = "ally"; d.TargetFilter = (g, p, m) => g.HasTag(m, "wabbit"); d.OnPlay = (g, c) => { if (c.Target != null) g.Transform(c.Target, "Wobot 02", source: c.Minion); }; });
            Card("Chocolate Wabbit", d => { d.Target = "minion"; d.OnPlay = (g, c) => { if (c.Target != null) g.TakeFromDeck(c.Player, x => x.Name == c.Target.Card); }; });
            Card("Bernadetta Racci", d => d.OnPlay = (g, c) => { foreach (var x in Where(g, "Loot")) g.TakeFromAfar(c.Minion, x, () => XelorFecaEnutrof.CollectLoot(g, c.Player, x), () => g.Buff(c.Minion, 1)); });
            Card("Black Zordfish", d => d.OnPlay = (g, c) => g.TransformMany(g.Minions.Where(m => m != c.Minion && g.HasTag(m, "pichon")), "Bernardo dia Reya", source: c.Minion));
            Card("Boowolfine", d => d.OnPlay = (g, c) => g.TakeFromDeck(c.Player, x => x.Tags.Contains("mulou")));
            Card("Many of Brakmar", d => d.OnPlay = (g, c) => g.TakeFromDeck(c.Player, x => x.God == "Xelor" && x.Cost == 4));
            Card("Celestial Tofu", d => d.OnPlay = (g, c) => 
            {
                // the others go straight from the deck to the discard pile (recorded)
                for (int i = 0; i < 3 && g.Players[c.Player].Deck.Count > 0; i++)
                {
                    if (g.Players[c.Player].Deck[g.Players[c.Player].Deck.Count - 1].Def.Tags.Contains("tofu")) g.Draw(c.Player);
                    else g.Mill(c.Player, 1);
                    g.Told();
                }
            });
            Card("Chafer Halberdier", d => { d.TargetsFrom = (g, p) => At(g, p, "Pile of Bones"); d.OnPlay = (g, c) => { if (Take(g, c, "Pile of Bones")) foreach (var m in Mine(g, c.Player, "chafer", c.Minion)) g.Buff(m, 1, 1); }; });
            Card("Elite Chafer", d => { d.TargetsFrom = (g, p) => At(g, p, "Pile of Bones"); d.OnPlay = (g, c) => { if (Take(g, c, "Pile of Bones")) g.Buff(c.Minion, 1, 1, 1); }; });
            Card("Reaper Chafer", d => d.Cells = (g, p) => g.SummonCells(p).Concat(Where(g, "Pile of Bones", p)).Distinct().ToList());
            Card("Wild Sunflower", d => { d.TargetsFrom = (g, p) => At(g, o => things.Contains(o.Name)); d.OnPlay = (g, c) => { if (!c.TargetCell.IsNone) g.Objects.Remove(c.TargetCell); }; });
            Card("Chaotica", d => d.OnPlay = (g, c) => { foreach (var x in g.Objects.Items()) if (things.Contains(x.Value.Name)) g.PlaceObject(x.Cell, "Bomb", c.Player); });
            Card("Dominant Gobball", d => d.OnPlay = (g, c) => { g.Told(); foreach (var m in Mine(g, c.Player, "gobbal", c.Minion)) g.AddArmor(m, 1); });
            Card("Gobbette", d => d.OnPlay = (g, c) => { foreach (var m in Mine(g, c.Player, "gobbal", c.Minion)) g.Heal(m, 2); });
            Card("King of the Gobballs", d => d.OnPlay = (g, c) => { int n = Mine(g, c.Player, "gobbal", c.Minion).Count(); g.Buff(c.Minion, n, n); });
            Card("Elder Rider", d => d.OnPlay = (g, c) => { int n = Mine(g, c.Player, "phorreur", c.Minion).Count(); g.Buff(c.Minion, n, n); });
            Card("Treechorn", d => d.OnPlay = (g, c) => g.Buff(c.Minion, Mine(g, c.Player, "arakne", c.Minion).Count()));
            Card("Hammer Shark", d => d.OnPlay = (g, c) => g.Buff(c.Minion, 2 * g.Minions.Count(Hurt)));
            Card("Eleanor", d => d.OnPlay = (g, c) => { if (g.FirstEnemyAhead(c.Minion).Minion is Minion m) g.Buff(c.Minion, mp: g.MpOf(m)); });
            Card("Ghoul Dorak", d => d.OnPlay = (g, c) => 
            {
                var pile = g.Players[c.Player].Discard;
                for (int i = pile.Count - 1; i >= 0; i--)
                    if (g.Def(pile[i]).Tags.Contains("ghoul")) using (g.BanishAt(c.Player, i)) g.Buff(c.Minion, 1, 1);
            });
            Card("Gary Boole", d => d.OnPlay = (g, c) => g.SummonAll(c.Player, "Mummy", new[] { -1, 1 }.Select(r => new Cell(c.Minion.Col, c.Minion.Row + r))));
            Card("Gwandpa Wabbit", d => { d.Puts = true; d.TargetsFrom = (g, p) => Target.List(g.SummonCells(p, true)); d.OnPlay = (g, c) => g.Summon(c.Player, "Cawwot", !c.TargetCell.IsNone && !g.Grid.Has(c.TargetCell) ? c.TargetCell : g.RandomSummonCell(c.Player, true)); });
            Card("Greedoblop", d => d.OnPlay = (g, c) => { if (Ahead(g, c.Minion) is Minion m && g.AttackOf(m) <= 2) g.Destroy(m, c.Minion); });
            Card("Katar#1", d => d.OnPlay = (g, c) =>
            {
                Attract(g, c.Minion);
                g.Charge(c.Minion, g.MpOf(c.Minion));
            });
            Card("Meticulous Synchronizer", d => d.OnPlay = (g, c) =>
            {
                if (g.Players[c.Player].Reserve <= 0) return;
                g.GainReserve(c.Player, -1);
                using (g.Following(true))
                    foreach (var m in Mine(g, c.Player, null, c.Minion).ToList())
                        if (m.Def.God == "Xelor") { g.AddArmor(m, 1); using (g.Following(true)) { g.Buff(m, 1); using (g.Following(true)) { } } }
            });
            Card("Moon", d => d.OnPlay = (g, c) => { foreach (var m in Others(g, c.Minion)) g.SetAttack(m, g.AttackOf(c.Minion)); });
            Card("Ogivol Scalarcin", d => d.PileCost = d.Banishes = 3);
            Card("Razetime", d => d.OnPlay = (g, c) => { foreach (var m in g.Minions.ToList()) if (g.HasKw(m, "untargetable")) g.Destroy(m, c.Minion); });
            Card("Rokoko", d => { d.TargetsFrom = Columns; d.OnPlay = (g, c) => { foreach (var m in g.Minions.ToList()) if (m.Col == c.TargetCell.Col && g.AttackOf(m) >= 2) g.Buff(m, -1); }; });
            Card("Saguaro", d => d.OnPlay = (g, c) => g.DealDamage(c.Minion, 2, c.Minion));
            Card("Scarabrute", d => d.OnPlay = (g, c) => g.AddArmor(c.Minion, 2));
            Card("Scaramel", d => d.OnPlay = (g, c) => g.AddArmor(c.Minion, 2 * Mine(g, c.Player, "scara", c.Minion).Count()));
            Card("Scarador", d => d.OnPlay = (g, c) => { foreach (var m in Mine(g, c.Player, "scara", c.Minion)) g.AddArmor(m, 3); });
            Card("Stubbyob Protector", d =>
            {
                Bodyguard(d);
                var guard = d.OnPlay;
                d.OnPlay = (g, c) => { guard(g, c); g.Told(); g.AddArmor(c.Minion, 2 * Mine(g, c.Player, null, c.Minion).Count()); };
            });
            Card("Tiwabbit Wosungwee", d => d.OnPlay = (g, c) => { if (g.CountTag(c.Player, "cawotte") > 0) g.Buff(c.Minion, 1, 1); });
            Card("Wo Wabbit", d => d.OnPlay = (g, c) => { int n = g.CountTag(c.Player, "cawotte"); foreach (var m in Mine(g, c.Player, "wabbit", c.Minion)) g.Buff(m, n, n); });
            Card("Tombstone", d => d.OnPlay = (g, c) => g.Mill(c.Player, 3));
            Card("Drhellerstein", d => d.OnPlay = (g, c) => Discount(g, Retrieve(g, 1 - c.Player, _ => true), -3));

            Card("Baron Sramedi", d => { d.Rests = true; d.OnDeath = (g, me, s) => { if (g.Players[me.Owner].Discard.Count >= 10) Retrieve(g, me.Owner, x => x.Name == me.Card); }; });
            Card("Croboar", d => d.OnDeath = (g, me, s) => g.DealDamageMany(Beside(g, me), 1, me));
            Card("Infernal Wabbit", d => d.OnDeath = (g, me, s) => g.DealDamageMany(g.Minions, 1, me));
            Card("Explosive Tofu", d => d.OnDeath = (g, me, s) => g.DealDamageMany(Foes(g, me.Owner), g.CountTag(me.Owner, "tofu"), me));
            Card("Dwarfants", d => d.OnDeath = (g, me, s) => { if (s.Minion != null && s.Minion.Alive) g.ChangeRow(s.Minion); });
            Card("Male Gobball", d => d.OnDeath = (g, me, s) => g.RespawnPrisms(me.Owner, new[] { me.Row }));
            Card("Pig", d => d.OnDeath = (g, me, s) => { foreach (var m in Mine(g, me.Owner)) g.Heal(m, 1); });
            Card("Pumpkin Gobball", d => d.OnDeath = (g, me, s) => { if (s.Minion != null && s.Minion.Alive) g.Transform(s.Minion, "Pumpkin Gobball", source: me); });
            Card("Safe", d => { d.Resistance = 1; d.OnDeath = (g, me, s) => g.PlaceObject(new Cell(Game.SummonCol(me.Owner), me.Row), "Loot", me.Owner); });
            Card("Treechnid", d => d.OnDeath = (g, me, s) => SummonTwo(g, me, "Arachnee"));
            Card("Baddoboss", d => d.OnDeath = (g, me, s) =>
            {
                var bandits = new[] { "Badaclocom", "Badenalty", "Badgoat", "Badskin", "Barry" }.ToList();
                for (int i = 0; i < 3; i++) g.Make(me.Owner, bandits.TakeAt(g.Rng.Randrange(bandits.Count)));
            });

            Card("Felonious Monk", d => d.OnAnyDeath = (g, me, x, s) => { if (x.Owner == me.Owner) g.AddArmor(me, 1); });
            Card("Friar Tubs", d => d.OnAnyDeath = (g, me, x, s) => { if (x.Owner == me.Owner) g.Buff(me, 1); });
            // recorded: a mark on each other Gobball of yours, which goes from the board to the hand, Necro Drheller or not
            Card("Excarnus", d => d.Aura = (g, me, o) => o.Owner == me.Owner && g.HasTag(o, "gobbal") ? new Bonus { Keywords = new[] { "returns_on_death" } } : null);
            // "one of your Wabbits": itself too (recorded), as is Lokoko
            Card("GM Wabbit", d =>
            {
                d.OnAnyDeath = (g, me, x, s) => { if (x.Owner == me.Owner && g.HasTag(x, "wabbit")) g.Make(me.Owner, "Boney Wabbit"); };
                d.OnDeath = (g, me, s) => g.Make(me.Owner, "Boney Wabbit");
            });
            Card("Lokoko", d =>
            {
                d.OnAnyDeath = (g, me, x, s) => { if (x.Owner == me.Owner && g.HasTag(x, "kokoko")) g.TakeFromDeck(me.Owner, n => n.Tags.Contains("kokoko")); };
                d.OnDeath = (g, me, s) => { if (g.HasTag(me, "kokoko")) g.TakeFromDeck(me.Owner, n => n.Tags.Contains("kokoko")); };
            });

            Card("Mandhal", d => d.OnDamage = (g, me, n, s) => { if (me.Alive) g.Buff(me, 3); });
            Card("Ghoul Ash", d => d.OnDamage = (g, me, n, s) => { if (me.Alive) g.Destroy(me); });
            Card("Moumoune", d => d.OnDamage = (g, me, n, s) => g.TransformEvenDead(me, "Drhellzerker@1199"));
            Card("Prespic", d => d.OnDamage = (g, me, n, s) => g.DealDamageMany(Beside(g, me), 1, me));
            Card("Polter", d => d.OnDamage = (g, me, n, s) => { if (s.Minion == null || !s.Minion.Alive) return; g.TurnInto(s.Minion, "Bush", me.Owner, me); });
            Card("Tsu Tsu Mikaze", d => d.OnDamage = (g, me, n, s) => { if (me.Alive) g.Make(me.Owner, "Tsu Tsu Mikaze"); });

            Card("Cactana", d => d.OnStartOfTurn = (g, me) => g.GainAp(me.Owner, -1));
            Card("Clawer Tonkino", d => d.OnStartOfTurn = (g, me) => g.DealDamage(me, g.FlipCoin(me.Owner, me) ? 1 : 2, me));
            Card("Kanniball Plant", d => d.OnStartOfTurn = (g, me) => { foreach (var m in Others(g, me)) if (g.AttackOf(m) <= 2) g.Destroy(m, me); });
            Card("Spring Gobball", d => d.OnStartOfTurn = (g, me) => g.AddArmor(me, 1));
            Card("Cawwot", d => d.OnEndOfTurn = (g, me) => { foreach (var m in Mine(g, me.Owner, "wabbit")) g.Heal(m, 1); });
            Card("Darkli Moon", d => d.OnEndOfTurn = (g, me) => { foreach (var m in Others(g, me)) g.SetAttack(m, m.Life); });
            Card("King Jellix", d => d.OnEndOfTurn = (g, me) =>
            {
                var pile = g.Players[me.Owner].Discard;
                var at = Enumerable.Range(0, pile.Count).Where(i => g.Def(pile[i]).Tags.Contains("jelly")).ToList();
                if (at.Count > 0) Discount(g, g.Give(me.Owner, pile.TakeAt(g.Rng.Choice(at))), 1);
            });
            Card("Lumino", d => d.OnEndOfTurn = (g, me) => { if (Mine(g, me.Owner, "vigilante", me).Any() && !g.Dofus[1 - me.Owner][me.Row].Destroyed) g.DamageDofus(1 - me.Owner, me.Row, 1, me); });
            Card("Coney", d => d.OnAfterWalk = (g, me) => { foreach (var m in Mine(g, me.Owner, null, me)) if (m.Row == me.Row) g.Heal(m, 1); });
            Card("Magischnek", d => d.OnCardPlayed = (g, me, c) => { if (c.Player != me.Owner && !c.Def.IsMinion) g.DealDamageMany(Foes(g, me.Owner), 1, me); });
            Card("Tamma Hok", d => d.OnCardAnnounced = (g, me, p, x) => { if (p == me.Owner && !x.IsMinion) g.Destroy(me); });
            Card("Martyred Hero", d => d.OnDofusDamage = (g, me, owner, row, n, s) => { if (owner == me.Owner && g.Dofus[owner][row].Destroyed) g.DealDamageMany(Foes(g, me.Owner), 3, me); });

            // written from the card alone: in no recorded match
            void Mark(string name, string keyword) => Card(name, d => d.Keywords.Add(keyword));
            Mark("Bloodsucker Tsu Tsu", "heals_hurt");
            Mark("White Larva", "prisms_off");
            Mark("Pruned Rat", "back_from_pile");             // Game.RatsReturn
            Mark("Necro Drheller", "banishes");
            Mark("Dogwood Soldier", "sharp_seeds");
            Mark("King of the Striches", "strich_king");
            Card("Arachnoplasm", d => d.OnAnyReturn = (g, me, back, p) => { foreach (var m in Mine(g, me.Owner, "arakne")) g.Buff(m, 1, 1); });
            Card("Badenalty", d => d.OnPrismGone = (g, me, side, by) => { if (by == me.Owner && side != by) g.DamageDofus(1 - by, me.Row, 1, me); });
            Card("Black Gobbly", d => d.StandingArmor = (g, me) => Mine(g, me.Owner, "gobbal", me).Any(m => m.Alive) ? 1 : 0);
            Card("Uptown Rat", d => d.StandingArmor = (g, me) => Mine(g, me.Owner).Any(m => m.Alive && m.Card == "Feeled Rat") ? 1 : 0);
            Card("Bram Beardamon", d => d.OnAfterWalk = (g, me) => g.Summon(me.Owner, "Dwarfants", new Cell(me.Col + Game.Direction(me.Owner), me.Row)));
            Card("Fleeflee", d =>
            {
                d.Target = "minion";
                d.OnPlay = (g, c) => { if (c.Target != null) c.Minion.Joined = new HashSet<string>(c.Target.Def.Tags.Concat(c.Target.Joined ?? Enumerable.Empty<string>())); };
            });
            Card("Ghoul Taka", d => d.OnPlay = (g, c) =>
            {
                var pl = g.Players[c.Player];
                var ghouls = pl.Hand.Where(x => x.Def.Tags.Contains("ghoul")).ToList();
                foreach (var x in ghouls) { pl.Hand.Remove(x); pl.Deck.Insert(0, x); }
                foreach (var _ in ghouls) g.TakeFromDeck(c.Player, x => x.Tags.Contains("ghoul"));
            });
            Card("Golden Mummy", d => d.OnEndOfTurn = (g, me) =>
            {
                int n = g.Players[me.Owner].Reserve;
                g.SetAttack(me, me.Def.Attack + n);
                g.AddArmor(me, n - me.Armor);
            });
            Play("AP Prism", null, (g, c) => g.GainAp(c.Player));
            Play("Attraction", null, (g, c) => g.AttractPrisms(c.Player));
            Play("Blood Tie", "ally", (g, c) => { int r = SecondDofus(g, c.Player); if (r >= 0) g.Dofus[c.Player][r].Counters["blood_tie"] = c.Target.Uid; });
            Play("Burying", "minion", (g, c) => g.GiveKeyword(c.Target, "buried"));
            Play("Eniraser", "minion", (g, c) => g.GiveKeyword(c.Target, "returns_on_death"));
            Play("Cottonsock", null, (g, c) => { foreach (var x in g.Players[c.Player].Hand) x.FreeOn = g.TurnId; });
            Play("Eternal Rest", null, (g, c) => g.PayWithPile(c.Player));
            Play("Rallying", "minion", (g, c) => g.Rally(c.Target));
            Card("Defusing", d =>
            {
                d.TargetsFrom = (g, p) => At(g, o => o.Name.Contains("Trap"));
                d.OnPlay = (g, c) => { if (!c.TargetCell.IsNone && g.Objects[c.TargetCell]?.Name.Contains("Trap") == true) g.Objects.Remove(c.TargetCell); };
            });
            Card("Movement", d =>
            {
                d.TargetsFrom = (g, p) => At(g, o => o.Name.Contains("Trap") && o.Owner == p);
                d.OnPlay = (g, c) =>
                {
                    var trap = c.TargetCell.IsNone ? null : g.Objects[c.TargetCell];
                    var free = g.FreeCells().Where(x => !g.Objects.Has(x)).ToList();
                    if (trap == null || free.Count == 0) return;
                    // the second place of the play; without one, in front of an enemy
                    var to = !g.Pointed.IsNone && !g.Grid.Has(g.Pointed) ? g.Pointed
                        : Foes(g, c.Player).Select(m => new Cell(m.Col + Game.Direction(m.Owner), m.Row)).Concat(new[] { g.Rng.Choice(free) }).First(free.Contains);
                    g.SecondPlace(to);
                    g.Objects.Remove(c.TargetCell);
                    g.PlaceObject(to, trap.Name, trap.Owner);
                };
            });

            foreach (var kind in new[] { "AP", "Curse", "Deck" })             // away from the summoning columns, after Attraction
                set.Objects[kind + " Prism"] = (g, o, m) => { g.Objects.Remove(m.Cell); g.PrismEffect(m, kind); g.PrismGone(o.Owner, m.Owner); return true; };
            set.Objects["Kwismas Gift"] = GiftEnter;
            set.Objects["Bomb"] = BombEnter;
            return set;
        }

        // ---- shared effects ------------------------------------------------------------------

        /// <summary>The Dofus of `owner` a spell's second target names; without one the weakest. -1: none left.</summary>
        static int SecondDofus(Game g, int owner)
        {
            int row = !g.Pointed.IsNone && !g.Dofus[owner][g.Pointed.Row].Destroyed ? g.Pointed.Row
                : Enumerable.Range(0, Game.ROWS).Where(r => !g.Dofus[owner][r].Destroyed).OrderBy(r => g.Dofus[owner][r].Life).DefaultIfEmpty(-1).First();
            if (row >= 0) g.SecondPlace(new Cell(Game.DofusCol(owner), row));
            return row;
        }

        static void Attract(Game g, Minion me)
        {
            var (foe, far) = g.FirstEnemyAhead(me);
            if (foe == null) return;
            // it stops at the first minion in between (recorded)
            int d = Game.Direction(me.Owner), col = foe.Col;
            while (col - d != me.Col && !g.Grid.Has(col - d, me.Row)) col -= d;
            if (col != foe.Col) g.MoveTo(foe, new Cell(col, me.Row));
        }

        static void Charges(Game g, PlayCtx c) => g.Charge(c.Minion, g.MpOf(c.Minion));

        /// <summary>King of the Striches: the Striches of his player keep their row and their side.</summary>
        public static bool HeldStrich(Game g, Minion me) => g.HasTag(me, "truche") && g.InPlay("strich_king", me.Owner);

        static void ChangesRow(Game g, Minion me, Minion o, string how) { if (o.Owner != me.Owner && how != "transform" && how != "play" && !HeldStrich(g, me)) g.ChangeRow(me); }
        /// <summary>For a minion that is played: after its APPEARANCE (recorded).</summary>
        static void ChangesRowLast(Game g, Minion me, PlayCtx c) { if (c.Player != me.Owner && c.Def.IsMinion && me.Alive && !HeldStrich(g, me)) g.ChangeRow(me); }

        static void PushAll(Game g, IEnumerable<Minion> minions, int n)
        {
            foreach (var m in minions.OrderBy(o => Math.Abs(o.Col - Game.DofusCol(o.Owner))).ToList()) g.Push(m, n);
        }

        static Cell SecondCell(Game g, int p, IReadOnlyList<int> cols)
        {
            var free = g.FreeCells().Where(c => cols.Contains(c.Col)).ToList();
            if (free.Count == 0) return default;
            var to = free.Contains(g.Pointed) ? g.Pointed : g.Rng.Choice(free);
            g.SecondPlace(to);
            return to;
        }

        /// <summary>The object that the card points at goes. True when it was there.</summary>
        static bool Lies(Game g, PlayCtx c, string name) => !c.TargetCell.IsNone && g.Objects[c.TargetCell] is GroundObject o && o.Name == name && o.Owner == c.Player;

        static bool Take(Game g, PlayCtx c, string name)
        {
            if (!Lies(g, c, name)) return false;
            g.Objects.Remove(c.TargetCell);
            return true;
        }

        static void Bones(Game g, int p, Cell cell)
        {
            if (cell.IsNone || g.Grid.Has(cell) || g.Objects[cell]?.Name != "Pile of Bones") return;
            g.Transmute(cell, () => g.Summon(p, "Decrepit Chafer", cell));
        }

        /// <summary>The cards of a hand cost more until the end of their player's next turn.</summary>
        static void Dearer(Game g, int p, int n, Func<CardDef, bool> which)
        {
            foreach (var c in g.Players[p].Hand)
                if (which(c.Def)) { c.CostDelta += n; c.DearerBy += n; }
        }

        /// <summary>A trap in the hand of its victim: unplayed when their turn ends, all their Dofus suffer together.</summary>
        static void Trap(CardDef d, int damage)
        {
            d.Turns = 1;
            d.OnTimeUp = (g, p, card) => g.Together(() =>
            {
                int n = damage + Mine(g, 1 - p).Count(m => m.Card == "Treacherous Heroine" && !m.Silenced);
                for (int r = Game.ROWS - 1; r >= 0; r--) if (!g.Dofus[p][r].Destroyed) g.DamageDofus(p, r, n, card.Name);
            });
        }

        static readonly string[] notes =
        {
            "Seen: the four gifts of a Kwismas Queen (positions random); a gift gives +1 AT, +1 AR, +1 MP or 1 damage, taken as equally likely (7 seen).",
            "Attraction: whether prisms slide the whole way, and what stops them, is a guess; so is that Necro Drheller banishes every card on its way to a discard pile, dead minions and played spells too.",
            "Bodyguard (Silas the Solitary, Bould Erdash): the ally is the second place of the play; its damage goes to the bodyguard.",
            "Cancane: the minion that dies of its hit goes to the hand of the player of Cancane.",
            "Craps, Grufon: throw 1 is the good side. Craps deals its damage point by point to random Dofus.",
            "A Lethal Trap in hand hits all five Dofus of its holder for 1 when their turn ends unplayed.",
            "Offended Oracle: read as +1 AR for injured allies, and +1 AT more for Sacriers.",
            "Where a card asks for a second choice that is not recorded (Con, Punishment, Bluff, Sacrifice, Even Trade), the code picks a sensible one.",
        };
    }
}
