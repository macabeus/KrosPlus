#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Cards
{
    static class SramSadidaEniripsaEcaflip
    {
        static readonly string[] NotFamily = { "cra", "curse", "ecaflip", "eniripsa", "enutrof", "example", "feca", "iop", "junk", "neutral", "sacrier", "sadida", "sram", "xelor" };

        static int Roll(Game game, int player, Source source) => game.RollDie(6, source);

        static bool Irremovable(Game game, Minion m, int player) => m.Owner != player && game.HasKw(m, "irremovable");

        // game.heal with a log line. Cheerful Peacemaker and Dargon react through the engine's on_any_heal hook, so
        // heals done by cards of other files count too.
        static int Heal(Game game, Minion m, int n)
        {
            if (m == null || !m.Alive || m.Life >= m.MaxLife || n <= 0) return 0;
            var healed = game.Heal(m, n);
            if (healed > 0)
            {
                if (game.Logging) game.Ev($"      <{m.Owner}> {m.Card} is healed by {healed} -> {m.Life} life");
            }
            return healed;
        }

        static void PeacemakerHeal(Game game, Minion me, Minion healed, int amount)
        {
            if (healed.Owner == me.Owner) game.DealDamageMany(game.Enemies(me.Owner), 1, me);
        }

        static void DargonHeal(Game game, Minion me, Minion healed, int amount)
        {
            if (healed.Owner != me.Owner) return;
            var d = Game.Direction(me.Owner);
            var c = me.Col + d;
            while (1 <= c && c <= 8)
            {
                var t = game.MinionAt(c, me.Row);
                if (t != null && t.Owner != me.Owner && game.AttackOf(t) >= 2)
                {
                    game.Buff(t, attack: -1);
                    if (game.Logging) game.Ev($"      <{t.Owner}> {t.Card} loses 1 AT (Dargon)");
                    break;
                }
                c += d;
            }
        }

        // `player` draws 1 card from the opponent's deck.
        static void CrossDraw(Game game, int player)
        {
            var deck = game.Players[1 - player].Deck;
            if (deck.Count > 0)
            {
                var c = deck.TakeAt(deck.Count - 1);
                if (game.Logging) game.Ev($"    <{player}> draws from the opponent's deck");
                game.Give(player, c.Name);
            }
        }

        static bool HasSeed(Game game, int player) => game.Objects.Values.Any(o => o.Name == "Seed" && o.Owner == player);

        static bool EnemyFilterAt2(Game game, int player, Minion m) => game.AttackOf(m) >= 2;

        static bool At2OrLess(Game game, int player, Minion m) => game.AttackOf(m) <= 2;

        static void Behind(Game game, Minion me, int amount, Source source)
        {
            if (!me.Alive || source.Minion == null || source.Minion.Owner == me.Owner) return;
            // the opponent may have died in that fight, and has then left already: she still lands behind its cell (m02
            // t5, m04 t7)
            if (!(source.Minion.OnBoard || source.Minion.Dead) || source.Minion.Row != me.Row || Math.Abs(source.Minion.Col - me.Col) != 1)
                return;
            var dest = new Cell(2 * source.Minion.Col - me.Col, me.Row);
            if (1 <= dest.Col && dest.Col <= 8 && !game.Grid.Has(dest))
            {
                if (game.Logging) game.Ev($"      <{me.Owner}> {me.Card} teleports behind {source.Minion.Card}");
                game.MoveTo(me, dest);
            }
        }

        static void DandyLion(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Buff(ctx.Target, attack: -1);
        }

        static void ChaferGobball(Game game, PlayCtx ctx) => game.TakeFromDeck(ctx.Player, d => d.Tags.Contains("chafer"));

        static void ChaferLancer(Game game, PlayCtx ctx) => game.Make(ctx.Player, "Pile of Bones");

        static void Parma(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner != me.Owner) game.Buff(me, attack: 1);
        }

        static void Strich(Game game, Minion me, PlayCtx ctx)
        {
            // once per enemy minion PLAYED from hand; a minion summoned by an effect does not move it (raw events m02
            // t7, m14 t3, m14 t5: Shesearch and its Black Bow Meow, one slide). The slide comes once the play has
            // resolved, after the minion's prism and APPEARANCE (m72 t3, m72 t5, m94 t8, m94 t10, measured by the
            // Iop/Cra/Sacrier work on Strichon)
            if (ctx.Player != me.Owner && ctx.Def.IsMinion && me.Alive && !Rest.HeldStrich(game, me)) game.ChangeRow(me);
        }

        static void Lela(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Buff(ctx.Target, attack: 1, armor: 1);
        }

        // Engine hook: one of my Dofus suffered damage, the enemy Dofus of the row takes as much.
        static void FlexDofusDamage(Game game, Minion me, int owner, int row, int amount, Source source)
        {
            if (owner == me.Owner && amount > 0 && !source.Is(me) && game.Winner == null)
                game.DamageDofus(1 - me.Owner, row, amount, me);
        }

        static void Felinor(Game game, PlayCtx ctx)
        {
            // "an Ecaflip Die OR a Loaded Die": a two-sided die, 1 = the first one (m04 t4 shows "dice: 1 (Felinor)" and
            // the opponent plays an Ecaflip Die on t5)
            var first = game.RollDie(2, "Felinor") == 1;
            game.Make(ctx.Player, first ? "Ecaflip Die" : "Loaded Die");
        }

        static void Magmog(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Transform(ctx.Target, "Black Gobball", source: ctx.Minion);
        }

        static void Barry(Game game, Minion me, int amount, Source source) => game.Draw(me.Owner, 1);

        static void Scarafly(Game game, Minion me, Source killer)
        {
            foreach (var o in game.Allies(me.Owner)) game.Buff(o, armor: 1);
        }

        static void Tripe(Game game, Minion me, Minion dead, Source killer)
        {
            // raw events m06 t3: "range max +1 (3 -> 4) (by Tripe Soldier)" when a minion of mine dies
            if (dead.Owner != me.Owner) me.Range++;
        }

        static List<Target> AmaliaDollCells(Game game, int player) => (from it in game.SummonCells(player) select Target.At(it.Col, it.Row)).ToList();

        static void AmaliaDoll(Game game, PlayCtx ctx)
        {
            // The player chooses the cell of the Doll in the summoning zone: the raw play events carry it (m06 t3:
            // Amalia 1,0, Doll 1,4; m23 t11: Amalia 8,0, Doll 8,4). Random when Amalia is herself summoned or the cell
            // is no longer free.
            var cell = ctx.TargetCell;
            if (cell.IsNone || game.MinionAt(cell) != null) cell = game.RandomSummonCell(ctx.Player);
            game.Summon(ctx.Player, "Inflatable Doll", cell);
        }

        static void MadollPlay(Game game, PlayCtx ctx)
        {
            // summoned by a card: that card's own "card played" event comes next and must not use it up
            ctx.Minion.Counters["discount"] = ctx.How == "summon" ? 2 : 1;
        }

        static int MadollCost(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player == me.Owner && me.Counters.On("discount")) return cost - 1;
            return cost;
        }

        static void MadollCard(Game game, Minion me, PlayCtx ctx)
        {
            if (ctx.Player == me.Owner && ctx.Minion != me && me.Counters.On("discount")) me.Counters.Add("discount", -1);
        }

        static void Amalia(Game game, PlayCtx ctx)
        {
            var cell = ctx.TargetCell;                                       // the player points at it, like the Doll's
            if (cell.IsNone || game.MinionAt(cell) != null) cell = game.RandomSummonCell(ctx.Player);
            game.Summon(ctx.Player, "Madoll", cell);
        }

        static void Yugo(Game game, Minion me, int amount, Source source)
        {
            game.TakeFromDeck(me.Owner, d => d.Tags.Contains("tofu_brotherhood"));
        }

        // +2 range while another allied member of the Brotherhood of the Tofu is in play (engine self_aura).
        static Bonus EvaSelf(Game game, Minion me)
        {
            foreach (var o in game.Minions)
            {
                if (o != me && o.Owner == me.Owner && game.HasTag(o, "tofu_brotherhood")) return new Bonus { Range = 2 };
            }
            return null;
        }

        static void TwoDamage(Game game, PlayCtx ctx)
        {
            Source src = ctx.Minion != null ? ctx.Minion : (Source)ctx.Def.Name;
            if (ctx.Target != null) game.DealDamage(ctx.Target, 2, src);
            else if (!ctx.TargetDofus.IsNone) game.DamageDofus(ctx.TargetDofus.Owner, ctx.TargetDofus.Row, 2, src);
        }

        static void ThreeDamage(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.DealDamage(ctx.Target, 3, ctx.Def.Name);
            else if (!ctx.TargetDofus.IsNone) game.DamageDofus(ctx.TargetDofus.Owner, ctx.TargetDofus.Row, 3, ctx.Def.Name);
        }

        static void Sellor(Game game, PlayCtx ctx)
        {
            // the log prints it as damage: "Black Crow takes 6 from Sellor Noob -> 1 life" (m06 t9)
            var t = ctx.Target;
            if (t != null) game.DropLife(t, 1, ctx.Minion);
        }

        static void MasterOfShadows(Game game, PlayCtx ctx)
        {
            var all = game.Allies(ctx.Player).ToList();
            foreach (var m in all) game.Buff(m, attack: 2);
            foreach (var m in all) game.GiveKeyword(m, "untargetable");
        }

        static Bonus Grambo(Game game, Minion me, Minion other)
        {
            if (other.Owner == me.Owner) return new Bonus { Mp = 1 };
            return null;
        }

        static void Kamasutar(Game game, PlayCtx ctx)
        {
            if (game.Players[ctx.Player].Hand.Count < 4) game.Draw(ctx.Player, 2);
        }

        static void Guy(Game game, Minion me, Source killer)
        {
            foreach (var side in game.Dofus) game.Rng.Shuffle(side);
            game.Ev("      the Dofus of each player switch places (Guy)");
        }

        static void Schnek(Game game, PlayCtx ctx)
        {
            // the opponent's 2 cards come first (m79 t10: ME mills 2 to a full hand and Gunky Schnek hits for 2, then
            // the opponent's own card is lost and it hits for 1)
            game.Draw(1 - ctx.Player, 2);
            game.Draw(ctx.Player, 1);
        }

        static List<Target> SeedCells(Game game, int player)
        {
            return (from c in game.HalfCols(player) from r in Enumerable.Range(0, 5) where !game.Grid.Has(c, r) && !game.Objects.Has(c, r) select Target.At(c, r)).ToList();
        }

        // Every Kolo Kolko of `player` gains or loses its keywords the moment a Seed of that player appears or goes (raw
        // events m38 t7, t8, t9: 'property 3' and 'property 0' applied by Kolo Kolko, removed 'by Seed').
        static void KoloRefresh(Game game, int player)
        {
            foreach (var m in game.Allies(player))
            {
                if (m.Card == "Kolo Kolko" && !m.Silenced) KoloUpdate(game, m);
            }
        }

        // A Seed of `player` on a cell. A prism under it is destroyed, not collected (m41 t5: a Seed on 1,0, 'removed AP
        // Prism (death=False)'; my Black Bow Meow that walked there on the next turn took the Seed and no prism).
        static void PutSeed(Game game, Cell cell, int player)
        {
            game.PlaceObject(cell, "Seed", player);
            KoloRefresh(game, player);
        }

        static void SeedPlay(Game game, PlayCtx ctx)
        {
            if (!ctx.TargetCell.IsNone) PutSeed(game, ctx.TargetCell, ctx.Player);
        }

        static void BagOfSeeds(Game game, PlayCtx ctx)
        {
            game.AddSeeds(ctx.Player, 2);
        }

        static bool SeedEnter(Game game, GroundObject obj, Minion m)
        {
            if (game.Objects[m.Col, m.Row] == obj)
            {
                // gone before Kolo Kolko looks for Seeds
                game.Objects.Remove(new Cell(m.Col, m.Row));
            }
            if (m.Owner == obj.Owner)
            {
                if (game.Logging) game.Ev($"    <{m.Owner}> {m.Card} takes the Seed (row {m.Row}): +1 AR");
                game.Buff(m, armor: 1);
            }
            else
            {
                if (game.Logging) game.Ev($"    <{m.Owner}> {m.Card} takes the Seed (row {m.Row})");
                game.DealDamage(m, game.InPlay("sharp_seeds", obj.Owner) ? 2 : 1, "Seed");
            }
            KoloRefresh(game, obj.Owner);
            return false;
        }

        // Target of Canar and Li Crounch: one of the player's Seeds. The player chooses: in m38 t3 Li Crounch (row 2)
        // took the Seed of 4,1 and left the one of 4,2; in m38 t9 Canar took the Seed played last (4,2) and left 4,4.
        static List<Target> OwnSeedCells(Game game, int player)
        {
            return (from it in game.Objects.Items().OrderBy(x => x).ToList() where it.Item2.Name == "Seed" && it.Item2.Owner == player && !game.Grid.Has(it.Item1.Col, it.Item1.Row) select Target.At(it.Item1.Col, it.Item1.Row)).ToList();
        }

        static void SeedToDoll(Game game, PlayCtx ctx, string doll)
        {
            var cell = ctx.TargetCell;
            var o = !cell.IsNone ? game.Objects[cell] : null;
            if (o == null || o.Name != "Seed" || o.Owner != ctx.Player || game.Grid.Has(cell)) return;
            if (game.Logging) game.Ev($"      <{ctx.Player}> Seed is transformed (by {ctx.Def.Name})");
            game.Transmute(cell, () => game.Summon(ctx.Player, doll, cell));
            KoloRefresh(game, ctx.Player);
        }

        static void LiCrounch(Game game, PlayCtx ctx) => SeedToDoll(game, ctx, "Sacrificial Doll");

        static void SacrificialDeath(Game game, Minion me, Source killer)
        {
            // 1 damage: m38 t4 (Shesearch), m41 t4 (Comen Goe)
            game.DealDamageMany(game.Enemies(me.Owner).Where(m => m.Row == me.Row).ToList(), 1, me);
        }

        // 4 damage to the next enemy minion played from hand, then 2 to herself; once (m38 t4: 'Eliacube takes 4 from
        // Cammy Kazzy', 'Cammy Kazzy takes 2 from Cammy Kazzy'). It comes after the minion's prism and APPEARANCE (m112
        // t2: Shesearch takes the AP Prism, summons its Black Bow Meow, then takes 4 from Cammy Kazzy).
        static void CammyEnter(Game game, Minion me, PlayCtx ctx)
        {
            var entering = ctx.Minion;
            if (ctx.Player == me.Owner || !ctx.Def.IsMinion || entering == null || !entering.OnBoard || me.Counters.On("cammy_done") || !me.Alive)
                return;
            me.Counters["cammy_done"] = 1;
            game.DealDamage(entering, 4, me);
            if (me.Alive) game.DealDamage(me, 2, me);
        }

        static void GreanDamage(Game game, Minion me, int amount, Source source) => game.AddSeeds(me.Owner);

        static void SylvanPower(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Allies(ctx.Player)) game.Buff(m, attack: 2, armor: 2);
        }

        static void Bramble(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null) return;
            game.DealDamage(t, 2, "Bramble");
            if (t.Dead) using (game.DeathOf(t)) game.AddSeeds(ctx.Player);
        }

        static void RowThree(Game game, PlayCtx ctx)
        {
            var row = ctx.TargetRow;
            if (row < 0) return;
            game.DealDamageMany(game.Enemies(ctx.Player).Where(m => m.Row == row).ToList(), 3, ctx.Def.Name);
        }

        static void AggressiveBramble(Game game, PlayCtx ctx)
        {
            RowThree(game, ctx);
            game.AddSeeds(ctx.Player);
        }

        static void Klor(Game game, PlayCtx ctx) => game.AddSeeds(ctx.Player);

        static void Canar(Game game, PlayCtx ctx) => SeedToDoll(game, ctx, "Inflatable Doll");

        static void DollEot(Game game, Minion me)
        {
            foreach (var o in game.Allies(me.Owner))
            {
                if (o != me) Heal(game, o, 1);
            }
        }

        static void KoloUpdate(Game game, Minion me)
        {
            if (HasSeed(game, me.Owner))
            {
                me.AddKeyword("first_strike");
                me.AddKeyword("untargetable");
            }
            else
            {
                me.DropKeyword("first_strike");
                me.DropKeyword("untargetable");
            }
        }

        static void KoloPlay(Game game, PlayCtx ctx) => KoloUpdate(game, ctx.Minion);

        static void KoloCard(Game game, Minion me, PlayCtx ctx) => KoloUpdate(game, me);

        static void KoloAnyDamage(Game game, Minion me, Minion damaged, int amount, Source source) => KoloUpdate(game, me);

        static void KnowledgeOfDolls(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null || Irremovable(game, t, ctx.Player)) return;
            var cell = t.Cell;
            if (game.Logging) game.Ev($"      <{t.Owner}> {t.Card} is transformed (by Knowledge of Dolls)");
            game.Transmute(t, () =>
            {
                game.Objects.Remove(cell);
                PutSeed(game, cell, ctx.Player);
            });
        }

        static void PetDrheller(Game game, PlayCtx ctx)
        {
            var pile = game.Players[ctx.Player].Discard;
            if (pile.Count > 0)
            {
                var name = game.Rng.Choice(pile);
                pile.Remove(name);
                game.Give(ctx.Player, name);
            }
        }

        static void Glai(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Buff(ctx.Target, mp: 1);
        }

        static int RoufleeModify(Game game, Minion me, Minion target, int amount, Source source) => target == me ? Math.Min(amount, 1) : amount;

        static void Priestess(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null)
            {
                Heal(game, ctx.Target, 2);
                game.Buff(ctx.Target, attack: 1);
            }
        }

        static void Pollination(Game game, PlayCtx ctx)
        {
            var victims = game.Enemies(ctx.Player).ToList();
            var cells = victims.ToDictionary(m => m.Uid, m => m.Cell);
            var seeded = new HashSet<Minion>();
            void Seed(Minion m) { if (!game.Grid.Has(cells[m.Uid]) && seeded.Add(m)) PutSeed(game, cells[m.Uid], ctx.Player); }
            game.WithDeaths(m => { if (victims.Contains(m)) Seed(m); }, () => game.DealDamageMany(victims, 3, "Pollination"));
            foreach (var m in victims) if (m.Dead) using (game.DeathOf(m)) Seed(m);
        }

        static Bonus Az(Game game, Minion me, Minion other)
        {
            if (other.Owner == me.Owner) return new Bonus { Attack = 2 };
            return null;
        }

        static void Chimera(Game game, Minion me, PlayCtx ctx)
        {
            if (ctx.Player == me.Owner && !ctx.Def.IsMinion) game.Buff(me, attack: 1, armor: 1);
        }

        static void KerubN(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner == me.Owner) game.Buff(me, attack: 1, armor: 1);
        }

        static void Marline(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            var me = ctx.Minion;
            if (t == null || me == null || !me.Alive || Irremovable(game, t, ctx.Player)) return;
            game.Swap(me, t);
            if (me.OnBoard && t.OnBoard)
            {
                game.TakeControl(t, ctx.Player);
                game.TakeControl(me, 1 - ctx.Player);
            }
        }

        static void LynnDenn(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            var t = game.MinionAt(me.Col + Game.Direction(me.Owner), me.Row);
            if (t != null) game.DealDamage(t, game.AttackOf(me), me);
        }

        static void SapSoul(Game game, PlayCtx ctx) => game.TakeFromDeck(ctx.Player, d => !d.IsMinion && d.Cost == 3);

        static void SelfThree(Game game, PlayCtx ctx) => game.DealDamage(ctx.Minion, 3, ctx.Minion);

        static void LukeEot(Game game, Minion me) => Heal(game, me, 1);

        static double PeacemakerHint(Game game, int player, GameAction action) => 0.4 * game.Enemies(player).Count;

        static void Dozeless(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t != null)
            {
                game.SetAttack(t, t.Life);
                if (game.Logging) game.Ev($"      <{t.Owner}> {t.Card}: AT becomes {t.Attack} (Dozeless Acid)");
            }
        }

        static void Equality(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Minions) game.SetAttack(m, 1);
        }

        static void WhisperedDeath(Game game, Minion me, Source killer)
        {
            game.Summon(me.Owner, "Standard-Bearing Whisperers", new Cell(me.Col, me.Row));
        }

        static Bonus WhisperersAura(Game game, Minion me, Minion other)
        {
            if (other.Owner == me.Owner) return new Bonus { Attack = 1 };
            return null;
        }

        // LEADER: +1 resistance to my other Cracklers (engine aura key 'resistance').
        static Bonus GoldenCrAura(Game game, Minion me, Minion other)
        {
            if (other.Owner == me.Owner && game.HasTag(other, "crackler")) return new Bonus { Resistance = 1 };
            return null;
        }

        static void Magmatic(Game game, Minion me, int amount, Source source)
        {
            if (source.Minion != null && source.Minion.Alive && source.Minion.Owner != me.Owner && source.Minion.Row == me.Row && Math.Abs(source.Minion.Col - me.Col) == 1)
                game.DealDamage(source.Minion, 2, me);
        }

        // It answers the hit that kills it too (recorded: dead at 6,3 in a fight, the Downy Dandelion came at 4,3).
        static void EvilDandelion(Game game, Minion me, int amount, Source source)
        {
            var cell = new Cell(me.Col + 2 * Game.Direction(me.Owner), me.Row);
            if (1 <= cell.Col && cell.Col <= 8 && !game.Grid.Has(cell)) game.Summon(me.Owner, "Downy Dandelion", cell);
        }

        static void Alaregix(Game game, Minion me) => Heal(game, me, me.MaxLife - me.Life);

        static void Abraxane(Game game, PlayCtx ctx) => Heal(game, ctx.Target, 2);

        static void RenewingWord(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Allies(ctx.Player)) game.Buff(m, armor: 2);
        }

        static void Matthew(Game game, Minion me)
        {
            game.HealMany(game.Allies(me.Owner).Where(o => o != me), 2);
        }

        static void Transformatosis(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Transform(ctx.Target, "Coney", owner: ctx.Player, source: "Transformatosis");
        }

        static void Coney(Game game, Minion me)
        {
            foreach (var o in game.Allies(me.Owner))
            {
                if (o != me && o.Row == me.Row) Heal(game, o, 1);
            }
        }

        static void Heartwarming(Game game, PlayCtx ctx)
        {
            game.HealMany(game.Allies(ctx.Player), 1);
            game.Draw(ctx.Player, 1);
        }

        static void Saizan(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t != null) game.Buff(t, armor: t.Life < t.MaxLife ? 2 : 1);
        }

        static void InfectedFlask(Game game, PlayCtx ctx)
        {
            List<Minion> pool = default;
            var t = ctx.Target;
            if (t == null) return;
            // any 2 minions: the logged target may be one of the opponent's own (m73 t8: on her Purple Larva, 1 AT,
            // which takes the 8 AT of the Black Crow on its row; raw events: "+7 (1 -> 8) by Infected Flask"). The
            // second minion is not in the log line; it is taken from the other side. Against an enemy: her own lowest
            // AT, its row first (m11 t5: Untamed Recruit, 5 AT, with Cheerful Peacemaker on its row rather than Luke
            // O'Cyte, both 3 AT); for her own: the enemy with the most AT, its row first (m73 t8)
            if (t.Owner == ctx.Player)
                pool = game.Enemies(ctx.Player).OrderByDescending(m => m.Attack).ThenBy(m => m.Row != t.Row).ThenBy(m => m.Uid).ToList();
            else pool = game.Allies(ctx.Player).OrderBy(m => m.Attack).ThenBy(m => m.Row != t.Row).ThenBy(m => m.Uid).ToList();
            pool = pool.Where(m => m != t).ToList();
            var a = game.SecondMinion(ctx, pool, "Infected Flask");
            if (a == null) return;
            var ta = t.Attack;
            var aa = a.Attack;
            game.SetAttack(t, aa);
            game.SetAttack(a, ta);
            if (game.Logging) game.Ev($"      {t.Card} and {a.Card} trade AT (Infected Flask)");
        }

        static void Angela(Game game, Minion me, PlayCtx ctx)
        {
            if (ctx.Player == me.Owner && !ctx.Def.IsMinion)
            {
                foreach (var o in game.Allies(me.Owner))
                {
                    if (o != me) Heal(game, o, 1);
                }
            }
        }

        static void Julith(Game game, Minion me, Source killer)
        {
            if (!(game.Dofus[me.Owner].Any(d => d.Destroyed))) game.Make(me.Owner, me.Card);
        }

        // cards.json id 431, the one of m11: 1 damage to enemy minions whenever one of her owner's Dofus suffers damage
        // (m11 t13, t14: the opponent plays Curse on his own Dofus and each of my minions 'takes 1 from Julith Jurgen').
        static void JulithDofus(Game game, Minion me, int owner, int row, int amount, Source source)
        {
            if (owner == me.Owner && amount > 0 && game.Winner == null && me.Alive)
                game.DealDamageMany(game.Enemies(me.Owner), 1, me);
        }

        // One enemy minion per column that holds one: the spell hits the column.
        static List<Target> IncisionTargets(Game game, int player)
        {
            var seen = new HashSet<int>();
            var found = new List<Minion>();
            foreach (var m in game.Enemies(player).OrderBy(o => o.Col).ThenBy(o => o.Row).ToList())
            {
                if (!seen.Contains(m.Col))
                {
                    seen.Add(m.Col);
                    found.Add(m);
                }
            }
            return Target.List(found);
        }

        static void Incision(Game game, PlayCtx ctx)
        {
            // "on a line" is a column: m11 t14 kills Bow Meow Post@8,4 and Black Bow Meow@8,1 and leaves Black Bow
            // Meow@7,1 and Meethaine@7,2 alone
            if (ctx.Target == null) return;
            var col = ctx.Target.Col;
            game.DealDamageMany(game.Enemies(ctx.Player).Where(m => m.Col == col).ToList(), 3, "Incision");
        }

        static void Bellaphone(Game game, Minion me, Source killer)
        {
            // recorded: a killer that falls in the same fight goes too, and does not die; the hand is that of Bellaphone's owner
            if (killer.Minion != null && killer.Minion.OnBoard) game.ReturnToHand(killer.Minion, me.Owner, me);
        }

        static void Bakara(Game game, PlayCtx ctx)
        {
            var pile = game.Players[ctx.Player].Discard;
            var found = new List<int>();
            for (int i = pile.Count - 1; i > -1; i--)
            {
                if (!game.Def(pile[i]).IsMinion)
                {
                    found.Add(i);
                    if (found.Count == 2) break;
                }
            }
            foreach (var i in found)
            {
                var name = pile.TakeAt(i);
                game.Give(ctx.Player, name);
            }
        }

        static void DrawOne(Game game, PlayCtx ctx) => game.Draw(ctx.Player, 1);

        static void Qilby(Game game, Minion me, Minion victim)
        {
            if (victim.Owner == me.Owner || victim.Def.Token) return;
            game.Players[victim.Owner].Discard.Remove(victim.Card);
            game.Give(me.Owner, victim.Card);
        }

        static void LouAll(Game game, PlayCtx ctx)
        {
            game.RespawnPrisms();
            game.Ev("      all Prisms reappear (Lou)");
        }

        // cards.json id 343, 'Collect a prism' (m16 t19: Lou played on 6,0 'takes the AP Prism (row 0)', the one of his
        // owner's column 8, reserve 1 -> 2). The player points at the prism; without that: his row on the
        // owner's column, his row on the enemy column, then the first prism left, the owner's column first.
        static List<Target> AllPrisms(Game game, int player) =>
            (from side in new[] { player, 1 - player } from r in Enumerable.Range(0, Game.ROWS) where game.Prisms[side][r] select Target.At(Game.SummonCol(side), r)).ToList();

        static void Lou(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            var p = ctx.Player;
            if (!ctx.TargetCell.IsNone) { game.TakePrism(me, ctx.TargetCell.Col == Game.SummonCol(0) ? 0 : 1, ctx.TargetCell.Row); return; }
            var order = new List<Cell> { new Cell(p, me.Row), new Cell(1 - p, me.Row) }.Concat((from s in new[] { p, 1 - p } from r in Enumerable.Range(0, 5) select new Cell(s, r)).ToList()).ToList();
            foreach (var (side, row) in order)
            {
                if (game.TakePrism(me, side, row)) return;
            }
        }

        static void GoudDrawr(Game game, PlayCtx ctx)
        {
            CrossDraw(game, ctx.Player);
            CrossDraw(game, 1 - ctx.Player);
        }

        static void Roulette(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Buff(ctx.Target, armor: Roll(game, ctx.Player, "Ecaflip Roulette"));
        }

        static HashSet<string> Family(Game game, Minion m) => m.Def.Tags.Concat(m.Joined ?? Enumerable.Empty<string>()).Except(NotFamily).ToHashSet();

        static void Bankruptcy(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null) return;
            var fam = Family(game, t);
            var victims = game.Minions.Where(m => (m == t || m.Card == t.Card || fam.Overlaps(Family(game, m)))).ToList();
            game.DealDamageMany(victims, 3, "Bankruptcy");
        }

        static double BankruptcyHint(Game game, int player, Aim target)
        {
            if (target.Minion == null) return 0.0;
            var fam = Family(game, target);
            var n = game.Minions.Count(m => m.Owner != player && (m.Card == target.Minion.Card || fam.Overlaps(Family(game, m))));
            return 0.3 * n;
        }

        static void CydDeath(Game game, Minion me, Source killer) => CrossDraw(game, me.Owner);

        static void Decepticod(Game game, Minion me, int amount, Source source) => game.Draw(1 - me.Owner, 1);

        static void DrhellerDeath(Game game, Minion me, Source killer) => game.Draw(1 - me.Owner, 1);

        static void Moogrr(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            if (game.FirstEnemyAhead(me).Minion != null) game.Charge(me, game.MpOf(me));
        }

        static void Karla(Game game, PlayCtx ctx) => game.Buff(ctx.Minion, attack: Roll(game, ctx.Player, "Karla Blondie"));

        static void Toxine(Game game, PlayCtx ctx)
        {
            // cards.json id 800, "Destroys rare Minions": m08 t8 kills Meethaine and two Baby Puddlies (rare) and leaves
            // Grinch (uncommon), Will Skass, Goud Drawr, Bow Meow Post, Eliacube
            foreach (var m in game.Front(game.Minions))
            {
                if (m != ctx.Minion && m.OnBoard && m.Def.Rarity == "rare") game.Destroy(m, source: ctx.Minion);
            }
        }

        static void OropoDeath(Game game, Minion me, Source killer)
        {
            game.TakeFromDeck(me.Owner, d => d.Tags.Contains("forgotten"));
        }

        static void Shhhudoku(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.GiveKeyword(ctx.Target, "shield");
        }

        static void BlackWidow(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            var cols = game.HalfCols(ctx.Player).ToHashSet();
            foreach (var m in game.Front(game.Minions))
            {
                // a wall stays: m08 t11, the opponent's own Eliacube on 2,0 is not returned
                if (m != me && m.OnBoard && cols.Contains(m.Col) && !game.HasKw(m, "wall")) game.ReturnToHand(m, source: me);
            }
        }

        static double BlackWidowHint(Game game, int player, GameAction action)
        {
            var cols = game.HalfCols(player).ToHashSet();
            var foes = game.Enemies(player).Count(m => cols.Contains(m.Col) && !game.HasKw(m, "wall"));
            var mine = game.Allies(player).Count(m => cols.Contains(m.Col) && !game.HasKw(m, "wall"));
            return 0.8 * foes - (0.8 * mine);
        }

        static void Khan(Game game, PlayCtx ctx) => game.Make(ctx.Player, "Fan");

        static void Fan(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            if (game.Allies(me.Owner).Any(o => Registry.Plain(o.Card) == "Khan Karkass")) game.Charge(me, game.MpOf(me));
        }

        static void Boowerewolf(Game game, Minion me, Minion victim) => Heal(game, me, 2);

        static void KerubBroker(Game game, PlayCtx ctx)
        {
            var opp = 1 - ctx.Player;
            game.RemovePrism(opp, ctx.Minion.Row);
            var hidden = Enumerable.Range(0, 5).Where(r => !(game.Dofus[opp][r].Revealed) && !(game.Dofus[opp][r].Destroyed)).ToList();
            if (!ctx.TargetDofus.IsNone) game.RevealDofus(opp, ctx.TargetDofus.Row);
            else if (hidden.Count > 0) game.RevealDofus(opp, game.Rng.Choice(hidden));
        }

        static void AllOrNothing(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var mine = game.Allies(p).OrderBy(m => -m.Col * Game.Direction(p)).ToList();
            // the log shows a two-sided die: "dice: 1 (All or Nothing)" and the minions run 2 cells (m31 t13, after
            // Cheating). Cheating forces the first side.
            var good = game.RollDie(2, "All or Nothing") == 1 || game.CoinForced[p] == game.TurnId;
            if (good)
            {
                foreach (var m in mine)
                {
                    if (m.Alive && game.Winner == null) game.Charge(m, 2);
                }
            }
            else
            {
                foreach (var m in Enumerable.Reverse(mine)) game.Push(m, 2);
            }
        }

        static void Miranda(Game game, PlayCtx ctx)
        {
            // the 8 cells around her, diagonals included (m94 t4: at 8,3 she takes the minions on 7,2 and 7,4)
            var me = ctx.Minion;
            var took = new List<int>();
            foreach (var o in Around(game, new Cell(me.Col, me.Row)))
            {
                if (o.Owner != me.Owner && !Irremovable(game, o, ctx.Player))
                {
                    // m52 t12: the Baby Puddly taken walks for her that same turn (takes the Seed of row 1, then fights
                    // Meethaine), as with Psykosis Flask (m99 t10)
                    var entered = o.EnteredTurn;
                    game.TakeControl(o, me.Owner);
                    o.EnteredTurn = entered;
                    took.Add(o.Uid);
                }
            }
            me.Counters["miranda_took"] = string.Join(",", took);
        }

        static void MirandaLeaves(Game game, Minion me)
        {
            // "as long as she is in play": m94 t5, she dies and both minions change side back
            var took = (me.Counters.Str("miranda_took") ?? "").Split(',');
            foreach (var o in game.Minions.ToList())
            {
                if (took.Contains(o.Uid.ToString()) && o.OnBoard && o.Owner == me.Owner)
                {
                    var entered = o.EnteredTurn;
                    game.TakeControl(o, 1 - me.Owner);
                    o.EnteredTurn = entered;
                }
            }
        }

        // Allied Tofus in walk order: the most advanced first, ties by row as in the walk.
        static List<Minion> Tofus(Game game, int player, Minion but = default)
        {
            return game.Allies(player).Where(m => m != but && game.HasTag(m, "tofu"))
                .OrderBy(m => -m.Col * Game.Direction(player)).ThenBy(m => player == 1 ? m.Row : -m.Row).ToList();
        }

        static void BlackTofu(Game game, PlayCtx ctx)
        {
            // m39 t2, t6: 1,r -> 2,r "RUN"
            game.Charge(ctx.Minion, 1);
        }

        static void EnragedTofu(Game game, PlayCtx ctx)
        {
            // the other Tofus: with one Black Tofu in play it runs 1 cell (m39 t3)
            var n = Tofus(game, ctx.Player, but: ctx.Minion).Count;
            if (n != 0) game.Charge(ctx.Minion, n);
        }

        static void DominantTofu(Game game, PlayCtx ctx)
        {
            // the other Tofus: +2 with Black Tofu and Enraged Tofu in play (m39 t4, 3 -> 5)
            var n = Tofus(game, ctx.Player, but: ctx.Minion).Count;
            if (n != 0) game.Buff(ctx.Minion, attack: n);
        }

        static void BabyTofuDeath(Game game, Minion me, Source killer)
        {
            // m39 t5 (ME): Dominant Tofu, then the Baby Tofus, each 1 cell; m39 t6: the charge takes Dominant Tofu onto
            // my Dofus
            game.Together(() =>
            {
                foreach (var m in Tofus(game, me.Owner)) if (m.Alive && m.OnBoard && game.Winner == null) game.Charge(m, 1);
            });
        }

        static void TofukazDeath(Game game, Minion me, Minion dead, Source killer)
        {
            // m39 t6: Baby Tofu dies, "attack +2 (1 -> 3)", "mp +1 (3 -> 4)"
            if (dead.Owner == me.Owner && game.HasTag(dead, "tofu")) game.Buff(me, attack: 2, mp: 1);
        }

        static void Vampyro(Game game, PlayCtx ctx)
        {
            // the 9 AP version (cards.json id 631): every card of the deck (m39 t8: "cost -1" for 40 cards) and also the
            // cards already in the hand, a Curse just taken from a prism by Vampyro included (m55 t9 raw events: "cost
            // -1 ... (by Curse)", "(by Desynchronization)" for cards held; m55 t10, m117 t19: a Black Bow Meow in hand
            // costs 1), its own card and those of the allied minions in play (all 21 recorded plays)
            game.Cheaper(ctx.Player, d => true);
        }

        static void StealSpell(Game game, PlayCtx ctx)
        {
            CrossDraw(game, ctx.Player);
            CrossDraw(game, 1 - ctx.Player);
        }

        // 'your side': the 4 columns of the owner's half.
        static List<int> OwnHalf(int player) => Enumerable.Range(player == 0 ? 1 : 5, 4).ToList();

        // The last n cards of the discard pile leave it for good.
        static void Banish(Game game, int player, int n)
        {
            var pile = game.Players[player].Discard;
            for (int left = Math.Min(n, pile.Count); left > 0; left--) pile.TakeAt(pile.Count - 1);
        }

        static int SeedCount(Game game, int player) => game.Objects.Values.Count(o => o.Name == "Seed" && o.Owner == player);

        // Any cell: the minion on it, or the free cell (Manifold Bramble, Earthquake, Protective Word). The logs print
        // 'at c,r -> on X' when a minion stands there and 'at c,r' alone otherwise (m66 t4 and m67 t9 Manifold Bramble,
        // m78 t13 Earthquake, m91 t16 Protective Word).
        static List<Target> BoardCells(Game game, int player)
        {
            var found = Target.List(game.Minions);
            found.AddRange(game.FreeCells().Select(Target.At));
            return found;
        }

        static Cell CellOf(PlayCtx ctx)
        {
            if (ctx.Target != null) return ctx.Target.Cell;
            return ctx.TargetCell;
        }

        // Minions on the 8 cells around `cell` (diagonals included), and on the cell itself when `centre`. m78 t13:
        // Earthquake on 4,3 hits Meethaines on 5,3 and 5,4; m91 t16: Protective Word on 7,1 heals 8,0, 8,1 and 8,2.
        static List<Minion> Around(Game game, Cell cell, bool centre = false)
        {
            var found = new List<Minion>();
            foreach (var dc in new[] { -1, 0, 1 })
            {
                foreach (var dr in new[] { -1, 0, 1 })
                {
                    if (dc != 0 || dr != 0 || centre)
                    {
                        var m = game.MinionAt(cell.Col + dc, cell.Row + dr);
                        if (m != null) found.Add(m);
                    }
                }
            }
            return found;
        }

        static Bonus GrievingSelf(Game game, Minion me)
        {
            // m95: 5 AT on his owner's half (hits for 4 at 5,2 with Tikoko's +1, t6, t7; for 3 at 7,1, t11); the raw
            // events of t10 show 'attack +0 (3 -> 3)' as he crosses to column 5
            if (OwnHalf(me.Owner).Contains(me.Col)) return new Bonus { Attack = 2 };
            return null;
        }

        static bool OtherVigilante(Game game, Minion me) => game.Minions.Any(o => o != me && o.Owner == me.Owner && game.HasTag(o, "vigilante"));

        static void Beelzebug(Game game, PlayCtx ctx)
        {
            // m95 t5: 'reserve of OPP +3 (by Beelzebug)' with Decepticod in play
            if (OtherVigilante(game, ctx.Minion))
            {
                game.GainReserve(ctx.Player, 3);
                if (game.Logging) game.Ev($"      <{ctx.Player}> reserve +3 (Beelzebug)");
            }
        }

        static Bonus SkaleSelf(Game game, Minion me)
        {
            // m95 t8: Skale walks 1,4 -> 5,4, kills a Bow Meow Post, steps to 6,4 and fights Sham Moon (5 cells and
            // more) with Beelzebug in play
            if (OtherVigilante(game, me)) return new Bonus { Mp = 3 };
            return null;
        }

        static Bonus KrobaxSelf(Game game, Minion me)
        {
            // m95 t18 ME: alone with Echo (no Vigilante), Krobax and Golden Egg Piwi strike each other
            if (OtherVigilante(game, me)) return new Bonus { Keywords = new[] { "first_strike", "untargetable" } };
            return null;
        }

        static void Weakening(Game game, PlayCtx ctx)
        {
            // m95 t7: Meethaine then hits Beelzebug for 1
            if (ctx.Target != null)
            {
                game.SetAttack(ctx.Target, 1);
                if (game.Logging) game.Ev($"      <{ctx.Target.Owner}> {ctx.Target.Card}: AT drops to 1 ({ctx.Def.Name})");
            }
        }

        static void Parched(Game game, PlayCtx ctx)
        {
            // m95 t10, t13, t14: 'takes 5 from Parched' each time
            if (ctx.Target != null) game.DealDamage(ctx.Target, 5, "Parched");
        }

        static void Deviousness(Game game, PlayCtx ctx)
        {
            // m95 t10: Jypp 1,3 -> 3,3 'RUN', then walks
            if (ctx.Target != null) game.Charge(ctx.Target, 2);
        }

        static void SecondWind(Game game, PlayCtx ctx)
        {
            // m95 t14: Gaston Bo and Parched come back from the discard pile, then 4 cards are milled
            var pile = game.Players[ctx.Player].Discard;
            for (int i = 0, stay = 0; i < 2 && pile.Count > stay; i++)
            {
                int had = pile.Count;
                game.Give(ctx.Player, pile.TakeAt(had - 1 - stay));
                if (pile.Count == had) stay++;                    // recorded: with a full hand it stays in the discard pile
            }
            game.Mill(ctx.Player, 4);
        }

        static void Sufod(Game game, PlayCtx ctx)
        {
            if (game.Players[ctx.Player].Discard.Count > 0) game.TakeFromDeck(ctx.Player, d => d.IsMinion && d.Tags.Contains("sram"));       // recorded: with only Sanction, a spell, left it found nothing
        }

        static void Funereal(Game game, PlayCtx ctx)
        {
            var c = game.TakeFromDeck(ctx.Player, d => d.Tags.Contains("trap") || d.Name.Contains("Trap"));
            if (c != null) c.CostDelta--;
        }

        static void SpectralDuelist(Game game, PlayCtx ctx)
        {
            // m119 t6: 2 minions against 4: the two Black Bow Meows (2 HP) and the owner's own Black Tiwabbit are
            // destroyed, a Shesearch with 3 HP stays
            var p = ctx.Player;
            if (game.Allies(p).Count < game.Enemies(p).Count)
            {
                foreach (var m in game.Front(game.Minions))
                {
                    if (m.OnBoard && m.Life <= 2) game.Destroy(m, source: ctx.Minion);
                }
            }
        }

        static void Scaralady(Game game, Minion me)
        {
            var n = game.Allies(me.Owner).Count(o => o != me && game.HasTag(o, "scara"));
            if (n != 0) game.AddArmor(me, n);
        }

        static void Scaraleaf(Game game, Minion me)
        {
            foreach (var o in game.Allies(me.Owner))
            {
                if (o != me) game.AddArmor(o, 1);
            }
        }

        // Botany, Sacrificial Seeds, Seeden Impulse: an allied Seed becomes a minion.
        static void SeedTo(Game game, PlayCtx ctx, string name)
        {
            var cell = ctx.TargetCell;
            var o = !cell.IsNone ? game.Objects[cell] : null;
            if (o == null || o.Name != "Seed" || o.Owner != ctx.Player || game.Grid.Has(cell)) return;
            if (game.Logging) game.Ev($"      <{ctx.Player}> Seed is transformed (by {ctx.Def.Name})");
            game.Transmute(cell, () => game.Summon(ctx.Player, name, cell));
            KoloRefresh(game, ctx.Player);
        }

        static void Botany(Game game, PlayCtx ctx)
        {
            // m52 t10, t13; m103 t10; m112 t18: 'Seed is transformed', '+ gets Tree'
            SeedTo(game, ctx, "Tree");
        }

        // Every Seed of `player` becomes `name`. Order of the raw events (m71 t8 Seeden Impulse, m103 t14 Sacrificial
        // Seeds): by column then row, the highest first.
        static void AllSeedsTo(Game game, int player, string name, Source source)
        {
            var cells = (from it in game.Objects.Items() where it.Value.Name == "Seed" && it.Value.Owner == player && !game.Grid.Has(it.Cell) select it.Cell).OrderBy(x => x).ToList();
            if (Game.Direction(player) > 0) cells.Reverse();
            foreach (var cell in cells)
            {
                if (game.Logging) game.Ev($"      <{player}> Seed is transformed (by {source})");
                game.Transmute(cell, () => game.Summon(player, name, cell));
            }
            KoloRefresh(game, player);
        }

        static void SeedenImpulse(Game game, PlayCtx ctx) => AllSeedsTo(game, ctx.Player, "Madoll", ctx.Def.Name);

        static void SacrificialSeeds(Game game, PlayCtx ctx)
        {
            AllSeedsTo(game, ctx.Player, "Sacrificial Doll", ctx.Def.Name);
        }

        static void TreeStart(Game game, Minion me) => game.AddSeeds(me.Owner);

        static void Gangreed(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null) return;
            var names = (t.Counters.Str("attached") ?? "").Split(',').Where(n => !string.IsNullOrEmpty(n)).ToList();
            names.Add("Gangreed");
            t.Counters["attached"] = string.Join(",", names);
        }

        static void GangreedMove(Game game, Minion m, Cell old, Cell now)
        {
            // m78 t3, t4: 'Decepticod takes 1 -> 4 life' after each cell of its walk, no source
            var n = Math.Abs(now.Col - old.Col) + Math.Abs(now.Row - old.Row);
            game.DealDamage(m, n, default);
        }

        static void Manifold(Game game, PlayCtx ctx)
        {
            // m66 t4 on 3,1: the 4 minions of column 3 and row 1; m67 t9 on the empty 8,1: Meethaine 8,3, Master Joris
            // 5,1, Sylvine Graswyld 1,1 (both sides)
            var cell = CellOf(ctx);
            if (cell.IsNone) return;
            foreach (var m in game.Front(game.Minions))
            {
                if (m.Col == cell.Col || m.Row == cell.Row) game.Silence(m);
            }
        }

        // An allied minion, or none.
        static List<Target> MolochTargets(Game game, int player) => Target.List(game.Allies(player)).Append(Target.None).ToList();

        static void Moloch(Game game, PlayCtx ctx)
        {
            // m66 t3, t15: an allied minion dies ('removed ... death=True (by Moloch)'), then +4 AT and +2 AR; m66 t16:
            // played with no sacrifice, nothing happens
            var me = ctx.Minion;
            var on = ctx.Target;
            if (on == null || on == me) return;
            if (game.Destroy(on, source: me) && me.Alive) using (game.DeathOf(on)) { game.Buff(me, attack: 4); using (game.Following()) game.Buff(me, armor: 2); }
        }

        static void NaturalUprising(Game game, PlayCtx ctx)
        {
            game.AddSeeds(ctx.Player, game.Enemies(ctx.Player).Count);
        }

        static void WildWhispers(Game game, PlayCtx ctx)
        {
            // m67 t13, m82 t9: +1 AT and +1 AR to every allied minion with a Seed in play
            var seed = HasSeed(game, ctx.Player);
            foreach (var m in game.Allies(ctx.Player)) game.Buff(m, attack: 1, armor: seed ? 1 : 0);
        }

        static void Sylvine(Game game, PlayCtx ctx)
        {
            game.AddSeeds(ctx.Player, 5);
        }

        static void Elmer(Game game, Minion me)
        {
            if (HasSeed(game, me.Owner)) game.Buff(me, attack: 1, armor: 1);
        }

        static void Necrom(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner == me.Owner && dead != me && game.HasTag(dead, "sadida"))
            {
                game.Buff(me, attack: 1);
                game.Draw(me.Owner, 1);
            }
        }

        static void Fertilizer(Game game, PlayCtx ctx) => game.Draw(ctx.Player, HasSeed(game, ctx.Player) ? 2 : 1);

        static void Earthquake(Game game, PlayCtx ctx)
        {
            var cell = CellOf(ctx);
            if (!cell.IsNone) game.DealDamageMany(Around(game, cell, centre: true), 3, "Earthquake");
        }

        static void ArtOfStuffing(Game game, PlayCtx ctx)
        {
            // m66 t12, t25; m78 t11: every minion but walls, by column then row; a card that does not fit in a full hand
            // is lost (and Gunky Schnek reacts to it, m78 t11) Walls stay, as with Black Widow: m78 t11 (the opponent's
            // own Eliacube), m112 t19 (Tree)
            var all = game.Front(game.Minions).Where(m => !m.Def.Keywords.Contains("wall")).ToList();
            using (game.AllLeaving(all)) foreach (var m in all) if (m.OnBoard) game.ReturnToHand(m, source: "Art of Stuffing");
        }

        static void Grainule(Game game, PlayCtx ctx)
        {
            // m112 t8: 1 damage with one Seed in play
            var n = SeedCount(game, ctx.Player);
            if (ctx.Target != null && n != 0) game.DealDamage(ctx.Target, n, "Grainule");
        }

        static void Chestnutter(Game game, PlayCtx ctx)
        {
            // m114 t11: 2 damage to the Black Bow Meow far ahead on its row, two Seeds in play
            var me = ctx.Minion;
            var (t, d) = game.FirstEnemyAhead(me);
            var n = SeedCount(game, ctx.Player);
            if (t != null && n != 0) game.DealDamage(t, n, me);
        }

        static void Larch(Game game, PlayCtx ctx)
        {
            var n = SeedCount(game, ctx.Player);
            if (n != 0) game.Buff(ctx.Minion, attack: n);
        }

        static void Prowler(Game game, PlayCtx ctx)
        {
            // m103 t13 (8,1 -> Seeds 7,0 7,1 7,2), m114 t7 (8,3 -> 7,2 7,3 7,4), m114 t10: the column in front of him,
            // his row and the two next to it
            var me = ctx.Minion;
            var c = me.Col + Game.Direction(me.Owner);
            if (!(1 <= c && c <= 8)) return;
            foreach (var r in new[] { me.Row - 1, me.Row, me.Row + 1 })
            {
                if (0 <= r && r < 5 && !game.Grid.Has(c, r) && !game.Objects.Has(c, r)) PutSeed(game, new Cell(c, r), ctx.Player);
            }
        }

        static void WaterLily(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner == me.Owner && dead != me && game.HasTag(dead, "sadida"))
            {
                var cell = new Cell(dead.Col, dead.Row);
                if (!game.Grid.Has(cell)) PutSeed(game, cell, me.Owner);
            }
        }

        static void Rooted(Game game, PlayCtx ctx)
        {
            // m66 t18: 'property 18' (stun, as Lethargy Flask) and 'property 36' (irremovable)
            var t = ctx.Target;
            if (t != null)
            {
                game.Stun(t);
                game.GiveKeyword(t, "irremovable");
            }
        }

        // any prism, or none
        static List<Target> PuffnandoTargets(Game game, int player) =>
            (from side in new[] { 1 - player, player } from r in Enumerable.Range(0, Game.ROWS) where game.Prisms[side][r] select Target.At(Game.SummonCol(side), r)).ToList();

        static void Puffnando(Game game, PlayCtx ctx)
        {
            var at = ctx.TargetCell;
            if (at.IsNone) return;
            game.RemovePrism(at.Col == Game.SummonCol(0) ? 0 : 1, at.Row);
            if (game.Logging) game.Ev($"      <{ctx.Player}> Prism {at} is destroyed (Don Puffnando)");
        }

        static Bonus EchoAura(Game game, Minion me, Minion other)
        {
            // m85 t5, m95 t17, m120 t6: 'attack ME ... -1 (by Echo)' for every enemy minion
            if (other.Owner != me.Owner) return new Bonus { Attack = -1 };
            return null;
        }

        static Bonus RoyalCrackler(Game game, Minion me, Minion other)
        {
            if (other.Owner == me.Owner && game.HasTag(other, "crackler")) return new Bonus { Attack = 1 };
            return null;
        }

        static void Lethargy(Game game, PlayCtx ctx)
        {
            // m85 t8: 'armor -1 (1 -> 0)', 'property 18' (stun)
            var t = ctx.Target;
            if (t != null)
            {
                t.Armor = 0;
                game.Stun(t);
            }
        }

        static void FearFlask(Game game, PlayCtx ctx)
        {
            // m85 t8: Maine Goon slides 3,2 -> 1,2, then is silenced
            var t = ctx.Target;
            if (t != null)
            {
                game.Push(t, 3);
                if (t.OnBoard) game.Silence(t);
            }
        }

        static void PurpleLarva(Game game, PlayCtx ctx)
        {
            // m73 t5: Baby Puddly 3,2 -> 5,2 'SLIDE'
            if (ctx.Target != null) game.Push(ctx.Target, 2);
        }

        static void GreenPiwi(Game game, PlayCtx ctx)
        {
            // m73 t3: 1,2 -> 2,2 'RUN'
            game.Charge(ctx.Minion, 1);
        }

        static void Apostle(Game game, PlayCtx ctx)
        {
            // m73 t7: played on 1,1, both Baby Puddlies on column 3 take 2
            var p = ctx.Player;
            var cols = OwnHalf(p).ToHashSet();
            game.DealDamageMany(game.Enemies(p).Where(m => cols.Contains(m.Col)).ToList(), 2, ctx.Minion);
        }

        static void MaloxHeal(Game game, Minion me, Minion healed, int amount)
        {
            // m91 t16: Protective Word heals two minions (the third is at full life): 2 hits
            if (game.Winner == null) game.DamageDofus(1 - me.Owner, me.Row, 1, me);
        }

        static bool Injured(Game game, int player, Minion m) => m.Life < m.MaxLife;

        static void Empathy(Game game, PlayCtx ctx)
        {
            // m91 t13: 'property 4' (shield) then 'heal +2', and Cheerful Peacemaker reacts
            var t = ctx.Target;
            if (t != null)
            {
                game.GiveKeyword(t, "shield");
                Heal(game, t, 2);
            }
        }

        static void ProtectiveWord(Game game, PlayCtx ctx)
        {
            var cell = CellOf(ctx);
            if (!cell.IsNone)
            {
                game.HealMany(Around(game, cell, centre: true), 3);
            }
        }

        static void JusticeSilence(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Silence(ctx.Target);
        }

        static void JusticeCharge(Game game, PlayCtx ctx)
        {
            // m99 t15: 'attack ... +1 (2 -> 3)', then the Small Chest runs 2 cells
            var t = ctx.Target;
            if (t != null)
            {
                game.SetAttack(t, 3);
                game.Charge(t, 2);
            }
        }

        static void Soothing(Game game, PlayCtx ctx)
        {
            // m99 t4: 'attack ME Meethaine -6 (7 -> 1)'
            if (ctx.Target != null) game.SetAttack(ctx.Target, 1);
        }

        static bool PsykosisFilter(Game game, int player, Minion m) => game.AttackOf(m) <= 3;

        static void Psykosis(Game game, PlayCtx ctx)
        {
            // m99 t10: the Comen Goe taken walks that same turn for its new owner and hits a Dofus
            var t = ctx.Target;
            if (t == null || Irremovable(game, t, ctx.Player)) return;
            var owner = t.Owner;
            var entered = t.EnteredTurn;
            game.TakeControl(t, ctx.Player);
            t.EnteredTurn = entered;
            t.Counters["control_back"] = owner + 1;
            t.Counters["control_turn"] = game.TurnId;
            t.Counters["attached"] = string.Join(",", (t.Counters.Str("attached") ?? "").Split(',').Where(n => !string.IsNullOrEmpty(n)).ToList().Concat(new List<string> { "Psykosis Flask" }).ToList());
        }

        // 'until the end of your turn': the minion goes back after the walk of that turn.
        static void PsykosisEnd(Game game, Minion m)
        {
            if (m.Counters.On("control_back") && m.Counters.Int("control_turn") == game.TurnId)
            {
                int back = m.Counters.Int("control_back") - 1;
                m.Counters.Remove("control_back");
                m.Counters.Remove("control_turn");
                m.Counters["attached"] = string.Join(",", m.Counters["attached"].ToString().Split(',').Where(n => !string.IsNullOrEmpty(n) && n != "Psykosis Flask"));
                int entered = m.EnteredTurn;
                game.TakeControl(m, back);
                m.EnteredTurn = entered;
            }
        }

        static void AceThrow(Game game, int holder, Card card, int player)
        {
            // m74 t3 to t7: 'cost -1 ... (by Ace in the Hole)' after each die of its holder (Remus, Takana): 5 AP -> 0
            // AP on t7
            if (player == holder) card.CostDelta--;
        }

        static void SentinelThrow(Game game, Minion me, int player)
        {
            // m74 t4, t5, t6: +1 AT and +1 AR after each die of Remus, t7 after Takana's
            if (player == me.Owner) game.Buff(me, attack: 1, armor: 1);
        }

        static void Takana(Game game, PlayCtx ctx) => game.AddArmor(ctx.Minion, Roll(game, ctx.Player, "Takana"));

        static void Kabrok(Game game, PlayCtx ctx)
        {
            // m79 t10, m87 t10: the owner's hand first, then the opponent's, up to 10 cards
            foreach (var p in new[] { ctx.Player, 1 - ctx.Player })
            {
                while (game.Players[p].Hand.Count < 10)
                {
                    if (game.Make(p, "Crobak") == null) break;
                }
            }
        }

        static int KabrokCost(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player != me.Owner && cdef.Name == "Crobak") return cost + 1;
            return cost;
        }

        static void DwarfrickLost(Game game, Minion me, int player, int n) => game.Buff(me, attack: n, armor: n);

        static void GunkyLost(Game game, Minion me, int player, int n)
        {
            // 1 damage to every enemy minion for each card lost; the cards lost by one draw make one hit: m108 t8,
            // Psychopath Maskemane mills 5 cards, 'takes 5 from Gunky Schnek'. A card returned to a full hand is one hit
            // of 1 (m78 t11, Art of Stuffing)
            game.DealDamageMany(game.Enemies(me.Owner), n, me);
        }

        static void WhisperedCracklerDeath(Game game, Minion me, Source killer)
        {
            game.Summon(me.Owner, "Infantry Whisperers", new Cell(me.Col, me.Row));
        }

        static void BigWhisperedDeath(Game game, Minion me, Source killer)
        {
            game.Summon(me.Owner, "Crossbow Whisperers", new Cell(me.Col, me.Row));
        }

        static int SiloCost(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player == me.Owner && cdef.Tags.Contains("curse")) return 1;
            return cost;
        }

        // m13 t7: Arpagone is played and Sipho becomes Transformed Sipho (5/5), which is defined in IopCraSacrieur.cs
        // together with the way back
        static void Sipho(Game game, Minion me, PlayCtx ctx)
        {
            if (ctx.Player == me.Owner && ctx.Minion != me && ctx.Def.IsMinion && ctx.Def.Tags.Contains("forgotten")) game.Transform(me, "Transformed Sipho", source: me);
        }

        public static CardSet Set()
        {
            var set = new CardSet { Name = "SramSadidaEniripsaEcaflip", Notes = notes };
            set.Cards.AddRange(new[]
            {
                new CardDef("Luvav Slice", 5, 3, 6) { God = "Sram", Rarity = "uncommon", Tags = { "sram" }, OnDamage = Behind },
                new CardDef("Azraoul", 3, 2, 4) { God = "Sram", Tags = { "sram" }, OnDamage = Behind },
                new CardDef("Jypp", 7, 4, 8) { God = "Sram", Rarity = "rare", Tags = { "sram" }, OnDamage = Behind },
                new CardDef("Dandy Lion", 3, 3, 3, 2) { Target = "enemy", TargetFilter = EnemyFilterAt2, OnPlay = DandyLion, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Chafer Gobball", 3, 3, 1) { Rarity = "uncommon", Keywords = { "pile_of_bones" }, Tags = { "chafer" }, OnPlay = ChaferGobball },
                new CardDef("Chafer Lancer", 2, 2, 2) { Keywords = { "pile_of_bones" }, Tags = { "chafer" }, OnPlay = ChaferLancer },
                new CardDef("Parma Knight", 6, 2, 5) { Rarity = "rare", Keywords = { "first_strike" }, OnAnyDeath = Parma },
                new CardDef("Strich", 3, 3, 4) { OnCardPlayed = Strich },
                new CardDef("Lela", 4, 2, 4) { Target = "ally", OnPlay = Lela, Hint = new Hint { NeedsAllies = 1, Order = 60 } },
                new CardDef("Sire Flexington", 7, 4, 4, 2) { Rarity = "krosmic", OnDofusDamage = FlexDofusDamage, Hint = new Hint { Order = 20 } },
                new CardDef("Felinor", 3, 3, 3) { Rarity = "krosmic", OnPlay = Felinor },
                new CardDef("Magmog the Gobbalrog", 8, 5, 6, 2)
                { Rarity = "krosmic", Target = "enemy", OnPlay = Magmog, Hint = new Hint { NeedsEnemies = 1, Hold = 1.0 } },
                new CardDef("Black Gobball", 2, 2, 3),
                new CardDef("Barry", 3, 1, 3) { OnDamage = Barry },
                new CardDef("Scarafly", 1, 2, 1) { Tags = { "scara" }, OnDeath = Scarafly },
                new CardDef("Tripe Soldier", 3, 2, 2) { Range = 3, Rarity = "uncommon", OnAnyDeath = Tripe },
                new CardDef("Puddly", 1, 1, 2) { Range = 2 },
                new CardDef("Amalia#1", 3, 3, 3) { Rarity = "infinite", Tags = { "tofu_brotherhood" }, TargetsFrom = AmaliaDollCells, Puts = true, OnPlay = AmaliaDoll },
                new CardDef("Amalia#2", 4, 4, 4)
                { Rarity = "infinite", Tags = { "tofu_brotherhood" }, TargetsFrom = AmaliaDollCells, Puts = true, TargetRequired = false, OnPlay = Amalia, Hint = new Hint { Order = 15, Mulligan = "keep" } },
                new CardDef("Madoll", 2, 2, 2) { Token = true, OnPlay = MadollPlay, CostAura = MadollCost, OnCardPlayed = MadollCard },
                new CardDef("Yugo#1", 2, 2, 3) { Rarity = "infinite", Tags = { "tofu_brotherhood" }, OnDamage = Yugo },
                new CardDef("Evangelyne#3", 4, 3, 3) { Range = 5, Rarity = "infinite", Tags = { "tofu_brotherhood" }, SelfAura = EvaSelf },
                new CardDef("Flopin", 4, 1, 3) { Range = 3, Rarity = "krosmic", Target = "minion", OnPlay = TwoDamage, Hint = new Hint { Order = 30 } },
                new CardDef("Sellor Noob", 4, 3, 2)
                { God = "Sram", Rarity = "rare", Tags = { "sram" }, Target = "enemy", OnPlay = Sellor, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Master of Shadows", 5) { God = "Sram", Rarity = "uncommon", OnPlay = MasterOfShadows, Hint = new Hint { NeedsAllies = 2, Order = 70 } },
                new CardDef("Grambo Chief", 5, 4, 3) { Rarity = "uncommon", Aura = Grambo, Hint = new Hint { NeedsAllies = 1, Order = 20 } },
                new CardDef("Kamasutar", 4, 4, 6, 2) { Rarity = "krosmic", OnPlay = Kamasutar, Hint = new Hint { Order = 80 } },
                new CardDef("Guy", 4, 4, 2) { Rarity = "krosmic", OnDeath = Guy },
                new CardDef("Schnek", 4, 4, 3) { Rarity = "uncommon", OnPlay = Schnek },
                new CardDef("Treacherous Heroine", 5, 5, 4)
                { God = "Sram", Rarity = "krosmic", Tags = { "sram" }, CostAura = (g, me, p, d, cost) => p != me.Owner && d.Name.StartsWith("Activated ") ? cost + 4 : cost },   // the damage: Rest.Trap
                new CardDef("Seed", 1) { TargetsFrom = SeedCells, Puts = true, Token = true, God = "Sadida", OnPlay = SeedPlay, Hint = new Hint { Order = 40 } },
                new CardDef("Bramble", 2) { Target = "enemy", God = "Sadida", OnPlay = Bramble },
                new CardDef("Aggressive Bramble", 4) { Target = "row", God = "Sadida", OnPlay = AggressiveBramble },
                new CardDef("Bag of Seeds", 0) { God = "Sadida", OnPlay = BagOfSeeds, Hint = new Hint { Order = 5, Mulligan = "keep" } },
                new CardDef("Li Crounch", 2, 2, 2)
                { God = "Sadida", Tags = { "sadida" }, TargetsFrom = OwnSeedCells, OnPlay = LiCrounch, Hint = new Hint { Order = 75 } },
                new CardDef("Sacrificial Doll", 2, 2, 3) { God = "Sadida", Token = true, OnDeath = SacrificialDeath },
                new CardDef("Cammy Kazzy", 3, 2, 3)
                { God = "Sadida", Rarity = "rare", Tags = { "sadida" }, OnCardPlayed = CammyEnter, Hint = new Hint { Order = 85 } },
                new CardDef("Grean Piece", 3, 3, 4) { God = "Sadida", Rarity = "uncommon", Tags = { "sadida" }, OnDamage = GreanDamage },
                new CardDef("Sylvan Power", 7) { God = "Sadida", Rarity = "rare", OnPlay = SylvanPower, Hint = new Hint { NeedsAllies = 2, Order = 70 } },
                new CardDef("Klor Ofil", 1, 2, 1) { God = "Sadida", Tags = { "sadida" }, OnPlay = Klor, Hint = new Hint { Mulligan = "keep", Order = 20 } },
                new CardDef("Canar", 4, 4, 4)
                { God = "Sadida", Rarity = "uncommon", Tags = { "sadida" }, TargetsFrom = OwnSeedCells, OnPlay = Canar, Hint = new Hint { Order = 75 } },
                new CardDef("Inflatable Doll", 3, 2, 3) { God = "Sadida", Token = true, OnEndOfTurn = DollEot },
                new CardDef("Kolo Kolko", 5, 3, 4)
                { God = "Sadida", Rarity = "rare", Tags = { "sadida" }, OnPlay = KoloPlay, OnStartOfTurn = KoloUpdate, OnEndOfTurn = KoloUpdate, OnCardPlayed = KoloCard, OnAnyDamage = KoloAnyDamage },
                new CardDef("Knowledge of Dolls", 7)
                { Target = "enemy", God = "Sadida", Rarity = "krosmic", OnPlay = KnowledgeOfDolls, Hint = new Hint { Hold = 1.0 } },
                new CardDef("Pet Drheller", 3, 2, 2, 2) { Rarity = "uncommon", OnPlay = PetDrheller },
                new CardDef("Glai", 2, 2, 2) { Target = "ally", OnPlay = Glai, Hint = new Hint { Order = 60 } },
                new CardDef("Black Wabbit", 5, 3, 4) { Rarity = "rare", Target = "minion", OnPlay = TwoDamage, Hint = new Hint { Order = 30 } },
                new CardDef("Rouflee", 3, 2, 2) { Rarity = "krosmic", ModifyDamage = RoufleeModify },
                new CardDef("Priestess of the Hairdo", 3, 2, 3)
                { Rarity = "rare", Target = "ally", OnPlay = Priestess, Hint = new Hint { NeedsAllies = 1, Order = 60 } },
                new CardDef("Pollination", 7) { God = "Sadida", Rarity = "krosmic", OnPlay = Pollination, Hint = new Hint { NeedsEnemies = 3 } },
                new CardDef("Az", 6, 2, 3) { Rarity = "krosmic", Aura = Az, Hint = new Hint { NeedsAllies = 1, Order = 20 } },
                new CardDef("Prancing Chimera", 2, 1, 1, 2) { Rarity = "uncommon", OnCardPlayed = Chimera },
                new CardDef("Kerub the Nunchakuer", 4, 4, 4) { Rarity = "infinite", OnAnyDeath = KerubN },
                new CardDef("Marline#1", 2, 1, 2) { Rarity = "infinite", Target = "enemy", TargetFilter = At2OrLess, OnPlay = Marline },
                new CardDef("Lynn Denn", 4, 5, 4)
                { God = "Sadida", Rarity = "uncommon", Tags = { "sadida" }, OnPlay = LynnDenn, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Sap Soul", 5, 5, 4) { God = "Sadida", Rarity = "rare", Tags = { "sadida" }, OnPlay = SapSoul },
                new CardDef("Luke O'Cyte", 3, 3, 5)
                { God = "Eniripsa", Rarity = "rare", Tags = { "eniripsa" }, OnPlay = SelfThree, OnEndOfTurn = LukeEot, Hint = new Hint { Mulligan = "keep" } },
                new CardDef("Cheerful Peacemaker", 5, 3, 4)
                { God = "Eniripsa", Rarity = "rare", Tags = { "eniripsa" }, OnAnyHeal = PeacemakerHeal, Hint = new Hint { Order = 15, Value = PeacemakerHint } },
                new CardDef("Dozeless Acid", 6, 3, 6) { God = "Eniripsa", Rarity = "rare", Tags = { "eniripsa" }, Target = "minion", OnPlay = Dozeless },
                new CardDef("Equality", 3) { God = "Eniripsa", Rarity = "rare", OnPlay = Equality, Hint = new Hint { NeedsEnemies = 2 } },
                new CardDef("Crackler", 4, 3, 4, 2) { Resistance = 1, Tags = { "crackler" } },
                new CardDef("Crackrock", 3, 2, 3, 2) { Resistance = 1, Tags = { "crackler" } },
                new CardDef("Whispered Crackrock", 4, 3, 3, 2) { Resistance = 1, Rarity = "rare", Tags = { "crackler" }, OnDeath = WhisperedDeath },
                new CardDef("Standard-Bearing Whisperers", 2, 1, 2) { Rarity = "uncommon", Aura = WhisperersAura, Hint = new Hint { NeedsAllies = 1 } },
                new CardDef("Golden Crackrock", 4, 4, 4, 2)
                { Resistance = 1, Rarity = "krosmic", Tags = { "crackler" }, Aura = GoldenCrAura, Hint = new Hint { Order = 20 } },
                new CardDef("Magmatic Crackrock", 5, 4, 3, 2) { Resistance = 1, Rarity = "uncommon", Tags = { "crackler" }, OnDamage = Magmatic },
                new CardDef("Evil Dandelion", 4, 2, 4, 2) { Rarity = "uncommon", OnDamage = EvilDandelion },
                new CardDef("Downy Dandelion", 1, 2, 1, 2) { Token = true },
                new CardDef("Dargon", 4, 3, 5, 2) { God = "Eniripsa", Rarity = "uncommon", Tags = { "eniripsa" }, SeesFallen = true, OnAnyHeal = DargonHeal },
                new CardDef("Alaregix", 3, 1, 5) { God = "Eniripsa", Rarity = "uncommon", Tags = { "eniripsa" }, OnStartOfTurn = Alaregix },
                new CardDef("Abraxane", 1, 1, 2) { God = "Eniripsa", Tags = { "eniripsa" }, Target = "ally", OnPlay = Abraxane, Hint = new Hint { Order = 60 } },
                new CardDef("Renewing Word", 5) { God = "Eniripsa", Rarity = "uncommon", OnPlay = RenewingWord, Hint = new Hint { NeedsAllies = 2, Order = 70 } },
                new CardDef("Corrupted Healer", 4, 4, 8, 2)
                { God = "Eniripsa", Rarity = "uncommon", Tags = { "eniripsa" }, Keywords = { "necro" }, OnPlay = SelfThree },
                new CardDef("Matthew Osh", 5, 2, 4) { God = "Eniripsa", Rarity = "uncommon", Tags = { "eniripsa" }, OnAfterWalk = Matthew },
                new CardDef("Transformatosis", 8) { Target = "enemy", God = "Eniripsa", Rarity = "krosmic", OnPlay = Transformatosis, Hint = new Hint { Hold = 1.0 } },
                new CardDef("Coney", 2, 2, 1) { Token = true, OnAfterWalk = Coney },
                new CardDef("Heartwarming", 2) { God = "Eniripsa", Rarity = "rare", OnPlay = Heartwarming, Hint = new Hint { Order = 65 } },
                new CardDef("Saizan Zen", 2, 2, 2)
                { God = "Eniripsa", Rarity = "uncommon", Tags = { "eniripsa" }, Target = "ally", OnPlay = Saizan, Hint = new Hint { NeedsAllies = 1, Order = 60 } },
                new CardDef("Infected Flask", 4) { Target = "minion", God = "Eniripsa", Rarity = "rare", OnPlay = InfectedFlask, Hint = new Hint { NeedsAllies = 1 } },
                new CardDef("Angela", 5, 3, 5) { God = "Eniripsa", Rarity = "uncommon", Tags = { "eniripsa" }, OnCardPlayed = Angela },
                new CardDef("Julith Jurgen#3", 5, 4, 6) { Rarity = "infinite", OnDofusDamage = JulithDofus },
                new CardDef("Julith Jurgen#2", 5, 4, 5) { Rarity = "infinite", OnDeath = Julith },
                new CardDef("Incision", 5) { TargetsFrom = IncisionTargets, God = "Eniripsa", OnPlay = Incision, Hint = new Hint { NeedsEnemies = 2 } },
                new CardDef("Bellaphone", 4, 1, 3) { Rarity = "krosmic", OnDeath = Bellaphone, Hint = new Hint { Order = 60 } },
                new CardDef("Pain Flask", 2) { Target = "minion", God = "Eniripsa", OnPlay = TwoDamage },
                new CardDef("Bakara#3", 6, 2, 4) { Rarity = "infinite", OnPlay = Bakara },
                new CardDef("Malb Aroma", 2, 2, 2) { God = "Eniripsa", Tags = { "eniripsa" }, OnPlay = DrawOne },
                new CardDef("Qilby#2", 5, 4, 6) { Rarity = "infinite", OnKill = Qilby },
                new CardDef("Qilby#3", 7, 6, 7) { Rarity = "infinite", OnKill = Qilby },
                new CardDef("Lou#2", 1, 1, 2) { Rarity = "infinite", TargetsFrom = AllPrisms, TargetRequired = false, OnPlay = Lou },
                new CardDef("Lou#3", 1, 1, 2) { Rarity = "infinite", OnPlay = LouAll },
                new CardDef("Goud Drawr", 4, 4, 5) { God = "Ecaflip", Tags = { "ecaflip" }, OnPlay = GoudDrawr },
                new CardDef("Meowxchange", 0) { God = "Ecaflip", OnPlay = StealSpell, Hint = new Hint { Order = 10, HandValue = -0.5 } },
                new CardDef("Ecaflip Roulette", 3) { Target = "ally", God = "Ecaflip", OnPlay = Roulette, Hint = new Hint { Random = true } },
                new CardDef("Bankruptcy", 6)
                { Target = "enemy", God = "Ecaflip", Rarity = "uncommon", OnPlay = Bankruptcy, Hint = new Hint { NeedsEnemies = 2, TargetValue = BankruptcyHint } },
                new CardDef("Corrupted Young Drheller", 3, 2, 1) { Rarity = "rare", OnDeath = CydDeath },
                new CardDef("Decepticod", 3, 5, 5) { Rarity = "krosmic", Tags = { "vigilante" }, OnDamage = Decepticod, Hint = new Hint { Mulligan = "keep" } },
                new CardDef("Drheller", 4, 5, 5, 2) { OnDeath = DrhellerDeath },
                new CardDef("Royal Moogrr", 6, 3, 6) { Rarity = "uncommon", OnPlay = Moogrr, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Karla Blondie", 4, 1, 5)
                { God = "Ecaflip", Rarity = "uncommon", Tags = { "ecaflip" }, OnPlay = Karla, Hint = new Hint { Random = true } },
                new CardDef("Toxine#3", 5, 3, 3) { Rarity = "infinite", Tags = { "forgotten" }, OnPlay = Toxine, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Oropo#1", 2, 3, 2) { Rarity = "infinite", Tags = { "forgotten" }, OnDeath = OropoDeath },
                new CardDef("Sipho", 3, 3, 3)
                { Rarity = "krosmic", Tags = { "forgotten" }, OnCardPlayed = Sipho },
                new CardDef("Master Shhhudoku", 4, 2, 3) { Rarity = "rare", Target = "ally", OnPlay = Shhhudoku, Hint = new Hint { NeedsAllies = 1, Order = 60 } },
                new CardDef("Black Widow", 8, 5, 5) { Rarity = "krosmic", OnPlay = BlackWidow, Hint = new Hint { NeedsEnemies = 2, Value = BlackWidowHint } },
                new CardDef("Khan Karkass#1", 2, 2, 1) { Rarity = "infinite", OnPlay = Khan, Hint = new Hint { Order = 15 } },
                new CardDef("Fan", 0, 2, 1) { Token = true, OnPlay = Fan },
                new CardDef("Boowerewolf", 7, 6, 6) { Rarity = "rare", OnKill = Boowerewolf },
                new CardDef("Kerub the Broker", 3, 3, 3) { Rarity = "infinite", Target = "enemy_dofus", TargetRequired = false, OnPlay = KerubBroker },
                new CardDef("All or Nothing", 2) { God = "Ecaflip", OnPlay = AllOrNothing, Hint = new Hint { Random = true, NeedsAllies = 2 } },
                new CardDef("Miranda", 5, 3, 3) { Rarity = "krosmic", OnPlay = Miranda, OnLeave = MirandaLeaves, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Frying Pan", 2) { Target = "minion", Token = true, OnPlay = ThreeDamage, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Black Tofu", 2, 2, 2) { Tags = { "tofu" }, OnPlay = BlackTofu },
                new CardDef("Enraged Tofu", 3, 3, 2) { Tags = { "tofu" }, OnPlay = EnragedTofu, Hint = new Hint { Order = 70 } },
                new CardDef("Dominant Tofu", 4, 3, 6, 2) { Tags = { "tofu" }, OnPlay = DominantTofu, Hint = new Hint { Order = 70 } },
                new CardDef("Baby Tofu", 1, 2, 1) { Tags = { "tofu" }, OnDeath = BabyTofuDeath },
                new CardDef("Male Tofu", 3, 4, 3) { Tags = { "tofu" } },
                new CardDef("Tofukaz", 3, 1, 3) { Rarity = "uncommon", Tags = { "tofu" }, OnAnyDeath = TofukazDeath },
                new CardDef("Vampyro#3", 9, 5, 4) { Rarity = "infinite", Tags = { "horde" }, OnPlay = Vampyro, Hint = new Hint { Order = 20 } },
                new CardDef("Gaston Bo", 3, 4, 3) { God = "Sram", Rarity = "rare", Tags = { "sram" }, Keywords = { "piercing" } },
                new CardDef("Grieving Executor", 4, 3, 5) { God = "Sram", Rarity = "rare", Tags = { "sram" }, SelfAura = GrievingSelf },
                new CardDef("Beelzebug", 5, 3, 6) { Rarity = "krosmic", Tags = { "vigilante" }, OnPlay = Beelzebug },
                new CardDef("Skale", 5, 4, 5) { Rarity = "krosmic", Tags = { "vigilante" }, SelfAura = SkaleSelf },
                new CardDef("Krobax", 5, 4, 5) { Rarity = "krosmic", Tags = { "vigilante" }, SelfAura = KrobaxSelf },
                new CardDef("Weakening", 1) { Banishes = 1, Target = "minion", God = "Sram", Rarity = "rare", OnPlay = Weakening },
                new CardDef("Parched", 2) { Banishes = 4, Target = "minion", God = "Sram", Rarity = "uncommon", OnPlay = Parched },
                new CardDef("Deviousness", 1) { Banishes = 3, Target = "minion", God = "Sram", OnPlay = Deviousness },
                new CardDef("Second Wind", 2) { God = "Sram", OnPlay = SecondWind },
                new CardDef("Sufod", 2, 2, 3) { God = "Sram", Tags = { "sram" }, OnPlay = Sufod },
                new CardDef("Funereal Initiate", 4, 3, 3) { God = "Sram", Rarity = "uncommon", Tags = { "sram" }, Keywords = { "necro" }, OnPlay = Funereal },
                new CardDef("Spectral Duelist", 6, 3, 4) { God = "Sram", Rarity = "rare", Tags = { "sram" }, Keywords = { "necro" }, OnPlay = SpectralDuelist },
                new CardDef("Scaralady", 3, 3, 1) { Rarity = "uncommon", Tags = { "scara" }, OnEndOfTurn = Scaralady },
                new CardDef("Celestial Scaraleaf", 6, 6, 3) { Rarity = "krosmic", Tags = { "scara" }, OnEndOfTurn = Scaraleaf },
                new CardDef("Botany", 2) { TargetsFrom = OwnSeedCells, God = "Sadida", OnPlay = Botany },
                new CardDef("Tree", 2, 0, 8, 0) { Keywords = { "wall" }, Token = true, OnStartOfTurn = TreeStart },
                new CardDef("Gangreed", 3) { Target = "minion", God = "Sadida", Rarity = "uncommon", OnPlay = Gangreed, OnCarrierMoved = GangreedMove },
                new CardDef("Manifold Bramble", 3) { TargetsFrom = BoardCells, God = "Sadida", Rarity = "rare", OnPlay = Manifold },
                new CardDef("Moloch", 3, 1, 3) { Rarity = "rare", TargetsFrom = MolochTargets, OnPlay = Moloch },
                new CardDef("Natural Uprising", 1) { God = "Sadida", Rarity = "rare", OnPlay = NaturalUprising },
                new CardDef("Wild Whispers", 3) { God = "Sadida", Rarity = "uncommon", OnPlay = WildWhispers },
                new CardDef("Sylvine Graswyld", 7, 5, 7) { God = "Sadida", Rarity = "krosmic", Tags = { "sadida" }, OnPlay = Sylvine },
                new CardDef("Elmer", 2, 1, 2) { God = "Sadida", Rarity = "rare", Tags = { "sadida" }, OnEndOfTurn = Elmer },
                new CardDef("Necrom Answer", 6, 3, 6) { God = "Sadida", Rarity = "krosmic", Tags = { "sadida" }, OnAnyDeath = Necrom },
                new CardDef("Fertilizer", 2) { God = "Sadida", OnPlay = Fertilizer },
                new CardDef("Seeden Impulse", 5) { God = "Sadida", Rarity = "rare", OnPlay = SeedenImpulse },
                new CardDef("Sacrificial Seeds", 4) { God = "Sadida", Rarity = "uncommon", OnPlay = SacrificialSeeds },
                new CardDef("Earthquake", 6) { TargetsFrom = BoardCells, God = "Sadida", Rarity = "uncommon", OnPlay = Earthquake },
                new CardDef("Art of Stuffing", 10) { God = "Sadida", Rarity = "uncommon", OnPlay = ArtOfStuffing },
                new CardDef("Grainule", 3) { Target = "minion", God = "Sadida", Rarity = "uncommon", OnPlay = Grainule },
                new CardDef("Chestnutter Hero", 5, 4, 6) { God = "Sadida", Rarity = "krosmic", Tags = { "sadida" }, OnPlay = Chestnutter },
                new CardDef("Larch", 4, 3, 5) { God = "Sadida", Rarity = "uncommon", Tags = { "sadida" }, OnPlay = Larch },
                new CardDef("Sylvan Prowler", 6, 4, 5, 2) { God = "Sadida", Rarity = "uncommon", Tags = { "sadida" }, Keywords = { "necro" }, OnPlay = Prowler },
                new CardDef("Water Lily", 3, 4, 3) { God = "Sadida", Rarity = "uncommon", Tags = { "sadida" }, SeesFallen = true, OnAnyDeath = WaterLily },
                new CardDef("Rooted", 2) { Target = "minion", God = "Sadida", OnPlay = Rooted },
                new CardDef("Don Puffnando", 4, 3, 2) { Range = 3, Rarity = "rare", TargetsFrom = PuffnandoTargets, OnPlay = Puffnando },
                new CardDef("Echo#1", 4, 2, 4) { Rarity = "infinite", ActsFirst = true, Aura = EchoAura },
                new CardDef("Royal Crackler", 5, 4, 4, 2) { Resistance = 1, Rarity = "rare", Tags = { "crackler" }, Aura = RoyalCrackler },
                new CardDef("Lethargy Flask", 2) { Target = "minion", God = "Eniripsa", OnPlay = Lethargy },
                new CardDef("Fear Flask", 3) { Target = "minion", God = "Eniripsa", Rarity = "uncommon", OnPlay = FearFlask },
                new CardDef("Purple Larva", 1, 1, 1, 2) { Tags = { "larva" }, Target = "minion", OnPlay = PurpleLarva },
                new CardDef("Green Piwi", 3, 3, 2, 4) { Tags = { "piwi" }, OnPlay = GreenPiwi },
                new CardDef("Necrotized Apostle", 6, 4, 5, 2) { God = "Eniripsa", Rarity = "rare", Tags = { "eniripsa" }, Keywords = { "necro" }, OnPlay = Apostle },
                new CardDef("Malox Makugen", 7, 3, 6) { God = "Eniripsa", Rarity = "krosmic", Tags = { "eniripsa" }, OnAnyHeal = MaloxHeal },
                new CardDef("Empathy", 2) { Target = "minion", TargetFilter = Injured, God = "Eniripsa", OnPlay = Empathy },
                new CardDef("Protective Word", 1) { TargetsFrom = BoardCells, God = "Eniripsa", Rarity = "uncommon", OnPlay = ProtectiveWord },
                new CardDef("Justice#1", 3, 2, 5) { Rarity = "infinite", Target = "minion", OnPlay = JusticeSilence },
                new CardDef("Justice#3", 5, 3, 4) { Rarity = "infinite", Target = "minion", OnPlay = JusticeCharge },
                new CardDef("Soothing Hero", 5, 4, 5) { God = "Eniripsa", Rarity = "krosmic", Tags = { "eniripsa" }, Target = "minion", OnPlay = Soothing },
                new CardDef("Psykosis Flask", 6)
                { Target = "enemy", TargetFilter = PsykosisFilter, God = "Eniripsa", Rarity = "rare", OnPlay = Psykosis, OnCarrierTurnEnd = PsykosisEnd },
                new CardDef("Ace in the Hole", 5) { Target = "minion", God = "Ecaflip", Rarity = "rare", OnPlay = ThreeDamage, OnHandThrow = AceThrow },
                new CardDef("Sharp Sentinel", 3, 2, 3) { God = "Ecaflip", Rarity = "rare", Tags = { "ecaflip" }, OnThrow = SentinelThrow },
                new CardDef("Takana", 3, 3, 1) { God = "Ecaflip", Rarity = "uncommon", Tags = { "ecaflip" }, OnPlay = Takana, Hint = new Hint { Random = true } },
                new CardDef("Kabrok#2", 5, 4, 4) { Rarity = "infinite", OnPlay = Kabrok, CostAura = KabrokCost },
                new CardDef("Saint Dwarfrick", 3, 3, 3) { Rarity = "rare", OnCardLost = DwarfrickLost },
                new CardDef("Gunky Schnek", 3, 3, 2, 2) { Rarity = "rare", OnCardLost = GunkyLost },
                new CardDef("Whispered Crackler", 7, 5, 4, 2) { Resistance = 1, Rarity = "uncommon", Tags = { "crackler" }, OnDeath = WhisperedCracklerDeath },
                new CardDef("Big Whispered Crackler", 8, 4, 5, 2) { Range = 2, Resistance = 1, Rarity = "rare", Tags = { "crackler" }, OnDeath = BigWhisperedDeath },
                new CardDef("Crossbow Whisperers", 3, 2, 3) { Range = 2, Rarity = "uncommon" },
                new CardDef("Silo", 3, 3, 2, 0) { Keywords = { "wall" }, CostAura = SiloCost },
            });
            set.Objects["Seed"] = SeedEnter;
            return set;
        }

        static readonly string[] notes =
        {
            "Targets: APPEARANCE buffs and heals written 'a Minion' may only target an allied minion (Lela, Glai, Priestess of the Hairdo, Abraxane, Saizan Zen, Master Shhhudoku, Ecaflip Roulette); debuffs and removal written 'a Minion' may only target an enemy minion (Dandy Lion, Grinch, Sellor Noob, Magmog, Knowledge of Dolls, Transformatosis, Bramble).",
            "Healing: 'whenever an allied Minion is healed' (Cheerful Peacemaker, Dargon) uses the engine's heal hook, so any game.heal counts. A heal on a minion at full life is not a heal. One trigger per healed minion, as in match 16.",
            "Luvav Slice, Azraoul, Jypp: after suffering damage from an adjacent enemy minion on their row and surviving, they jump to the cell behind that minion (also when it died in that fight, m02 t5) if the cell is free and on the board (never onto the Dofus column). When they were the attacker their walk ends there.",
            "Sire Flexington: each time one of his owner's Dofus suffers damage the enemy Dofus of the same row takes the same amount at once (engine hook on Dofus damage). Damage reflected by an enemy Sire Flexington is not reflected back.",
            "Master of Shadows: +2 AT is permanent (the text gives no duration; match 06 only shows the turn it was cast). Untargetable is permanent too.",
            "Ranges are not in cards.json; they are read from the raw events ('range max'): Flopin 3, Puddly 2, Tripe Soldier 3 and +1 whenever an enemy minion dies (m06 t3), Evangelyne 5 (7 with another Brotherhood of the Tofu ally: Amalia, Yugo; an engine self-aura). Which of the two non-piercing Evangelynes the opponents of m06 and m12 played (+2 range or +2 AT with a Brotherhood ally) is not shown: no such ally was in play; the +2 range one is used.",
            "Strich changes row once for each enemy minion played from hand, not for minions summoned by an effect (m02 t7, m14 t3, m14 t5); the row is random when both neighbours are free.",
            "Sellor Noob: damage equal to the target's life minus 1, past armor, as the log prints it (m06 t9). Whether armor would absorb it is not shown.",
            "Resistance is not in cards.json: 1 for Crackler, Crackrock, Whispered, Golden and Magmatic Crackrock (Crackler took 3 from a 4 AT Maine Goon in match 11).",
            "Golden Crackrock: an aura, +1 resistance to the other allied Cracklers while he is in play and not silenced.",
            "Amalia#2: the 4 AP 4/4 version that summons a Madoll (m05). 'Amalia#1' is the 3 AP 3/3 one that summons an Inflatable Doll (m06 t4; the Amalia of m23 has 3 AT too): the player chooses the Doll's cell in his summoning zone (the raw play events carry it: m06 Amalia 1,0, Doll 1,4). The Madoll of the 4 AP one arrives on a random free cell of that zone (m05 does not show a choice). Madoll: 2/2 token; 'the next card you play costs 1 AP less' is a cost aura that ends with the next card its owner plays (this is why Bramble cost 1 AP in m05).",
            "Seed: put for 1 AP on a free cell of the owner's half; +1 AR to an allied minion arriving on it, 1 damage to an enemy one; then it is removed. A prism on its cell is destroyed (m41 t5). Seeds wait in the seed reserve, beside the hand: 10 at most (the most ever recorded; more are lost here, which no match shows). Each costs 1 AP to plant, cost changes for the next card included (Madoll). Cards that count the hand do not count them.",
            "Bramble: 2 damage to an enemy minion. Aggressive Bramble: 3 damage to the enemy minions of a row. Incision: 3 damage to the enemy minions of a COLUMN ('a line', m11 t14); the target is any enemy minion of that column. Pollination: 3 damage to all enemy minions. Pain Flask: 2 damage, Frying Pan: 3 damage. Bankruptcy: 3 damage. Sacrificial Doll: 1 damage. Cammy Kazzy: 4 and 2. Values read from the logs.",
            "Knowledge of Dolls: the enemy minion leaves the board without dying and an allied Seed is put on its cell. Canar and Li Crounch: the player picks which of his Seeds becomes the doll (m38 t3, t9); played with no Seed in play they do nothing. The doll does not walk on the turn it appears.",
            "Cammy Kazzy: fires once, for the first enemy minion played from hand after she arrived (the text says 'the next'; m38 t4 shows one trigger and she dies the same turn).",
            "Kolo Kolko: first strike and untargetable are set or removed the moment one of his owner's Seeds appears or goes (Seed card, Pollination, Knowledge of Dolls, a minion taking the Seed, Canar, Li Crounch), and again at his other hooks.",
            "Tofus (tag 'tofu'): Black, Enraged, Dominant, Baby, Male Tofu and Tofukaz. Tofoone (candidates.py) is not tagged: no log shows whether it counts. Enraged Tofu and Dominant Tofu count the OTHER allied Tofus (m39 t3: 1 cell with one Black Tofu; t4: +2 with two). Baby Tofu is the 1 AP 2/1 'DEATH: your Tofus charge 1 cell' card (cards.json id 531), not the 1/1 of the tutorial. Its charge is in walk order and fights or hits the Dofus like any charge (m39 t6). Vampyro: the 9 AP version, every card of the deck and of the hand (m55 t9) costs 1 less for the rest of the match ('until they are discarded' is not tracked).",
            "Rouflee: every hit on him is cut to 1 before it is dealt (engine damage modifier).",
            "Marline#1: the 2 AP 1/2 version of match 16 (an enemy minion with 2 AT or less). She and her target trade cells and sides. The minion she takes may walk this turn if it was already in play. Plain 'Marline' (6 AP, 5 AT or less; matches 12 and 30) is defined in opp_iop_cra_sacrier.py. 'Bakara#3' is the 6 AP version of match 16 (last 2 spells of the own discard pile); plain 'Bakara' (5 AP) is in that file too.",
            "Infected Flask: needs two targets and the log names one; here the target is one enemy minion and it trades AT with the allied minion that has the lowest AT, on the target's row when several have it (m11 t5).",
            "Tikoko: +1 AT to the allied minions of its row, itself included.",
            "Bellaphone: the minion that killed it goes to the hand of Bellaphone's owner, even one that would die in the same fight.",
            "Qilby#2: the 5 AP 4/6 version (m16) and 'Qilby#3', 7 AP 6/7 (m31 t14); the killed minion's card is added to Qilby's owner's hand (the minion still dies: DEATH effects fire). The logs do not confirm the card: in m16 t18 Qilby kills Meethaine and neither the raw events nor the hand count of the next turn show a card arriving.",
            "Standard-Bearing Whisperers (from Whispered Crackrock): 1/2, +1 AT to the other allied minions.",
            "Dozeless Acid: any minion; its base AT becomes its current life.",
            "Equality: base AT of every minion becomes 1; auras still add to it.",
            "Guy: on death the Dofus of each player are shuffled among the rows (life, real/fake and revealed state travel with the Dofus).",
            "Felinor: a two-sided die, 1 = Ecaflip Die, 2 = Loaded Die (m04 t4: 'dice: 1 (Felinor)', an Ecaflip Die is played on t5; the 2 was never seen). Loaded Die itself is defined in the candidates file.",
            "Goud Drawr, Meowxchange, Corrupted Young Drheller: the card is taken from the top of the opponent's deck and a fresh copy goes to the hand (lost if the hand is full).",
            "All or Nothing: a two-sided die as in the log, 1 = charge 2 cells (m31 t13, played after Cheating), 2 = move back; Cheating (candidates file) forces the charge. Dice (Ecaflip Roulette, Karla Blondie) use game.roll_die, so Crook Die of the candidates file applies to them.",
            "Bankruptcy: 'family' = minions with the same card name as the target or sharing a tag with it (god tags, 'junk', 'curse', 'example' left out), on both sides.",
            "Royal Moogrr and Fan: 'charges' = charges its MP. All or Nothing: 'move back' = pushed 2 cells.",
            "Black Widow: 'your side' = the 4 columns of her owner's half; the other minions there of both players return to their owners' hands, walls excepted (m08 t11: the opponent's own Eliacube on 2,0 stays; the one play in the logs).",
            "Miranda: the minions she took go back when she dies (m94 t5); when she leaves the board without dying (returned to a hand, transformed) they stay (not seen).",
            "Toxine#3: the 'destroys rare Minions' version (cards.json id 800; m08 t8), both sides, herself excluded. The rarity is the one of the card definition.",
            "Oropo#1: the 2 AP 3/2 version; on death the first Brotherhood of the Forgotten card from the top of the deck goes to the hand. Sipho: a 3/3 with no effect. Bump: +2 AR to the other allied minions.",
            "Kerub the Broker: removes the prism of the enemy summoning column on his row and reveals a random unrevealed enemy Dofus.",
            "Lou#2: the 'Collect a prism' version (cards.json id 343; m16 t19). The player's choice of prism is not modelled: his row on the owner's column, else his row on the enemy column, else the first one left. 'Lou#3' is the version that makes every prism come back.",
            "Black Gobball (from Magmog) stays with the owner of the transformed minion, as in match 04.",
            "Sap Soul: the first spell from the top of the deck whose printed cost is 3.",
            "Bakara#2: the last 2 spells of the discard pile return to the hand (tokens never reach the discard pile).",
            "Julith Jurgen#3: the 5 AP 4/6 version of m11 (cards.json id 431): 1 damage to enemy minions whenever a Dofus of her owner suffers damage, from any source. 'Julith Jurgen#2' is the 4/5 that returns to the hand; the 3 AP one is not defined.",
            "Vigilante family: no data file lists it. Beelzebug, Skale, Krobax (name of the family in their texts) and Decepticod carry the tag 'vigilante'; Decepticod because Beelzebug gave +3 reserve with only Decepticod and Grieving Executor in play (m95 t5). Grieving Executor is not tagged (internal name paladir_sram).",
            "Grieving Executor: 'your side' = the 4 columns of his owner's half (m95).",
            "Sufod: 'the first Sram' = the first card whose god is Sram. Funereal Initiate: a 'trap' is a card tagged 'trap' or named '... Trap'. Neither is checked by a log.",
            "Larch: +1 AT per allied Seed on the ground when he appears, for good; Seeds in the reserve do not count, nor one he lands on, which he has just taken. Not in any recorded match: written from the card alone.",
            "Sylvan Prowler: the 3 Seeds go on the column in front of him, on his row and the two rows next to it, free cells only (m103 t13, m114 t7, m114 t10).",
            "Seeden Impulse, Sacrificial Seeds: the Seeds are turned from the highest column and row down (m71 t8, m103 t14).",
            "Earthquake: the 8 cells around the targeted cell, not the cell itself (m78 t13). Protective Word: the targeted cell and the 8 around it (m91 t16).",
            "Art of Stuffing: every minion but walls, by column then row (m66 t12, m78 t11, m112 t19).",
            "Moloch: the sacrifice is the player's choice; with no choice given it sacrifices nobody (m66 t16).",
            "Don Puffnando: any prism of either side, the player's choice (m66 t10); by default the first enemy one.",
            "Gangreed: 1 damage per cell for each move of the minion (walk, charge, push), no source (m78 t3, t4). Psykosis Flask: an enemy minion with 3 AT or less (cards.json says 'with 3 AT'); it walks for its new owner that turn and goes back at the end of the walk (m99 t10).",
            "Malox Makugen: 1 damage per minion really healed (a minion at full life does not count, m91 t16).",
            "Gunky Schnek, Saint Dwarfrick: the cards lost by one draw (Psychopath Maskemane, Schnek) count as one event of n cards (m108 t8: one hit of 5).",
            "Ace in the Hole, Sharp Sentinel: every die or coin thrown by their owner, from any card (Remus, Takana; m74 t3 to t7).",
            "Crossbow Whisperers: range 3 from its name (no log shows it shoot). Silo: Curses cost 1 (never seen in a log).",
            "Kabrok#2: the owner's hand is filled first, then the opponent's (m79 t10).",
            "Spectral Duelist: 'outnumbered' = fewer allied minions than enemy ones; the minions with 2 life or less of both sides are destroyed (m119 t6).",
        };
    }
}
