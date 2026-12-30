#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Cards
{
    static class IopCraSacrieur
    {
        static readonly Action<Game, PlayCtx> Compulsion = BuffTarget(attack: 2, life: 2);
        static readonly Action<Game, PlayCtx> Plus2At = BuffTarget(attack: 2);
        static readonly Action<Game, PlayCtx> Plus3At = BuffTarget(attack: 3);
        static readonly Action<Game, PlayCtx> Hit1 = HitTarget(1, "?");
        static readonly Action<Game, PlayCtx> Explosive = HitTarget(4, "Explosive Arrow");
        static readonly string[] CraRace = { "Flopin" };

        static void Stun(Game game, Minion m)
        {
            if (m == null || !m.OnBoard) return;
            // skips its owner's next walk (engine)
            game.Stun(m, 1);
        }

        // Repel several minions, the ones closest to their own Dofus first.
        static void PushAll(Game game, IEnumerable<Minion> minions, int n)
        {
            foreach (var m in minions.OrderBy(o => Math.Abs(o.Col - Game.DofusCol(o.Owner))).ToList())
            {
                if (m.Alive) game.Push(m, n);
            }
        }

        static List<Minion> OppHalf(Game game, int player)
        {
            var cols = player == 0 ? Enumerable.Range(5, 4).ToHashSet() : Enumerable.Range(1, 4).ToHashSet();
            return game.Minions.Where(m => cols.Contains(m.Col)).ToList();
        }

        static bool IsRanged(Game game, Minion m) => game.RangeOf(m) >= 2;

        static bool Injured(Game game, int player, Minion m) => m.Life < m.MaxLife;

        static void ChargeMp(Game game, PlayCtx ctx)
        {
            var m = ctx.Minion;
            // m54 t11: a Poo played while Toothy Arachnee makes every minion irremovable does not charge (it stays on
            // 8,1 and walks no cell; raw events: "property 36 applied", no move)
            if (m != null && m.Alive && !game.HasKw(m, "irremovable")) game.Charge(m, game.MpOf(m));
        }

        static Action<Game, PlayCtx> BuffTarget(int attack = 0, int life = 0, int mp = 0)
        {
            return (game, ctx) =>
            {
                if (ctx.Target != null) game.Buff(ctx.Target, attack: attack, armor: life, mp: mp);
            };
        }

        static Action<Game, PlayCtx> HitTarget(int amount, string name)
        {
            return (game, ctx) =>
            {
                if (ctx.Target != null) game.DealDamage(ctx.Target, amount, ctx.Minion != null ? ctx.Minion : name);
            };
        }

        static void Grinch(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Silence(ctx.Target);
        }

        static void BlueLarva(Game game, PlayCtx ctx)
        {
            game.Draw(1 - ctx.Player, 1);
            game.Draw(ctx.Player, 1);
        }

        static void DrhellerDeath(Game game, Minion me, Source killer) => game.Draw(me.Owner, 1);

        static int ArpagoneCost(Game game, int player, int cost) => cost - game.Enemies(player).Count;

        static Bonus PooSelf(Game game, Minion me)
        {
            // resistance 2 for as long as another allied Forgotten is in play: m13 t9, the resistance Poo got when it
            // appeared is gone once Arpagone has died, and m13 t10 it takes 1 damage
            foreach (var o in game.Minions)
            {
                if (o != me && o.Owner == me.Owner && o.Alive && game.HasTag(o, "forgotten")) return new Bonus { Resistance = 2 };
            }
            return null;
        }

        static void NunHandDeath(Game game, int player, Card card, Minion dead)
        {
            // while in hand: 1 AP less for each minion that dies
            card.CostDelta--;
        }

        static void LootDeath(Game game, Minion me, Source killer)
        {
            game.PlaceObject(new Cell(Game.SummonCol(me.Owner), me.Row), "Loot", me.Owner);
        }

        static void AntiqueDraw(Game game, PlayCtx ctx)
        {
            foreach (var c in game.Draw(ctx.Player, 1)) c.CostDelta--;
        }

        static void StunTarget(Game game, PlayCtx ctx) => Stun(game, ctx.Target);

        static void Kokoko(Game game, PlayCtx ctx)
        {
            // m13 t3: a Scareguts (WALL) and a minion with its back to its Dofus did not move; the engine never repels a
            // wall
            PushAll(game, game.Enemies(ctx.Player), 1);
        }

        static Bonus SharkieSelf(Game game, Minion me)
        {
            foreach (var o in game.Minions)
            {
                if (o != me && o.Life < o.MaxLife) return new Bonus { Attack = 1 };
            }
            return null;
        }

        static List<Target> Columns(Game game, int player) => Enumerable.Range(1, 8).Select(c => Target.At(c, 0)).ToList();

        static void Tikoko(Game game, PlayCtx ctx)
        {
            // "a line" is a column the player chooses: m35 t3 column 1 (Tikoko itself and a Young Drheller), m43 t5
            // column 4 (Klassy Tom alone; Tikoko on 1,3 and Evangelyne on 1,4 got nothing), m43 t8 column 7 (an older
            // Tikoko and Piggy Bank)
            if (ctx.TargetCell.IsNone) return;
            foreach (var m in game.Minions.ToList())
            {
                if (m.Col == ctx.TargetCell.Col && m.Alive) game.Buff(m, attack: 1);
            }
        }

        static void Mishell(Game game, PlayCtx ctx) => game.TakeFromDeck(ctx.Player, d => d.IsMinion && d.Cost == 4);

        static void Cowardly(Game game, PlayCtx ctx)
        {
            for (int i = 0; i < 3; i++) game.TakeFromDeck(ctx.Player, d => d.IsMinion);
        }

        static void Classy(Game game, PlayCtx ctx)
        {
            for (int i = 0; i < 2; i++) game.TakeFromDeck(ctx.Player, d => !d.IsMinion);
        }

        static void Phaerys(Game game, PlayCtx ctx)
        {
            game.SilenceAll(OppHalf(game, ctx.Player).Where(m => m != ctx.Minion), true);
        }

        static void PhaerysEot(Game game, Minion me)
        {
            game.SilenceAll(game.Minions.Where(m => m != me));
        }

        static void Dathura(Game game, PlayCtx ctx)
        {
            var n = game.Enemies(ctx.Player).Count;
            var mine = ctx.Player == 0 ? Enumerable.Range(1, 4).ToHashSet() : Enumerable.Range(5, 4).ToHashSet();
            game.DealDamageMany(game.Enemies(ctx.Player).Where(m => mine.Contains(m.Col)).ToList(), n, ctx.Minion);
        }

        static void Deserboss(Game game, PlayCtx ctx)
        {
            game.DealDamageMany(OppHalf(game, ctx.Player).Where(m => m != ctx.Minion).ToList(), 1, ctx.Minion);
        }

        static void MerkatorDamage(Game game, Minion me, int amount, Source source)
        {
            game.DamageDofus(1 - me.Owner, me.Row, 1, me);
        }

        static void Albatrocious(Game game, PlayCtx ctx) 
        {
            for (int p = 0; p < 2; p++) game.RevealDofus(p, ctx.Minion.Row);
        }

        static void Bakara(Game game, PlayCtx ctx)
        {
            foreach (var p in new[] { ctx.Player, 1 - ctx.Player })
            {
                var pile = game.Players[p].Discard;
                for (int i = pile.Count - 1; i > -1; i--)
                {
                    if (!game.Def(pile[i]).IsMinion)
                    {
                        var name = pile.TakeAt(i);
                        game.Give(ctx.Player, name);
                        break;
                    }
                }
            }
        }

        static bool MarlineOk(Game game, int player, Minion m) => game.AttackOf(m) <= 5;

        static void Marline(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            var me = ctx.Minion;
            if (t == null || me == null || !t.OnBoard || !me.Alive || game.HasKw(t, "irremovable")) return;
            // the two trade cells AND sides (m12 t11, m30 t16)
            game.Swap(me, t);
            if (me.OnBoard && t.OnBoard)
            {
                game.TakeControl(t, ctx.Player);
                game.TakeControl(me, 1 - ctx.Player);
            }
        }

        static void ChargeSpell(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Charge(ctx.Target, 2, label: "Charge");
        }

        static void FirstStrike(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.GiveKeyword(ctx.Target, "first_strike");
        }

        static void HourOfGlory(Game game, PlayCtx ctx)
        {
            var pl = game.Players[ctx.Player];
            var n = pl.Ap;
            pl.Ap = 0;
            if (game.Stats != null) game.Stats[ctx.Player].ApSpent += n;
            if (ctx.Target != null && n > 0)
            {
                if (game.Logging) game.Ev($"      <{ctx.Player}> Hour of Glory spends {n} AP");
                game.Buff(ctx.Target, attack: n, armor: n);
            }
        }

        static void Authority(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Charge(ctx.Target, 8, label: "Authority");
        }

        static bool IsIop(Game game, int player, Minion m) => game.HasTag(m, "iop");

        static void Devastate(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null)
            {
                game.Buff(ctx.Target, attack: 2);
                game.GiveKeyword(ctx.Target, "first_strike");
            }
        }

        static void GuttingGust(Game game, PlayCtx ctx)
        {
            if (ctx.TargetRow >= 0)
                game.DealDamageMany(game.Enemies(ctx.Player).Where(m => m.Row == ctx.TargetRow).ToList(), 3, "Gutting Gust");
        }

        static void Virility(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Allies(ctx.Player)) game.Buff(m, attack: 2, armor: 1);
        }

        static void Uppercut(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t != null)
            {
                // one effect: what the damage triggers (a COUNTERATTACK, a charge) resolves after the minion has been
                // repelled
                using (game.Batch())
                {
                    game.DealDamage(t, 1, "Uppercut");
                    if (t.Life > 0) game.Push(t, 7);
                }
            }
        }

        static void Jump(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Teleport(ctx.Target, 3);
        }

        static List<Target> SwordCells(Game game, int player)
        {
            // any cell can be aimed at (m35 t18: one that caught three minions of a row and one of the column); the
            // crossings of the rows and columns that hold a minion give every outcome m123 t9: aimed at the cell of an
            // allied minion, logged "on OPP Priestess of the Haircut": an occupied cell is offered as its minion, a free
            // one as a cell
            if (game.Enemies(player).Count == 0) return new List<Target>();
            var cols = game.Minions.Select(m => m.Col).ToHashSet().OrderBy(x => x).ToList();
            var rows = game.Minions.Select(m => m.Row).ToHashSet().OrderBy(x => x).ToList();
            return Target.List((from c in cols from r in rows select game.MinionAt(c, r) ?? Target.At(c, r)));
        }

        static void CelestialSword(Game game, PlayCtx ctx)
        {
            int col, row;
            if (ctx.Target != null)
            {
                col = ctx.Target.Col;
                row = ctx.Target.Row;
            }
            else if (!ctx.TargetCell.IsNone) (col, row) = ctx.TargetCell;
            else return;
            game.DealDamageMany(game.Minions.Where(m => (m.Col == col || m.Row == row)).ToList(), 3, "Celestial Sword");
        }

        static void Guardian(Game game, PlayCtx ctx)
        {
            game.DealDamageMany(game.Enemies(ctx.Player).Where(m => game.AttackOf(m) >= 4).ToList(), 2, ctx.Minion);
        }

        static void Abigail(Game game, PlayCtx ctx)
        {
            var deck = game.Players[ctx.Player].Deck;
            if (deck.Count == 0 || deck[deck.Count - 1].Def.IsMinion) { game.Draw(ctx.Player, 1); return; }
            game.ToPile(ctx.Player, deck.TakeAt(deck.Count - 1).Name);          // a spell goes straight to the discard pile
        }

        static void Djaycy(Game game, PlayCtx ctx)
        {
            var d = Game.Direction(ctx.Player);
            // recorded: a Dofus that falls is shown once all have charged
            game.Together(() =>
            {
                foreach (var m in game.Allies(ctx.Player).OrderBy(o => -d * o.Col).ToList())
                    if (m != ctx.Minion && m.Alive) game.Charge(m, 1);
            });
        }

        static void ErtanCard(Game game, Minion me, PlayCtx ctx)
        {
            if (ctx.Player == me.Owner && ctx.Minion != me) game.DealDamage(me, 1, me);
        }

        static void RiddlingArrow(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null) return;
            var owner = t.Owner;
            var row = t.Row;
            game.DealDamage(t, 3, "Riddling Arrow");
            game.DamageDofus(owner, row, 1, "Riddling Arrow");
        }

        static void BurningArrow(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null) return;
            game.WithDeath(t, () => game.Draw(ctx.Player, 1), () => game.DealDamage(t, 2, "Burning Arrow"));
        }

        static void DestructiveArrow(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Destroy(ctx.Target, "Destructive Arrow");
        }

        static void PiercingArrow(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null) return;
            game.DealDamage(t, 2, "Piercing Arrow", piercing: true);
        }

        static void StormArrow(Game game, PlayCtx ctx)
        {
            game.DealDamageMany(game.Enemies(ctx.Player), 2, "Storm Arrow");
            PushAll(game, game.Enemies(ctx.Player), 2);
        }

        static void Riddling(Game game, PlayCtx ctx)
        {
            if (!ctx.TargetDofus.IsNone)
            {
                var (owner, row) = ctx.TargetDofus;
                game.DamageDofus(owner, row, game.CountTag(ctx.Player, "cra"), "Riddling");
            }
        }

        static double RiddlingValue(Game game, int player, GameAction action) => game.CountTag(player, "cra") < 2 ? -2.0 : 0.0;

        static List<Target> LynxTargets(Game game, int player) => game.Allies(player).Where(m => m.Range >= 2).Select(m => Target.Of(m)).ToList();

        static void LynxEye(Game game, PlayCtx ctx)
        {
            // like the Stridulous Heroine's aura, it gives range only to a minion that has some (both recorded plays)
            if (ctx.Target != null && ctx.Target.Range >= 2) ctx.Target.Range += 2;
        }

        static void Marking(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null)
            {
                var n = game.Allies(ctx.Player).Count(m => IsRanged(game, m));
                game.Buff(ctx.Target, attack: n);
            }
        }

        static void Quiver(Game game, PlayCtx ctx)
        {
            game.Draw(ctx.Player, 2);
            game.RequestEndTurn();
        }

        static void RapidFire(Game game, PlayCtx ctx)
        {
            // m28 t13: a Decepticod next to a Shesearch hits it for its attack ("from Rapid Fire"), takes nothing back,
            // and still walks and hits the Dofus at the end of the turn
            var m = ctx.Target;
            if (m == null || !m.Alive) return;
            var reach = game.RangeOf(m);
            var (t, dist) = game.FirstEnemyAhead(m, reach);
            if (t != null) game.DealDamage(t, game.AttackOf(m), m, label: "Rapid Fire");
            else if (Math.Abs(Game.DofusCol(1 - m.Owner) - m.Col) <= reach)
                game.DamageDofus(1 - m.Owner, m.Row, game.AttackOf(m), m, label: "Rapid Fire");
        }

        static void Skewerer(Game game, PlayCtx ctx)
        {
            PushAll(game, game.Enemies(ctx.Player).Where(m => m.Row == ctx.Minion.Row).ToList(), 7);
        }

        static void LetitKill(Game game, Minion me, Minion victim) => game.Draw(me.Owner, 1);

        static void PaceAttack(Game game, Minion me, Aim target)
        {
            if (target.Minion != null && target.Minion.Alive && target.Minion.Owner != me.Owner) game.Push(target, 1);
        }

        static void EmmaCard(Game game, Minion me, PlayCtx ctx)
        {
            if (ctx.Player != me.Owner || ctx.Def.IsMinion) return;
            var (t, _) = game.FirstEnemyAhead(me);
            if (t != null) game.DealDamage(t, 1, me);
            else game.DamageDofus(1 - me.Owner, me.Row, 1, me);
        }

        static void JemsKill(Game game, Minion me, Minion victim) => game.DamageDofus(1 - me.Owner, me.Row, 1, me);

        // Vulnerability 1 on enemy minions while my side has fewer minions (engine aura key).
        static Bonus ImpalerAura(Game game, Minion me, Minion other)
        {
            if (other.Owner != me.Owner && game.Enemies(me.Owner).Count > game.Allies(me.Owner).Count)
                return new Bonus { Vulnerability = 1 };
            return null;
        }

        static void Aarown(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Buff(ctx.Target, attack: 1, armor: 1);
        }

        static Bonus HeroineAura(Game game, Minion me, Minion other)
        {
            if (other.Owner != me.Owner) return null;
            // +1 range goes to minions that have RANGE: m17 t9 Alibert and m17 t13 Classy Maskemane fight in close
            // combat under her, m17 t5 Evangelyne shoots at 6 cells
            if (other.Range >= 2) return new Bonus { Attack = 1, Range = 1 };
            return new Bonus { Attack = 1 };
        }

        static void BettyDamage(Game game, Minion me, int amount, Source source)
        {
            if (me.Alive) game.Push(me, 2);
        }

        static void SacriersFoot(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null) return;
            game.DealDamageMany(game.Minions, m => m == t ? 3 : 1, "Sacrier's Foot");
        }

        static void Moribund(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t != null)
            {
                game.Buff(t, attack: 3, armor: 2);
                game.Doom(t, "Moribund");
            }
        }

        // The look-ahead sees the death of an allied target but not always that of an enemy (it dies after ITS walk):
        // value the removal, and prefer allies that hit a Dofus now.
        static double MoribundValue(Game game, int player, Aim t)
        {
            if (t.Minion == null) return 0.0;
            if (t.Minion.Owner != player) return 0.5 * (game.AttackOf(t) + t.Minion.Life) - 2.0;
            return -1.0;
        }

        static void DiscipleEot(Game game, Minion me)
        {
            game.DealDamageMany(game.Enemies(me.Owner), 1, me);
            if (me.Alive) game.DealDamage(me, 1, me);
        }

        static void FalynDamage(Game game, Minion me, int amount, Source source)
        {
            if (me.Alive) game.Buff(me, attack: 1, armor: 1);
        }

        static void EnklarverDamage(Game game, Minion me, int amount, Source source)
        {
            game.DealDamageMany(game.Minions.Where(m => m != me).ToList(), 1, me);
        }

        static void BloodPact(Game game, PlayCtx ctx)
        {
            // recorded: those that live are stronger before anything answers the damage or a death
            var all = game.Allies(ctx.Player).ToList();
            using (game.Batch())
            {
                game.DealDamageMany(all, 1, "Blood Pact");
                game.Told();
                foreach (var m in all) if (m.Life > 0) game.Buff(m, attack: 1);
                game.Told();
            }
        }

        static void BurningBlood(Game game, PlayCtx ctx) => game.DealDamageMany(game.Minions.ToList(), 1, "Burning Blood");

        static bool HasAlly(Game game, int player) => game.Allies(player).Count > 0;

        static bool BluntBladeOk(Game game, int player) => game.Enemies(player).Any(m => m.Life < m.MaxLife) && game.Allies(player).Count > 0;

        static void BluntBlade(Game game, PlayCtx ctx)
        {
            // two targets. The log names the allied one (m30 t16: "on OPP Classy Maskemane", which takes 1, then an
            // injured Bulb Hut takes 5), so that is the target of the card here; the injured enemy minion is a choice
            // (default: the one with the most attack and life).
            var hurt = game.Enemies(ctx.Player).Where(m => m.Life < m.MaxLife).OrderByDescending(m => game.AttackOf(m) + game.Toughness(m)).ThenBy(m => m.Uid).ToList();
            var pick = game.SecondMinion(ctx, hurt, "Blunt Blade: injured enemy");
            using (game.Batch())
            {
                if (ctx.Target != null) game.DealDamage(ctx.Target, 1, "Blunt Blade");
                if (pick != null) game.DealDamage(pick, 5, "Blunt Blade");
            }
        }

        static void EndOfSuffering(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.ReturnToHand(ctx.Target, source: "End of Suffering");
        }

        static void LightSpeed(Game game, PlayCtx ctx)
        {
            // "another" is any other minion, the enemy's too: m30 t11, Barry on 1,1 trades places with my Maine Goon on
            // 6,3 (which then stands in front of a destroyed Dofus). The log names the allied minion only; the other one
            // is a choice. Default: the minion closest to the enemy Dofus, a minion that walks before a wall, the
            // strongest first.
            var t = ctx.Target;
            if (t == null) return;
            var d = Game.Direction(ctx.Player);
            var others = game.Minions.Where(m => m != t && m.Alive && !m.Carries("wall")).OrderBy(m => -d * m.Col).ThenBy(m => game.MpOf(m) <= 0).ThenByDescending(m => game.AttackOf(m)).ThenBy(m => m.Uid).ToList();
            var other = game.SecondMinion(ctx, others, "Light Speed: trade places with");
            if (other != null) game.Swap(t, other);
        }

        static bool LightSpeedOk(Game game, int player) => game.Allies(player).Count > 0 && game.Minions.Count >= 2;

        static void Elixir(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Buff(ctx.Target, attack: 1, armor: 1);
        }

        static bool Outnumbered(Game game, int player) => game.Allies(player).Count < game.Enemies(player).Count;

        // The first minion in front of m on its row, of either side, or None.
        static Minion FirstAhead(Game game, Minion m)
        {
            var d = Game.Direction(m.Owner);
            var ahead = game.RowMinions(m.Row).Where(o => (o.Col - m.Col) * d > 0 && o.Alive).ToList();
            return ahead.Count > 0 ? ahead.OrderBy(o => Math.Abs(o.Col - m.Col)).First() : null;
        }

        static void DathuraFront(Game game, PlayCtx ctx)
        {
            // the 3 AP version (m03 t7: played on 1,0 with two enemy minions in play, a Serval Bow Meow seven cells
            // ahead on her row takes 2)
            var (t, dist) = game.FirstEnemyAhead(ctx.Minion);
            if (t != null) game.DealDamage(t, game.Enemies(ctx.Player).Count, ctx.Minion);
        }

        static void AmaliaRow(Game game, PlayCtx ctx)
        {
            // the 5 AP version (m03 t7: a Chestnut Bow Meow on her row takes 3)
            var me = ctx.Minion;
            var n = game.Allies(ctx.Player).Any(o => o != me && game.HasTag(o, "tofu_brotherhood")) ? 5 : 3;
            if (n == 5) game.Stronger(me, 2);
            game.DealDamageMany(game.Enemies(ctx.Player).Where(m => m.Row == me.Row).ToList(), n, me);
        }

        static void IndieDeath(Game game, Minion me, Source killer)
        {
            // the last Infinite card of the deck = the one nearest the bottom (m03 t4: the hand grows by one when Indie
            // dies; t7: a 5 AP Amalia is then paid 4)
            var deck = game.Players[me.Owner].Deck;
            var last = deck.Where(c => c.Def.Rarity == "infinite").FirstOrDefault();
            if (last != null)
            {
                var got = game.TakeFromDeck(me.Owner, d => d.Name == last.Name);
                if (got != null) got.CostDelta--;
            }
        }

        static void Percedal(Game game, PlayCtx ctx)
        {
            ChargeMp(game, ctx);
        }

        static Bonus ZorineSelf(Game game, Minion me)
        {
            // m19 t4 (1 minion against 3): hits for 4 and takes nothing back; m42 t7: 4 on a Dofus; m42 t8, no longer
            // outnumbered once Champion of Blasphemy is in play: 3
            if (Outnumbered(game, me.Owner)) return new Bonus { Attack = 1, Keywords = new[] { "first_strike" } };
            return null;
        }

        static void Zordfish(Game game, PlayCtx ctx)
        {
            // m42 t4: a Chafer Bow Meow four cells ahead
            var t = FirstAhead(game, ctx.Minion);
            if (t != null) game.DealDamage(t, 1, ctx.Minion);
        }

        static void Rocknoceros(Game game, PlayCtx ctx)
        {
            // 2: m42 t7, m44 t8
            game.DealDamageMany(game.Enemies(ctx.Player), 2, "Rocknoceros");
        }

        static void RoyalGobball(Game game, PlayCtx ctx)
        {
            // m44 t5: played on 8,2, a Comen Goe on 4,2 takes 2; m44 t21: played on 6,4, a Black Bow Meow behind it on
            // 8,4 takes 2
            var me = ctx.Minion;
            game.DealDamageMany(game.Minions.Where(m => m.Row == me.Row && m != me).ToList(), 2, me);
        }

        static void Blasphemy(Game game, PlayCtx ctx)
        {
            // m42 t8: 2 minions against 3, a Mumbow Meow Jumble four cells ahead goes back to my hand
            if (!Outnumbered(game, ctx.Player)) return;
            var t = FirstAhead(game, ctx.Minion);
            if (t != null) game.ReturnToHand(t, source: ctx.Minion);
        }

        static void Intimidation(Game game, PlayCtx ctx)
        {
            var d = Game.Direction(ctx.Player);
            foreach (var m in game.Allies(ctx.Player).OrderBy(o => -d * o.Col).ToList())
            {
                if (m.Alive) game.Charge(m, 2, label: null);
            }
        }

        static void LackbeardDamage(Game game, Minion me, int amount, Source source)
        {
            // m42 t10: hit twice, the second time to death: Ertan Knapz then Zordfish come back from the discard pile. A
            // dead NECRO minion is banished, not discarded (Champion of Blasphemy had died after both and was not
            // taken).
            var pile = game.Players[me.Owner].Discard;
            var last = pile.Count - 1;
            if (me.Dead && pile.Count > 0 && pile[last] == me.Card)
            {
                // his own card is already there and is not the one
                last--;
            }
            for (int i = last; i > -1; i--)
            {
                if (game.Def(pile[i]).IsMinion)
                {
                    game.Give(me.Owner, pile.TakeAt(i));
                    return;
                }
            }
        }

        static void VladAttack(Game game, Minion me, Aim target)
        {
            // m18 t9: on 8,0, striking back at a minion on 7,0, he also hits his own Dofus of rows 0 and 1 for his
            // attack: the eight cells around him count, the Dofus column included
            var amount = game.AttackOf(me);
            using (game.Batch())
            {
                foreach (var dc in new[] { -1, 0, 1 })
                {
                    foreach (var dr in new[] { -1, 0, 1 })
                    {
                        var col = me.Col + dc;
                        var row = me.Row + dr;
                        if ((dc == 0 && dr == 0) || !(0 <= row && row < 5)) continue;
                        if ((col == 0 || col == 9))
                        {
                            var spot = Target.Dofus(col == 0 ? 0 : 1, row);
                            if (!spot.Equals(target.Target)) game.DamageDofus(spot.A, row, amount, "Dark Vlad");
                            continue;
                        }
                        var o = game.MinionAt(col, row);
                        if (o != null && o != target.Minion && o.Life > 0) game.DealDamage(o, amount, "Dark Vlad");
                    }
                }
            }
        }

        static void RatDeath(Game game, Minion me, Source killer)
        {
            // m18 t9: on the cell where it died
            game.Summon(me.Owner, "Ratou", new Cell(me.Col, me.Row));
        }

        static void Ratou(Game game, PlayCtx ctx)
        {
            var n = game.Minions.Count(m => m != ctx.Minion && game.HasTag(m, "rat"));
            if (n > 0) game.Charge(ctx.Minion, n);
        }

        // m collects the prism of `side`'s summoning column on `row` from where it stands.
        static bool TakePrism(Game game, Minion m, int side, int row)
        {
            return game.TakePrism(m, side, row);
        }

        static List<Target> EnemyPrisms(Game game, int player) =>
            Enumerable.Range(0, Game.ROWS).Where(r => game.Prisms[1 - player][r]).Select(r => Target.At(Game.SummonCol(1 - player), r)).ToList();

        static void Badaclocom(Game game, PlayCtx ctx)
        {
            // m14 t4: played on 1,0, it takes the Curse Prism of row 3 on the enemy's column
            // (the player points at it)
            var side = 1 - ctx.Player;
            var rows = Enumerable.Range(0, 5).Where(r => game.Prisms[side][r]).ToList();
            if (rows.Count > 0) TakePrism(game, ctx.Minion, side, ctx.TargetCell.IsNone ? game.Rng.Choice(rows) : ctx.TargetCell.Row);
        }

        static void BadgoatDeath(Game game, Minion me, Source killer)
        {
            for (int i = 0; i < 5; i++) game.RemovePrism(1 - me.Owner, Game.Direction(me.Owner) > 0 ? 4 - i : i, me.Owner);
        }

        static Bonus BillZyeAura(Game game, Minion me, Minion other)
        {
            if (other.Owner == me.Owner)
            {
                // m37 t7, t8: hits go past armor and leave it
                return new Bonus { Keywords = new[] { "piercing" } };
            }
            return null;
        }

        static void RoyalDrhellerDeath(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner != me.Owner) return;
            var pile = game.Players[me.Owner].Discard;
            if (pile.Count > 0) game.Give(me.Owner, pile.TakeAt(game.Rng.Randrange(pile.Count)));
        }

        static Bonus ToothyAura(Game game, Minion me, Minion other)
        {
            // m44 t6: given to every other minion, both sides
            return new Bonus { Keywords = new[] { "irremovable" } };
        }

        static void BruteKill(Game game, Minion me, Minion victim)
        {
            game.TakeFromDeck(me.Owner, d => d.Name == "Champion of Blasphemy");
        }

        static void SiphoBack(Game game, Minion me, PlayCtx ctx)
        {
            if (ctx.Player == me.Owner && ctx.Minion != me && ctx.Def.IsMinion && ctx.Def.Tags.Contains("forgotten"))
                game.Transform(me, "Sipho", source: me);
        }

        static bool IsCra(Game game, Minion m) => game.HasTag(m, "cra") || CraRace.Contains(m.Card);

        static List<Minion> TofuMates(Game game, Minion me) => game.Allies(me.Owner).Where(o => o != me && game.HasTag(o, "tofu_brotherhood")).ToList();

        static void IopsWrath(Game game, PlayCtx ctx)
        {
            // m62 t8: four Crobaks and a Bow Meow Post (2 AT or less) die, an Unyielding Guardian and an Archilles (3
            // AT) stay
            var doomed = game.Front(game.Minions.Where(m => game.AttackOf(m) <= 2));
            using (game.Batch())
            {
                foreach (var m in doomed) game.Destroy(m, "Iop's Wrath");
            }
        }

        static void CallToBrawl(Game game, PlayCtx ctx)
        {
            for (int i = 0; i < 3; i++) game.TakeFromDeck(ctx.Player, d => d.IsMinion && d.Tags.Contains("iop"));
        }

        static void SonoSino(Game game, PlayCtx ctx)
        {
            // m86 t6, t7: +1 AR with another Iop in play
            var me = ctx.Minion;
            if (game.Allies(ctx.Player).Any(o => o != me && game.HasTag(o, "iop"))) game.AddArmor(me, 1);
        }

        static void CleomeAttack(Game game, Minion me, Aim target)
        {
            // m115 t9: with Percedal in play Cleome hits the Dofus of row 4 twice (3 and 3) from 6,4; m115 t4, alone,
            // once. Only her own attacks (on her owner's turn) are repeated.
            if (me.Counters.On("_again") || game.Active != me.Owner || !me.Alive || TofuMates(game, me).Count == 0) return;
            me.Counters["_again"] = 1;
            if (target.Minion == null)
            {
                int owner = target.Target.A, row = target.Target.B;
                if (!(game.Dofus[owner][row].Destroyed))
                {
                    var dist = Math.Abs(Game.DofusCol(owner) - me.Col);
                    if (game.DamageDofus(owner, row, game.AttackOf(me), me) && dist == 1 && me.OnBoard)
                        game.LeaveBoard(me, toDeck: true);
                }
            }
            else if (target.Minion.Alive && me.Alive) game.Fight(me, target, Math.Abs(target.Minion.Col - me.Col));
            me.Counters.Remove("_again");
        }

        static void Priestess(Game game, PlayCtx ctx)
        {
            // m83 t9, m100 t11, m123 t8: heal 2 then +1 AR, on an allied minion
            if (ctx.Target != null)
            {
                game.Heal(ctx.Target, 2);
                game.AddArmor(ctx.Target, 1);
            }
        }

        static void StrichLike(Game game, Minion me, PlayCtx ctx)
        {
            // m59 t4, m94 t8 (raw events): one slide for each enemy minion played from hand, like Strich. It comes once
            // the play has resolved, after the prism and the APPEARANCE of the minion (m72 t3: after Shesearch's Black
            // Bow Meow, which does not make it slide; m72 t5: after Green Larva's own slide), so a Thingamastrich
            // transformed by that APPEARANCE does not move (m94 t10: Golden Young Wild Boar, the Young Wild Sow stays on
            // 2,2)
            if (ctx.Player != me.Owner && ctx.Def.IsMinion && me.Alive && !Rest.HeldStrich(game, me)) game.ChangeRow(me);
        }

        static void Ferflee(Game game, PlayCtx ctx)
        {
            // m70 t8: from 1,2 to 8,2, hits the Dofus for 1 and dies; m110 t15: stopped by a fight
            var me = ctx.Minion;
            game.Charge(me, 8);
            game.Afterwards(() => { if (me.OnBoard) game.Destroy(me, me); });
        }

        static void ChaferfuAnyDeath(Game game, Minion me, Minion dead, Source killer)
        {
            // m83 t8: an allied Chaferfu dies, the other one teleports (5,1 -> 4,1: the cell before a Bow Meow Post on
            // 3,1)
            if (dead.Owner == me.Owner && game.HasTag(dead, "chafer")) game.Teleport(me, 2);
        }

        static List<Target> AllyPiles(Game game, int player)
        {
            return (from it in game.Objects.Items().OrderBy(x => x).ToList() where it.Item2.Name == "Pile of Bones" && it.Item2.Owner == player select Target.At(it.Item1.Col, it.Item1.Row)).ToList();
        }

        static void TrackerChafer(Game game, PlayCtx ctx)
        {
            var cell = ctx.TargetCell;
            if (cell.IsNone) return;
            var o = game.Objects[cell];
            if (o != null && o.Name == "Pile of Bones")
            {
                game.Objects.Remove(cell);
                game.Charge(ctx.Minion, 2);
            }
        }

        static List<Minion> Pigs(Game game, int player) => game.Allies(player).Where(m => game.HasTag(m, "pig")).ToList();

        static void SmokedMeat(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner != me.Owner)
            {
                // m122 t4
                game.Heal(me, 1);
            }
        }

        static void PiggyDisciple(Game game, Minion me, Minion dead, Source killer)
        {
            // m122 t4: +3 AT +3 AR with Smoked Meat, Grouchy Warrior and itself in play
            if (dead.Owner != me.Owner)
            {
                var n = Pigs(game, me.Owner).Count;
                game.Buff(me, attack: n, armor: n);
            }
        }

        static void Grouchy(Game game, Minion me, Minion dead, Source killer)
        {
            // m122 t4: on 1,4, a Shesearch on 5,4 takes 2
            if (dead.Owner != me.Owner)
            {
                var (t, _) = game.FirstEnemyAhead(me);
                if (t != null) game.DealDamage(t, 2, me);
            }
        }

        static void AllYouCanMeat(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner != me.Owner)
            {
                // m122 t5, t6 (property 4)
                game.GiveKeyword(me, "shield");
            }
        }

        static void Chorizo(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner != me.Owner) game.Charge(me, 1);
        }

        static void Salamis(Game game, Minion me, Minion dead, Source killer)
        {
            if (dead.Owner != me.Owner)
            {
                // m77 t9
                game.GainReserve(me.Owner, 1);
            }
        }

        static bool InjuredSelf(Game game, Minion me) => me.Life < me.MaxLife;

        static Bonus MaudeSelf(Game game, Minion me)
        {
            if (InjuredSelf(game, me)) return new Bonus { Attack = 2, Resistance = 1 };
            return null;
        }

        static Bonus EdassSelf(Game game, Minion me)
        {
            // m100 t5: hit to 2 life, he gets +2 AT and first strike (raw events)
            if (InjuredSelf(game, me)) return new Bonus { Attack = 2, Keywords = new[] { "first_strike" } };
            return null;
        }

        static void AnatharDamage(Game game, Minion me, int amount, Source source)
        {
            if (source.Minion == null || !source.Minion.OnBoard || source.Minion.Owner == me.Owner || me.Life <= 0) return;
            game.TakeControl(source.Minion, me.Owner);
            var taken = (me.Counters.Str("taken") ?? "").Split(',').Where(x => !string.IsNullOrEmpty(x)).ToList();
            me.Counters["taken"] = string.Join(",", taken.Concat(new List<string> { source.Minion.Uid.ToString() }).ToList());
        }

        static void AnatharDeath(Game game, Minion me, Source killer)
        {
            var uids = (me.Counters.Str("taken") ?? "").Split(',').Where(x => !string.IsNullOrEmpty(x)).Select(x => int.Parse(x)).ToHashSet();
            foreach (var m in game.Minions.ToList())
            {
                if (uids.Contains(m.Uid) && m.Owner == me.Owner) game.TakeControl(m, 1 - me.Owner);
            }
        }

        static void ScoundrelDeath(Game game, Minion me, Source killer)
        {
            var pile = game.Players[1 - me.Owner].Discard;
            if (pile.Count > 0) game.Give(me.Owner, pile.TakeAt(game.Rng.Randrange(pile.Count)));
        }

        static void ArgolioKill(Game game, Minion me, Minion victim)
        {
            // m110 t18: Argolio kills a Bulb Hut, every enemy minion takes 1. m96 t12: a Meethaine killed by that 1
            // damage does not trigger a second FINAL BLOW (the damage is named after the card, not dealt by the minion,
            // so it is not a kill of the minion)
            game.DealDamageMany(game.Enemies(me.Owner), 1, "Argolio");
        }

        static Bonus EliteScoutSelf(Game game, Minion me)
        {
            // m111 t17: alone with an Aarown +1, with Letit Bloe too +2, Aarown dead +1; itself not counted
            var n = game.Allies(me.Owner).Count(o => o != me && IsCra(game, o));
            return n != 0 ? new Bonus { Attack = n, Range = n } : null;
        }

        static void PerceheartDamage(Game game, Minion me, int amount, Source source)
        {
            if (me.Life > 0) game.Buff(me, attack: 2, mp: 1);
        }

        static void EliteDrhellerDeath(Game game, Minion me, Source killer)
        {
            // a random one of the others: with none in the pile it stays there itself (4 recorded deaths)
            var pile = game.Players[me.Owner].Discard;
            var idx = Enumerable.Range(0, pile.Count).Where(i => pile[i].Contains("Drheller") && i != (game.Discarded(me) ? pile.LastIndexOf(me.Card) : -1)).ToList();
            if (idx.Count > 0) game.Give(me.Owner, pile.TakeAt(idx[game.Rng.Randrange(idx.Count)]));
        }

        static bool AdamaiOk(Game game, int player, Minion m) => game.AttackOf(m) <= 4;

        static void Adamai(Game game, PlayCtx ctx)
        {
            // m111 t19: an enemy Black Bow Meow goes back to its owner's hand
            if (ctx.Target != null) game.ReturnToHand(ctx.Target, source: ctx.Minion);
        }

        static void PolterPlay(Game game, PlayCtx ctx)
        {
            if (ctx.Card != null) ctx.Minion.Counters["polter"] = ctx.Card.CostDelta;
        }

        static void PolterDeath(Game game, Minion me, Source killer)
        {
            // m110 t5: dies, comes back costing 2 (paid 2 at t6); t7: back again into a full hand: lost
            var pile = game.Players[me.Owner].Discard;
            if (pile.Count > 0 && pile[pile.Count - 1] == me.Card) pile.TakeAt(pile.Count - 1);
            var c = game.Give(me.Owner, me.Card);
            if (c != null) c.CostDelta = me.Counters.Int("polter") + 1;
        }

        static void LoonyKill(Game game, Minion me, Minion victim)
        {
            // m110 t6: kills an Alibert that attacked it and changes side
            // (no throw is shown)
            if (!Rest.HeldStrich(game, me) && game.Rng.Random() < 0.5) game.TakeControl(me, 1 - me.Owner);
        }

        static void AchillesHeel(Game game, PlayCtx ctx)
        {
            // m110 t16: "hit boost +2" on every minion of both sides
            foreach (var m in game.Minions.ToList()) m.Counters["vulnerability"] = m.Counters.Int("vulnerability") + 2;
        }

        static void LucyKill(Game game, Minion me, Minion victim)
        {
            var pile = game.Players[me.Owner].Discard;
            for (int i = pile.Count - 1; i > -1; i--)
            {
                if (!game.Def(pile[i]).IsMinion)
                {
                    game.Give(me.Owner, pile.TakeAt(i));
                    return;
                }
            }
        }

        static int RuelCost(Game game, int player, int cost) => cost - (3 * game.Allies(player).Count(m => game.HasTag(m, "tofu_brotherhood")));

        static void BloodyChampion(Game game, PlayCtx ctx)
        {
            // m54 t15 +3 AR with 3 enemy minions, t17 +7
            game.AddArmor(ctx.Minion, game.Enemies(ctx.Player).Count);
        }

        static void KlausKill(Game game, Minion me, Minion victim)
        {
            // m61 t6: +1 AT, then healed 3 -> 5
            game.Buff(me, attack: 1);
            game.Heal(me, 2);
        }

        static void LilotteCard(Game game, Minion me, PlayCtx ctx)
        {
            // m54 t18: played, then an Orb: 8,3 -> 7,3; t19: Light Speed and Clinging to Life each make it charge once
            // more (into a Black Bow Meow, then twice into the Dofus of row 0)
            if (ctx.Player == me.Owner && ctx.Minion != me && me.Alive) game.Charge(me, 1);
        }

        static void Nomarow(Game game, PlayCtx ctx)
        {
            // m54 t1: played on 8,1, the Dofus chosen (row 1) takes 1
            if (!ctx.TargetDofus.IsNone)
            {
                var (owner, row) = ctx.TargetDofus;
                game.DamageDofus(owner, row, 1, ctx.Minion);
            }
        }

        static void GenuineSacrifice(Game game, PlayCtx ctx)
        {
            // m54 t13: each minion takes its own attack, auras included (a Bow Meow Post under Goultard takes 3)
            var hits = game.Minions.Select(m => (m, game.AttackOf(m))).ToList();
            using (game.Batch())
            {
                foreach (var (m, n) in hits) game.DealDamage(m, n, "Genuine Sacrifice");
            }
        }

        static void Clinging(Game game, PlayCtx ctx)
        {
            // m54 t19: played on the own Dofus of row 1 (4 life): it is destroyed, 3 cards drawn the log has no "takes"
            // line for it, only "revealed" then "DESTROYED": a destruction, not damage (no Dofus hit, no on_dofus_damage
            // reaction)
            if (!ctx.TargetDofus.IsNone)
            {
                var (owner, row) = ctx.TargetDofus;
                var dof = game.Dofus[owner][row];
                if (!dof.Destroyed && game.Winner == null) game.DestroyDofus(owner, row, "Clinging to Life");
                if (game.Winner == null) using (game.AnsweringDofus(owner, row)) game.Draw(ctx.Player, 3);
                return;
            }
            game.Draw(ctx.Player, 3);
        }

        static void KerubAdventurer(Game game, PlayCtx ctx)
        {
            if (!ctx.TargetDofus.IsNone) game.RevealDofus(ctx.TargetDofus.Owner, ctx.TargetDofus.Row);
        }

        static void MushdDamage(Game game, Minion me, int amount, Source source)
        {
            // m100 t7, t8, t9, t14: a new Mushd on the cell above or below on the same column (t8: the Mushd on 1,4 with
            // 1,3 taken and 2,4 free gets none); an armor-only hit counts (t14)
            if (me.Life <= 0 || !me.OnBoard) return;
            var cells = new[] { me.Row - 1, me.Row + 1 }.Where(r => 0 <= r && r < 5 && !game.Grid.Has(me.Col, r)).Select(r => new Cell(me.Col, r)).ToList();
            if (cells.Count > 0) game.Summon(me.Owner, "Mushd", game.Rng.Choice(cells));
        }

        static void Gerbean(Game game, PlayCtx ctx)
        {
            // m100 t8: three injured allies +2 AT, then each charges 2 (the uninjured new Mushd stays)
            var hurt = game.Allies(ctx.Player).Where(m => m.Life < m.MaxLife).ToList();
            foreach (var m in hurt) game.Buff(m, attack: 2);
            var d = Game.Direction(ctx.Player);
            // recorded: a Dofus that falls is shown once all have charged
            game.Together(() =>
            {
                foreach (var m in hurt.OrderBy(o => -d * o.Col).ThenBy(o => -d * o.Row).ToList())
                    if (m.Alive) game.Charge(m, 2);
            });
        }

        static void Harebourg(Game game, PlayCtx ctx)
        {
            foreach (var side in new[] { ctx.Player, 1 - ctx.Player })
            {
                for (int row = 0; row < 5; row++)
                {
                    if (Game.PRISM_ROWS[row] == "AP") TakePrism(game, ctx.Minion, side, row);
                }
            }
        }

        static void JetAnyDamage(Game game, Minion me, Minion damaged, int amount, Source source)
        {
            // m100 t14: four allies hit by Sacrier's Foot (two only on armor): 4 charges, the last one blocked by an
            // ally; one more when an ally is hit during the walk
            if (damaged.Owner == me.Owner && damaged != me && me.Alive) game.Charge(me, 1);
        }

        static void KhanFans(Game game, PlayCtx ctx)
        {
            // m54 t5: on 8,3, Fans on 7,3, 8,2 and 8,4 (in that order), then each charges 3 cells; m123 t10: on 8,1,
            // Fans on 7,1, 8,0, 8,2, the first one charges into an Eliacube and stops
            var me = ctx.Minion;
            var d = Game.Direction(ctx.Player);
            var fans = new List<Minion>();
            fans.AddRange(game.SummonAll(ctx.Player, "Fan", new[] { new Cell(me.Col + d, me.Row), new Cell(me.Col, me.Row - 1), new Cell(me.Col, me.Row + 1) }));
            var others = game.Allies(ctx.Player).Where(m => m.Card == "Fan" && !fans.Contains(m)).OrderBy(m => -d * m.Col).ToList();
            foreach (var f in fans.Concat(others).ToList())
            {
                if (f.Alive) game.Charge(f, game.MpOf(f));
            }
        }

        static void ToxineCommon(Game game, PlayCtx ctx)
        {
            // cards.json id 907 (data_id 1832), m100 t12: Barry, Scarafly (its own), Shesearch and a Black Bow Meow die;
            // Mushd, Priestess of the Haircut (rare) and Goultard (infinite) stay
            var doomed = game.Front(game.Minions.Where(m => m != ctx.Minion && m.Def.Rarity == "common"));
            using (game.Batch())
            {
                foreach (var m in doomed) game.Destroy(m, source: ctx.Minion);
            }
        }

        static void JetDofusDamage(Game game, Minion me, int owner, int row, int amount, Source source)
        {
            if (owner == me.Owner && me.Alive) game.Charge(me, 1);
        }

        public static CardSet Set()
        {
            var set = new CardSet { Name = "IopCraSacrieur", Notes = notes };
            set.Cards.AddRange(new[]
            {
                new CardDef("Grinch", 2, 2, 2, 2) { Rarity = "uncommon", Target = "enemy", OnPlay = Grinch, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Blue Larva", 2, 2, 2, 2) { Rarity = "uncommon", OnPlay = BlueLarva, Hint = new Hint { Random = true } },
                new CardDef("Young Drheller", 2, 2, 1) { OnDeath = DrhellerDeath },
                new CardDef("Arpagone#2", 7, 6, 6) { Rarity = "infinite", Tags = { "forgotten" }, DynamicCost = ArpagoneCost, Hint = new Hint { Mulligan = "keep" } },
                new CardDef("Poo#3", 6, 5, 5) { Rarity = "infinite", Tags = { "forgotten" }, OnPlay = ChargeMp, SelfAura = PooSelf },
                new CardDef("Mishell#3", 4, 4, 4) { Rarity = "infinite", Tags = { "forgotten" }, OnPlay = Mishell, Hint = new Hint { Order = 30 } },
                new CardDef("Dathura#2", 6, 4, 5) { Rarity = "infinite", Tags = { "forgotten" }, OnPlay = Dathura, Hint = new Hint { NeedsEnemies = 2, Order = 40 } },
                new CardDef("Protoflex", 7, 3, 4, 5) { Rarity = "krosmic", OnPlay = ChargeMp, Hint = new Hint { Mulligan = "toss" } },
                new CardDef("Nun", 15, 8, 8, 2) { Rarity = "rare", OnHandDeath = NunHandDeath, Hint = new Hint { Mulligan = "toss" } },
                new CardDef("Small Chest", 2, 2, 1) { Resistance = 1, OnDeath = LootDeath },
                new CardDef("Piggy Bank", 4, 4, 3) { Resistance = 1, Rarity = "rare", OnDeath = LootDeath },
                new CardDef("Demonic Rose", 3, 1, 3, 2) { Target = "enemy", OnPlay = StunTarget, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Kokoko", 3, 3, 3) { Range = 2, Rarity = "krosmic", OnPlay = Kokoko, Hint = new Hint { Order = 45 } },
                new CardDef("Sharkie", 1, 3, 1, 2) { SelfAura = SharkieSelf },
                new CardDef("Tikoko", 3, 4, 2) { TargetsFrom = Columns, OnPlay = Tikoko, Hint = new Hint { Order = 60 } },
                new CardDef("Cowardly Maskemane", 6, 3, 3) { Rarity = "infinite", OnPlay = Cowardly, Hint = new Hint { Order = 30 } },
                new CardDef("Classy Maskemane", 6, 3, 3) { Rarity = "infinite", OnPlay = Classy, Hint = new Hint { Order = 30 } },
                new CardDef("Phaerys#2", 5, 5, 4) { Rarity = "infinite", OnPlay = Phaerys, Hint = new Hint { NeedsEnemies = 2, Mulligan = "toss" } },
                new CardDef("Phaerys#3", 7, 6, 5) { Rarity = "infinite", OnEndOfTurn = PhaerysEot, Hint = new Hint { NeedsEnemies = 2, Mulligan = "toss" } },
                new CardDef("Deserboss", 6, 5, 6, 2) { Rarity = "rare", OnPlay = Deserboss, Hint = new Hint { NeedsEnemies = 1, Order = 40 } },
                new CardDef("Merkator", 4, 3, 3) { Rarity = "krosmic", OnDamage = MerkatorDamage },
                new CardDef("Evangelyne#1", 4, 3, 3) { Range = 5, Rarity = "infinite", Keywords = { "piercing" }, Tags = { "tofu_brotherhood" } },
                new CardDef("Albatrocious", 3, 3, 1, 4) { Rarity = "rare", OnPlay = Albatrocious },
                new CardDef("Bakara#2", 5, 2, 4) { Rarity = "infinite", OnPlay = Bakara, Hint = new Hint { Order = 60 } },
                new CardDef("Marline#3", 6, 2, 3)
                { Rarity = "infinite", Target = "enemy", TargetFilter = MarlineOk, OnPlay = Marline, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Elixir of Life", 2) { Target = "ally", Token = true, OnPlay = Elixir, Hint = new Hint { NeedsAllies = 1, Order = 60 } },
                new CardDef("Antique Draw", 2) { Token = true, OnPlay = AntiqueDraw, Hint = new Hint { Order = 20, Random = true } },
                new CardDef("Klassy Tom", 2, 2, 2)
                { God = "Iop", Tags = { "iop" }, Rarity = "uncommon", Target = "ally", OnPlay = Plus2At, Hint = new Hint { Order = 55 } },
                new CardDef("Archilles", 4, 3, 4) { God = "Iop", Tags = { "iop" }, Rarity = "rare", Keywords = { "first_strike" } },
                new CardDef("Chuck Morris", 1, 1, 1) { God = "Iop", Tags = { "iop" }, Keywords = { "first_strike" } },
                new CardDef("Eratz the Protester", 5, 3, 3)
                { God = "Iop", Tags = { "iop" }, Rarity = "rare", Target = "ally", OnPlay = FirstStrike, Hint = new Hint { Order = 55 } },
                new CardDef("Katsu Mi", 6, 5, 6)
                { God = "Iop", Tags = { "iop" }, Rarity = "krosmic", Target = "ally", OnPlay = Plus3At, Hint = new Hint { Order = 55 } },
                new CardDef("Abigail", 3, 3, 3) { God = "Iop", Tags = { "iop" }, Rarity = "uncommon", OnPlay = Abigail, Hint = new Hint { Random = true } },
                new CardDef("Djaycy Awooare", 3, 2, 1) { God = "Iop", Tags = { "iop" }, OnPlay = Djaycy, Hint = new Hint { NeedsAllies = 1, Order = 70 } },
                new CardDef("Unyielding Guardian", 4, 3, 4) { God = "Iop", Tags = { "iop" }, Rarity = "rare", OnPlay = Guardian, Hint = new Hint { Order = 45 } },
                new CardDef("Ertan Knapz", 3, 3, 8, 2) { God = "Iop", Tags = { "iop" }, Rarity = "rare", OnCardPlayed = ErtanCard },
                new CardDef("Compulsion", 3)
                { God = "Iop", Rarity = "uncommon", Target = "ally", OnPlay = Compulsion, Hint = new Hint { NeedsAllies = 1, Order = 60 } },
                new CardDef("Charge", 2) { God = "Iop", Target = "ally", OnPlay = ChargeSpell, Hint = new Hint { NeedsAllies = 1, Order = 75 } },
                new CardDef("Hour of Glory", 0)
                { God = "Iop", Rarity = "krosmic", Target = "ally", OnPlay = HourOfGlory, Hint = new Hint { NeedsAllies = 1, Order = 85, Hold = 1.0 } },
                new CardDef("Authority", 8)
                { God = "Iop", Rarity = "krosmic", Target = "ally", OnPlay = Authority, Hint = new Hint { NeedsAllies = 1, Order = 80, Mulligan = "toss" } },
                new CardDef("Devastate", 5)
                { God = "Iop", Rarity = "rare", Target = "ally", TargetFilter = IsIop, OnPlay = Devastate, Hint = new Hint { NeedsAllies = 1, Order = 60 } },
                new CardDef("First Strike", 3)
                { God = "Iop", Rarity = "uncommon", Target = "ally", OnPlay = FirstStrike, Hint = new Hint { NeedsAllies = 1, Order = 60, Hold = 0.5 } },
                new CardDef("Gutting Gust", 4) { God = "Iop", Rarity = "uncommon", Target = "row", OnPlay = GuttingGust, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Virility", 5) { God = "Iop", Rarity = "uncommon", OnPlay = Virility, Hint = new Hint { NeedsAllies = 2, Order = 70 } },
                new CardDef("Uppercut", 1) { God = "Iop", Target = "enemy", OnPlay = Uppercut, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Shake", 2) { God = "Iop", Target = "enemy", OnPlay = StunTarget, Hint = new Hint { NeedsEnemies = 1, Hold = 0.5 } },
                new CardDef("Jump", 4) { God = "Iop", Rarity = "rare", Target = "ally", OnPlay = Jump, Hint = new Hint { NeedsAllies = 1, Order = 75 } },
                new CardDef("Celestial Sword", 7)
                { God = "Iop", Rarity = "uncommon", TargetsFrom = SwordCells, AnyCell = true, OnPlay = CelestialSword, Hint = new Hint { NeedsEnemies = 2, Mulligan = "toss" } },
                new CardDef("Robin Falsehood", 2, 2, 1) { Range = 4, God = "Cra", Tags = { "cra" }, Rarity = "uncommon" },
                new CardDef("Lebolas", 3, 3, 2) { Range = 3, God = "Cra", Tags = { "cra" } },
                new CardDef("Cara Byne", 1, 1, 1) { Range = 2, God = "Cra", Tags = { "cra" }, Target = "enemy", OnPlay = Hit1, Hint = new Hint { Order = 45 } },
                new CardDef("Cra Ghost", 4, 3, 3) { Range = 2, God = "Cra", Tags = { "cra" }, Rarity = "rare", Keywords = { "untargetable" } },
                new CardDef("Champion Skewerer", 4, 3, 3)
                { Range = 2, God = "Cra", Tags = { "cra" }, Rarity = "uncommon", Keywords = { "necro" }, OnPlay = Skewerer, Hint = new Hint { Order = 45 } },
                new CardDef("Letit Bloe", 5, 3, 4) { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "uncommon", OnKill = LetitKill },
                new CardDef("Pace Trese", 3, 2, 3) { Range = 3, God = "Cra", Tags = { "cra" }, OnAttack = PaceAttack },
                new CardDef("Emma Zone", 7, 4, 4)
                { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "rare", OnCardPlayed = EmmaCard, Hint = new Hint { Order = 30, Mulligan = "toss" } },
                new CardDef("Jems Blond", 7, 4, 4)
                { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "rare", OnKill = JemsKill, Hint = new Hint { Mulligan = "toss" } },
                new CardDef("Ambushing Impaler", 6, 3, 4)
                { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "rare", Keywords = { "necro" }, ActsFirst = true, Aura = ImpalerAura, Hint = new Hint { Order = 40 } },
                new CardDef("Aarown", 2, 1, 2, 2)
                { Range = 2, God = "Cra", Tags = { "cra" }, Rarity = "uncommon", Target = "ally", OnPlay = Aarown, Hint = new Hint { Order = 55 } },
                new CardDef("Stridulous Heroine", 5, 2, 4)
                { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "krosmic", Aura = HeroineAura, Hint = new Hint { Order = 40 } },
                new CardDef("Betty Boops", 4, 2, 4) { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "uncommon", OnDamage = BettyDamage },
                new CardDef("Riddling Arrow", 5) { God = "Cra", Rarity = "rare", Target = "enemy", OnPlay = RiddlingArrow, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Burning Arrow", 3)
                { God = "Cra", Rarity = "uncommon", Target = "enemy", OnPlay = BurningArrow, Hint = new Hint { NeedsEnemies = 1, Random = true } },
                new CardDef("Explosive Arrow", 4) { God = "Cra", Target = "enemy", OnPlay = Explosive, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Destructive Arrow", 5)
                { God = "Cra", Rarity = "krosmic", Target = "enemy", OnPlay = DestructiveArrow, Hint = new Hint { NeedsEnemies = 1, Hold = 1.0 } },
                new CardDef("Piercing Arrow", 2) { God = "Cra", Target = "enemy", OnPlay = PiercingArrow, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Storm Arrow", 7) { God = "Cra", Rarity = "uncommon", OnPlay = StormArrow, Hint = new Hint { NeedsEnemies = 2, Mulligan = "toss" } },
                new CardDef("Riddling", 8)
                { God = "Cra", Rarity = "krosmic", Target = "enemy_dofus", OnPlay = Riddling, Hint = new Hint { NeedsAllies = 2, Order = 85, Value = RiddlingValue, Mulligan = "toss" } },
                new CardDef("Lynx Eye", 3)
                { God = "Cra", Rarity = "uncommon", TargetsFrom = LynxTargets, OnPlay = LynxEye, Hint = new Hint { NeedsAllies = 1, Order = 70, Hold = 0.5 } },
                new CardDef("Marking", 2) { God = "Cra", Target = "ally", OnPlay = Marking, Hint = new Hint { NeedsAllies = 2, Order = 70 } },
                new CardDef("Quiver", 2) { God = "Cra", Rarity = "uncommon", OnPlay = Quiver, Hint = new Hint { Order = 95, Random = true } },
                new CardDef("Rapid Fire", 3)
                { God = "Cra", Rarity = "uncommon", Target = "ally", OnPlay = RapidFire, Hint = new Hint { NeedsAllies = 1, Order = 80 } },
                new CardDef("Disciple of Agony", 4, 2, 3)
                { God = "Sacrieur", Tags = { "sacrier" }, Rarity = "uncommon", Keywords = { "necro" }, OnEndOfTurn = DiscipleEot, Hint = new Hint { Order = 45 } },
                new CardDef("Falyn Sword", 3, 2, 4) { God = "Sacrieur", Tags = { "sacrier" }, Rarity = "uncommon", OnDamage = FalynDamage },
                new CardDef("Enklarver", 6, 3, 6) { God = "Sacrieur", Tags = { "sacrier" }, Rarity = "krosmic", OnDamage = EnklarverDamage },
                new CardDef("Sacrier's Foot", 3) { God = "Sacrieur", Target = "enemy", OnPlay = SacriersFoot, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Moribund", 3)
                { God = "Sacrieur", Rarity = "rare", Target = "minion", OnPlay = Moribund, Hint = new Hint { Order = 80, TargetValue = MoribundValue } },
                new CardDef("Blood Pact", 1) { God = "Sacrieur", OnPlay = BloodPact, CanPlay = HasAlly, Hint = new Hint { NeedsAllies = 2, Order = 70 } },
                new CardDef("Burning Blood", 1) { God = "Sacrieur", OnPlay = BurningBlood, Hint = new Hint { NeedsEnemies = 2 } },
                new CardDef("Blunt Blade", 4)
                { God = "Sacrieur", Rarity = "uncommon", Target = "ally", CanPlay = BluntBladeOk, OnPlay = BluntBlade, Hint = new Hint { NeedsEnemies = 1, NeedsAllies = 1, Choices = 2 } },
                new CardDef("End of Suffering", 2)
                { God = "Sacrieur", Target = "ally", TargetFilter = Injured, OnPlay = EndOfSuffering, Hint = new Hint { Hold = 1.5 } },
                new CardDef("Light Speed", 6)
                { God = "Sacrieur", Rarity = "krosmic", Target = "ally", CanPlay = LightSpeedOk, OnPlay = LightSpeed, Hint = new Hint { NeedsAllies = 1, Order = 80, Hold = 1.0, Mulligan = "toss", Choices = 3 } },
                new CardDef("Dathura#1", 3, 3, 4) { Rarity = "infinite", Tags = { "forgotten" }, OnPlay = DathuraFront },
                new CardDef("Amalia#3", 5, 5, 5) { Rarity = "infinite", Tags = { "tofu_brotherhood" }, OnPlay = AmaliaRow },
                new CardDef("Indie#1", 2, 2, 1) { Rarity = "infinite", OnDeath = IndieDeath },
                new CardDef("Percedal#3", 6, 5, 5) { Rarity = "infinite", Tags = { "tofu_brotherhood" }, OnPlay = Percedal, SelfAura = (g, me) => g.Minions.Any(o => o != me && o.Owner == me.Owner && g.HasTag(o, "tofu_brotherhood")) ? new Bonus { Keywords = new[] { "first_strike" } } : null },
                new CardDef("Zorine", 4, 3, 5) { God = "Iop", Tags = { "iop" }, Rarity = "uncommon", SelfAura = ZorineSelf },
                new CardDef("Zordfish", 5, 5, 5) { Rarity = "uncommon", OnPlay = Zordfish },
                new CardDef("Royal Gobball", 6, 4, 6, 2) { Rarity = "rare", OnPlay = RoyalGobball },
                new CardDef("Champion of Blasphemy", 3, 2, 3) { God = "Iop", Tags = { "iop" }, Rarity = "uncommon", Keywords = { "necro" }, OnPlay = Blasphemy },
                new CardDef("Unrighteous Brute", 7, 5, 7) { God = "Iop", Tags = { "iop" }, Rarity = "rare", Keywords = { "necro" }, OnKill = BruteKill },
                new CardDef("Prince Lackbeard", 5, 3, 5) { Rarity = "krosmic", OnDamage = LackbeardDamage },
                new CardDef("Dark Vlad", 5, 2, 4) { Rarity = "krosmic", OnAttack = VladAttack },
                new CardDef("Dominant Rat", 5, 4, 5) { Rarity = "uncommon", Tags = { "rat" }, OnDeath = RatDeath },
                new CardDef("Ratou", 1, 1, 2) { Rarity = "uncommon", Tags = { "rat" }, OnPlay = Ratou },
                new CardDef("Badaclocom", 4, 3, 3) { Rarity = "rare", TargetsFrom = EnemyPrisms, TargetRequired = false, OnPlay = Badaclocom },
                new CardDef("Badgoat", 3, 2, 3) { Rarity = "uncommon", OnDeath = BadgoatDeath },
                new CardDef("Bill Tell", 4, 3, 3) { Range = 4, God = "Cra", Tags = { "cra" }, Rarity = "krosmic" },
                new CardDef("Bill Zye", 4, 2, 4) { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "uncommon", Aura = BillZyeAura },
                new CardDef("Remington Smisse#2", 3, 3, 2) { Range = 3, Rarity = "infinite", OnDeath = (g, me, s) => Rest.Bombs(g, me, 2) },
                new CardDef("Royal Drheller", 8, 5, 6, 2) { Rarity = "krosmic", OnAnyDeath = RoyalDrhellerDeath },
                new CardDef("Toothy Arachnee", 5, 5, 5) { Rarity = "rare", Keywords = { "irremovable" }, Aura = ToothyAura },
                new CardDef("Transformed Sipho", 3, 5, 5) { Rarity = "krosmic", Tags = { "forgotten" }, Token = true, OnCardPlayed = SiphoBack },
                new CardDef("Rocknoceros", 6) { God = "Iop", OnPlay = Rocknoceros },
                new CardDef("Intimidation", 4) { God = "Iop", Rarity = "rare", OnPlay = Intimidation },
                new CardDef("Iop's Wrath", 4) { God = "Iop", OnPlay = IopsWrath, Hint = new Hint { NeedsEnemies = 2 } },
                new CardDef("Call to Brawl", 5) { God = "Iop", Rarity = "krosmic", OnPlay = CallToBrawl, Hint = new Hint { Order = 20, Random = true } },
                new CardDef("Sono Sino", 4, 4, 4) { God = "Iop", Tags = { "iop" }, Rarity = "uncommon", OnPlay = SonoSino },
                new CardDef("Argolio", 6, 4, 4) { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "uncommon", OnKill = ArgolioKill },
                new CardDef("Elite Scout", 5, 3, 3) { Range = 2, God = "Cra", Tags = { "cra" }, Rarity = "rare", SelfAura = EliteScoutSelf },
                new CardDef("Lucy Fayre", 6, 3, 4) { Range = 3, God = "Cra", Tags = { "cra" }, Rarity = "krosmic", OnKill = LucyKill },
                new CardDef("Achilles' Heel", 5) { God = "Cra", Rarity = "rare", OnPlay = AchillesHeel, Hint = new Hint { NeedsEnemies = 2, Order = 20 } },
                new CardDef("Bloody Champion", 6, 5, 5, 2) { God = "Sacrieur", Tags = { "sacrier" }, Rarity = "rare", Keywords = { "necro" }, OnPlay = BloodyChampion },
                new CardDef("Klaus", 4, 3, 5) { God = "Sacrieur", Tags = { "sacrier" }, Rarity = "uncommon", OnKill = KlausKill },
                new CardDef("Nomarow Transplent", 1, 3, 2) { God = "Sacrieur", Tags = { "sacrier" }, Target = "ally_dofus", OnPlay = Nomarow },
                new CardDef("Edass the Killjoy", 4, 1, 5) { God = "Sacrieur", Tags = { "sacrier" }, Rarity = "rare", SelfAura = EdassSelf },
                new CardDef("Jet the Flying Foot", 7, 4, 6)
                { God = "Sacrieur", Tags = { "sacrier" }, Rarity = "krosmic", OnAnyDamage = JetAnyDamage, OnDofusDamage = JetDofusDamage },
                new CardDef("Genuine Sacrifice", 8)
                { God = "Sacrieur", Rarity = "uncommon", OnPlay = GenuineSacrifice, Hint = new Hint { NeedsEnemies = 2, Mulligan = "toss" } },
                new CardDef("Clinging to Life", 2)
                { God = "Sacrieur", Rarity = "uncommon", Target = "ally_dofus", OnPlay = Clinging, Hint = new Hint { Hold = 1.0, Random = true } },
                new CardDef("Gerbean", 5)
                { God = "Sacrieur", Rarity = "uncommon", OnPlay = Gerbean, CanPlay = HasAlly, Hint = new Hint { NeedsAllies = 1, Order = 75 } },
                new CardDef("Cleome#3", 4, 3, 3) { Range = 3, Rarity = "infinite", Tags = { "tofu_brotherhood" }, OnAttack = CleomeAttack },
                new CardDef("Ruel Stroud#2", 6, 5, 6) { Rarity = "infinite", Tags = { "tofu_brotherhood" }, DynamicCost = RuelCost },
                new CardDef("Adamai#2", 6, 4, 4)
                { Rarity = "infinite", Tags = { "tofu_brotherhood" }, Target = "minion", TargetFilter = AdamaiOk, OnPlay = Adamai, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Priestess of the Haircut", 2, 1, 3) { Rarity = "rare", Target = "ally", OnPlay = Priestess, Hint = new Hint { Order = 55 } },
                new CardDef("Thingamastrich", 4, 4, 5) { Rarity = "uncommon", OnCardPlayed = StrichLike },
                new CardDef("Strichon", 1, 2, 1) { OnCardPlayed = StrichLike },
                new CardDef("Loony Strich", 3, 5, 5) { Rarity = "rare", OnKill = LoonyKill, Hint = new Hint { Random = true } },
                new CardDef("Ferflee", 4, 1, 1) { Rarity = "krosmic", OnPlay = Ferflee, Hint = new Hint { Order = 80 } },
                new CardDef("Chaferfu", 5, 4, 4, 2) { Rarity = "rare", Keywords = { "pile_of_bones" }, Tags = { "chafer" }, OnAnyDeath = ChaferfuAnyDeath },
                new CardDef("Tracker Chafer", 4, 3, 2)
                { Range = 3, Rarity = "uncommon", Keywords = { "pile_of_bones" }, Tags = { "chafer" }, TargetsFrom = AllyPiles, OnPlay = TrackerChafer },
                new CardDef("Smoked Meat", 2, 1, 4) { Rarity = "uncommon", Tags = { "pig" }, OnAnyDeath = SmokedMeat },
                new CardDef("Piggy Disciple", 3, 1, 1) { Rarity = "uncommon", Tags = { "pig" }, OnAnyDeath = PiggyDisciple },
                new CardDef("Grouchy Warrior", 4, 3, 3) { Rarity = "rare", Tags = { "pig" }, OnAnyDeath = Grouchy },
                new CardDef("All You Can Meat", 4, 1, 4, 2) { Rarity = "uncommon", Tags = { "pig" }, OnAnyDeath = AllYouCanMeat },
                new CardDef("Chorizo the Chump", 6, 3, 5) { Rarity = "rare", Tags = { "pig" }, OnAnyDeath = Chorizo },
                new CardDef("Emperor Salamis", 7, 6, 6) { Rarity = "krosmic", Tags = { "pig" }, SeesFallen = true, OnAnyDeath = Salamis },
                new CardDef("Maude", 6, 5, 6) { Rarity = "krosmic", SelfAura = MaudeSelf },
                new CardDef("Anathar", 7, 4, 7, 2) { Rarity = "krosmic", OnDamage = AnatharDamage, OnDeath = AnatharDeath },
                new CardDef("Scoundrel", 4, 3, 5, 2) { Rarity = "rare", OnDeath = ScoundrelDeath, Hint = new Hint { Random = true } },
                new CardDef("Perceheart", 6, 3, 8, 2) { Rarity = "krosmic", OnDamage = PerceheartDamage },
                new CardDef("Elite Young Drheller", 3, 2, 2) { Rarity = "rare", OnDeath = EliteDrhellerDeath, Hint = new Hint { Random = true } },
                new CardDef("Tofu Polter", 1, 1, 2) { Rarity = "rare", OnPlay = PolterPlay, OnDeath = PolterDeath, Rests = true },
                new CardDef("Lilotte#3", 3, 3, 3, 4) { Rarity = "infinite", OnCardPlayed = LilotteCard, Hint = new Hint { Order = 10 } },
                new CardDef("Kerub the Adventurer", 2, 2, 3) { Rarity = "infinite", Target = "enemy_dofus", OnPlay = KerubAdventurer },
                new CardDef("Mushd", 2, 1, 3, 2) { Rarity = "rare", OnDamage = MushdDamage, Hint = new Hint { Random = true } },
                new CardDef("Count Harebourg#1", 3, 2, 3) { Rarity = "infinite", OnPlay = Harebourg },
                new CardDef("Khan Karkass#3", 6, 5, 4) { Rarity = "infinite", OnPlay = KhanFans },
                new CardDef("Toxine#1", 5, 3, 3) { Rarity = "infinite", Tags = { "forgotten" }, OnPlay = ToxineCommon },
            });
            return set;
        }

        static readonly string[] notes =
        {
            "Stun (Demonic Rose, Shake): engine stun, the target skips its owner's next walk (it does not move, attack or shoot then) and still strikes back when attacked.",
            "RANGE values are not in cards.json; all are read from the raw events ('range max' when the minion appears): Cra Ghost 2, Champion Skewerer 2, Cara Byne 2, Kokoko 2, Aarown 2, Lebolas 3, Pace Trese 3, Letit Bloe 3, Jems Blond 3 (5 with Lynx Eye, m10 t15), Emma Zone 3, Bill Zye 3, Ambushing Impaler 3, Stridulous Heroine 3, Remington Smisse 3, Betty Boops 3, Robin Falsehood 4, Bill Tell 4, Evangelyne 5.",
            "Stridulous Heroine: +1 AT to the other allied minions, +1 range only to those that have RANGE (m17 t9, t13: melee minions still fight in close combat under her).",
            "Buffs written 'a Minion' on the card (Compulsion, Klassy Tom, Glai, Lela, Katsu Mi, Eratz, First Strike, Charge, Marking, Lynx Eye, Elixir of Life) can only target allied minions here, as in every logged play. Damage written without a target type (Black Wabbit, Cara Byne, Flopin, Explosive Arrow, Burning Arrow, Piercing Arrow, Frying Pan, Uppercut) can only target enemy minions, never a Dofus.",
            "APPEARANCE: Charges (Poo, Protoflex, Royal Moogrr) = the minion charges its MP at once (Protoflex went from column 1 to 6 in match 13).",
            "RESISTANCE of the Crackrocks, Small Chest and Piggy Bank is 1 (the value is not in cards.json).",
            "Hour of Glory: spends the AP left this turn (not the reserve): +1 AT and +1 AR per AP, on an allied minion only.",
            "Authority: the minion charges 8 cells (enough to reach the Dofus from anywhere), fighting what stands in the way (match 13, match 19).",
            "Arpagone#2: the 7 AP 6/6 version (paid 2 and 3 AP in matches 9 and 13). BROTHERHOOD is only a tag ('forgotten') that Poo reads.",
            "Poo#3: the 6 AP 5/5 version; resistance 2 for as long as another allied Forgotten is in play (m13 t9, t10: lost when Arpagone died).",
            "Nun: 1 AP less for each minion, of either side, that dies while she is in hand. A replay does not know when the opponent drew her, so there her logged cost is only a note.",
            "Devastate: 'an allied Iop' = an allied minion whose card belongs to the god Iop.",
            "Tikoko: +1 AT to every minion of both sides on a column its player chooses (m35 t3 its own column, m43 t5 column 4, m43 t8 column 7); the log does not name the column.",
            "Dathura#1 (3 AP, m03), Amalia#3 (5 AP, m03), Percedal (6 AP, m43): the versions those opponents played.",
            "Indie#1: 'the last Infinite card of your deck' is taken as the one nearest the bottom.",
            "Zorine, Champion of Blasphemy: 'outnumbered' = fewer allied minions in play than enemy ones, the minion itself counted (m42 t8).",
            "Champion of Blasphemy, Zordfish: 'the first Minion in front' is of either side, at any distance on the row. Royal Gobball: 2 damage to every other minion of its row, both sides.",
            "Royal Drheller: the card retrieved is random among the whole discard pile.",
            "Dark Vlad: each of his attacks and answers also hits the 8 cells around him, Dofus of both sides included (m18 t9: his own two Dofus took 2).",
            "Badaclocom: collects a random prism of the enemy's summoning column (m14 t4: the only choice he had is not known). Badgoat: destroys every prism of the enemy's column.",
            "Toothy Arachnee: the other minions of both sides are irremovable while it is in play (raw events m44 t6); what 'irremovable' stops is the engine's rule, except: a transform goes through (m54 t10: Bow Meow on a Disciple of Agony) and an irremovable minion does not charge on its own APPEARANCE (m54 t11: Poo stays on its cell).",
            "Remington Smisse#2: his Bombs take free cells of the four around, at random (2 deaths recorded); the cell of an enemy that dies with him counts as free.",
            "Transformed Sipho: 5/5; Sipho (opp_sram_sadida_eni_eca.py) becomes it when its owner plays another Forgotten minion (m13 t7), and the next one turns it back (card text only).",
            "Intimidation: the 4 AP version (m42 t9, paid 7 under Master Joris): allied minions charge 2 cells, the most advanced first.",
            "Kerub the Broker: removes the enemy prism of his row and reveals one random hidden enemy Dofus. The bots do not use revealed Dofus.",
            "Celestial Sword: 3 damage (match 35) to every minion of both sides on the row and the column of an enemy minion's cell; an empty cell cannot be chosen.",
            "Gutting Gust: 3 damage to the enemy minions of a row (KNOWLEDGE.md; no log shows the hit).",
            "Unyielding Guardian: 2 damage (match 19) to enemy minions with 4 AT or more.",
            "Uppercut: the 1 AP version, 1 damage (match 14) then repelled 7 cells.",
            "Abigail: draws 1 card and discards it when it is not a minion.",
            "Mishell#3: the 4 AP 4/4 version (fetches the next 4 AP minion of the deck).",
            "Ertan Knapz: suffers 1 damage for each card its owner plays after it.",
            "Small Chest, Piggy Bank and Loot: DEATH puts a Loot on the owner's summoning column, same row. The first minion of either side that arrives on it gives its owner an Elixir of Life or an Antique Draw at random (the real Loot can also give a Spade or an Antique Pick, which are not modelled).",
            "Antique Draw: draw 1 card, it costs 1 AP less.",
            "Phaerys#2: one card name, three versions. This is the 5 AP 5/4 one (match 10): APPEARANCE silences every minion standing on the opponent's half of the board, whoever owns it. The 7 AP 6/5 version (m32 t11, m35 t16: END OF TURN: silences the other minions, of both sides) is 'Phaerys#3'; decks/opp_iop_high.json uses it, the Cra lists use the 5 AP one.",
            "Dathura#2: one card name, three versions. This is the 6 AP 4/5 one (match 28): damage equal to the number of enemy minions in play, to each enemy minion standing on Dathura's owner's half. The 3 AP version of match 3 is 'Dathura#1'.",
            "Sergeant Izungry, Wabbit, Wild Gobball, Black Gobball (no text) are left to the cards.json fallback, which is exact for them.",
            "Riddling Arrow: 3 damage to a minion and 1 to the enemy Dofus of that minion's row (matches 10, 17); enemy minions only.",
            "Riddling: damage to an enemy Dofus equal to the allied minions of the god Cra in play.",
            "Burning Arrow 2, Explosive Arrow 4, Frying Pan 3, Piercing Arrow 2 (ignores resistance and shield), Storm Arrow 2 to every enemy minion then repelled 2 cells: values from matches 10, 17, 28.",
            "Destructive Arrow: destroys an enemy minion (DEATH effects fire).",
            "Champion Skewerer: repels the enemy minions of its row 7 cells; a minion stops against anything behind it.",
            "Pace Trese: repels by 1 cell a minion it struck, also when it was the one attacked; no log shows it (its targets died or were walls, m10 t5), the card text is followed.",
            "Emma Zone: 1 damage (match 10) to the first enemy minion ahead of her on her row, or to the enemy Dofus of the row when there is none, after each spell her owner plays.",
            "Ambushing Impaler: an aura, every enemy minion takes 1 more damage per hit while her owner has fewer minions in play than the opponent.",
            "Tripe Soldier: +1 range for each enemy minion that dies while it is in play.",
            "Evangelyne#1: the 'RANGE, ARMOR-PIERCING' version (cards.json id 444), used by the Cra decks; 'Evangelyne#3' is the Brotherhood version of opp_sram_sadida_eni_eca.py.",
            "Lynx Eye: +2 range for good, on an allied minion that has range.",
            "Marking: +1 AT per allied minion with range 2 or more, the target included.",
            "Quiver: draw 2 cards, then the turn ends (engine request_end_turn).",
            "Rapid Fire: the allied minion hits at once the first enemy in its reach (or the Dofus) for its attack and takes nothing back (m28 t13); it still walks at the end of the turn.",
            "Magmog the Gobbalrog: turns an enemy minion into a Black Gobball (2/3, MP 3) that stays on the enemy side (matches 23, 28).",
            "Deserboss: 1 damage to every minion standing on the opponent's half, whoever owns it.",
            "Classy Maskemane, Cowardly Maskemane: the first 2 spells / 3 minions from the top of the deck go to the hand.",
            "Betty Boops: moves back 2 cells after each hit she survives.",
            "Merkator: 1 damage to the enemy Dofus of his row for each hit he suffers.",
            "Sacrier's Foot: 3 damage to an enemy minion and 1 to every other minion of both sides, all at once (matches 26, 30).",
            "Moribund: +3 AT and +2 AR on any minion; it dies at the end of its owner's next walk (engine doom). On an allied minion that is this turn, on an enemy the enemy's next turn.",
            "Disciple of Agony: END OF TURN, 1 damage to every enemy minion, then 1 to himself; it fires on the turn he is played (match 26).",
            "Magmatic Crackrock: COUNTERATTACK 2 damage to an adjacent minion that hit it.",
            "Enklarver: COUNTERATTACK 1 damage to every other minion of both sides.",
            "Blood Pact: 1 damage to allied minions, the survivors gain +1 AT. Burning Blood: 1 damage to all minions (match 30).",
            "Blunt Blade: the target of the card is the allied minion that takes 1 (the one the log names, m30 t16); the injured enemy minion that takes 5 is a choice (Game.choose; default the strongest one).",
            "Light Speed: the target is the allied minion; the other one, of either side (m30 t11), is a choice (default: the minion closest to the enemy Dofus).",
            "Marline#3: the 6 AP version. She and an enemy minion with 5 AT or less trade cells and sides (match 12 turn 11, match 30 turn 16: the player's Golden Young Wild Boar). The 2 AP version of match 16 is 'Marline#1' in opp_sram_sadida_eni_eca.py.",
            "Bakara#2: the 5 AP version, takes the last spell of each player's discard pile (matches 20, 23, 30, 32). The 6 AP version of match 16 is 'Bakara#3' in opp_sram_sadida_eni_eca.py.",
            "Albatrocious: reveals the enemy Dofus of its row (the bots do not use it).",
            "Decepticod: COUNTERATTACK, the opponent draws 1 card for each hit.",
            "Whispered Crackrock: DEATH summons Standard-Bearing Whisperers (1/2, LEADER +1 AT) on the cell where it died.",
            "Iop's Wrath: destroys at once every minion of both sides whose attack (auras included) is 2 or less (m62 t8).",
            "Call to Brawl: 'Iops' = cards of the god Iop, minions and spells; the first 3 from the top of the deck.",
            "Cleome#3: the 4 AP 3/3 version, RANGE 3 (raw events). Her second attack is only repeated for attacks made on her owner's turn; a second attack on a minion is a second fight. Only the Dofus case is in a log (m115 t9).",
            "Brotherhood of the Tofu (tag 'tofu_brotherhood'): Cleome and Ruel Stroud by their texts; Adamai is tagged as a member too, which no log checks.",
            "Ruel Stroud#2: the 6 AP 5/6 version (m101 t16). Adamai: the 6 AP 4/4 version (m111 t19), targets a minion of either side. Count Harebourg: the 3 AP 2/3 version (m100 t7, no AP prism was left to collect). Lilotte: the 'whenever you play a card' version (m54 t18); its other versions share cost and stats and are not modelled.",
            "Priestess of the Haircut: an allied minion only, as in its three logged plays.",
            "Thingamastrich, Strichon: like Strich, one random row change per enemy minion played from hand.",
            "Ferflee: charges 8 cells, then dies if it is still on the board (also after a fight that stopped it, m110 t15).",
            "Chaferfu, Tracker Chafer: tag 'chafer'. Tracker Chafer's APPEARANCE needs an allied Pile of Bones as its target (no log shows one).",
            "Pigs (tag 'pig'): Smoked Meat, Piggy Disciple, Grouchy Warrior (m122 t4: Disciple got +3 with Smoked Meat, Grouchy Warrior and itself in play), All You Can Meat, Chorizo the Chump; Emperor Salamis is tagged as a Pig on its DEAD ENEMY family alone.",
            "Elite Scout: 'allied Cra' = another allied minion of the god Cra, or Flopin (m96 t15: the bonus drops when Flopin leaves; Kokoko never counts; the Scout does not count itself, m111 t17).",
            "Anathar: a minion that damages him in a fight changes side until he dies (no log shows it). Loony Strich: the 50% is a coin of the game's generator.",
            "Scoundrel, Elite Young Drheller: the card is picked at random; 'a Drheller' = a card whose name contains Drheller, the dead one included (m110 t10 -> t13).",
            "Tofu Polter: comes back from death with +1 AP on top of the cost change the played copy had; it does not go to the discard pile.",
            "Mushd: the new Mushd goes on the free cell above or below on the same column, at random (m100 t8: a free cell beside it on the row was not used).",
            "Jet the Flying Foot: one charge of 1 cell per hit on another allied minion (armor-only hits count, m100 t14) and per hit on an allied Dofus.",
            "Gerbean: the injured allies charge one after the other, the most advanced first.",
            "Nomarow Transplent, Clinging to Life, Kerub the Adventurer: the Dofus is the one the player chooses (second cell of the raw play event).",
        };
    }
}
