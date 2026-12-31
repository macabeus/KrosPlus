#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Cards
{
    static class BowMeow2
    {
        const string Black = "Black Bow Meow";
        const string Sow = "Young Wild Sow";
        const string CrobakCard = "Crobak";

        static void EliacubeAnyDeath(Game game, Minion me, Minion dead, Source killer)
        {
            game.GainReserve(me.Owner, 1);
            if (game.Logging) game.Ev($"    <{me.Owner}> Eliacube: +1 AP in reserve ({dead.Card} died)");
        }

        static bool LarvaFilter(Game game, int player, Minion m) => game.AttackOf(m) <= 3;

        static void Larva(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t != null && t.Alive && t != ctx.Minion && game.AttackOf(t) <= 3)
            {
                var old = t.Row;
                if (game.ChangeRow(t, source: ctx.Minion))
                {
                    if (game.Logging) game.Ev($"      <{t.Owner}> {t.Card} is moved from row {old} to row {t.Row} (by Green Larva)");
                }
            }
        }

        static void MaineGoonEot(Game game, Minion me) => game.SetMp(me, game.CountTag(me.Owner, "bow_meow"));

        static void ShamMoonEot(Game game, Minion me)
        {
            // the value copied is Sham Moon's attack WITH auras (m96 t16: next to Goultard he has 6; a Tormented Lily of
            // the other side goes 2 -> 6, an ally of Goultard 6 -> 8)
            var value = game.AttackOf(me);
            foreach (var m in game.Minions.ToList())
            {
                if (m != me && m.Alive) game.SetAttack(m, value);
            }
        }

        static void Untamed(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            if (me == null || !me.Alive) return;
            if (game.RollDie(2, "Untamed Recruit") == 1) game.Buff(me, armor: 1);
            else game.DealDamage(me, 1, "Untamed Recruit");
        }

        static void PiwiCardPlayed(Game game, Minion me, PlayCtx ctx)
        {
            if (ctx.Player == me.Owner && ctx.Def.IsMinion && ctx.Minion != me) game.Draw(me.Owner, 1);
        }

        static void Meethaine(Game game, PlayCtx ctx)
        {
            if (ctx.Minion != null && ctx.Minion.Alive) game.Buff(ctx.Minion, attack: game.Players[ctx.Player].Hand.Count);
        }

        static void ServalEot(Game game, Minion me)
        {
            foreach (var m in game.Allies(me.Owner).ToList())
            {
                if (m != me && m.Alive && game.HasTag(m, "bow_meow")) game.Buff(m, attack: 1, armor: 1);
            }
        }

        static void LilyEot(Game game, Minion me)
        {
            var owner = me.Owner;
            // m40 t8: the +1 AT of the other allies is given first, then she takes her 1 damage
            foreach (var m in game.Allies(owner).ToList())
            {
                if (m != me && m.Alive) game.Buff(m, attack: 1);
            }
            game.DealDamage(me, 1, "Tormented Lily");
        }

        static int JorisCostAura(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player != me.Owner && !cdef.IsMinion) return cost + 3;
            return cost;
        }

        static void PawsOff(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.PutOnDeck(ctx.Target, source: "Paws Off", top: true);
        }

        static void Boar(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            // as recorded: from the enemy's side of the board to its own
            int d = ctx.Player == 0 ? -1 : 1;
            var others = game.Minions.Where(m => m != me && m.OnBoard && m.Alive).OrderBy(m => d * m.Col).ThenBy(m => d * m.Row).ToList();
            game.TransformMany(others, Sow, source: me != null ? me : "Golden Young Wild Boar");
        }

        static Bonus SowSelf(Game game, Minion me)
        {
            foreach (var o in game.Minions)
            {
                if (o.Owner == me.Owner && o.Card == "Glai") return new Bonus { Mp = 1 };
            }
            return null;
        }

        static void Crobak(Game game, PlayCtx ctx)
        {
            if (ctx.Minion != null) game.Charge(ctx.Minion, 1, label: "Crobak");
        }

        static void BlackCrow(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            if (me == null || !me.OnBoard) return;
            var col = me.Col;
            var rows = me.Owner == 0 ? new[] { 4, 3, 2, 1, 0 } : new[] { 0, 1, 2, 3, 4 };
            var born = game.SummonAll(me.Owner, CrobakCard, rows.Where(r => r != me.Row && game.MinionAt(col, r) == null).Select(r => new Cell(col, r)).ToList());
            foreach (var c in born)
            {
                if (c.Alive) game.Charge(c, 1, label: "Crobak");
            }
        }

        static void BowMeowSpell(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Transform(ctx.Target, Black, owner: ctx.Player, source: "Bow Meow");
        }

        static readonly Bonus goultard = new Bonus { Attack = 2, Mp = 1 };
        static Bonus GoultardAura(Game game, Minion me, Minion other)
        {
            if (other.Owner != me.Owner) return null;
            // the engine keeps walls at 0 MP
            return goultard;
        }

        static int DieAlrightCost(Game game, int player, int cost) => Math.Max(0, cost - game.CountTag(player, "bow_meow"));

        static void DieAlright(Game game, PlayCtx ctx)
        {
            var n = game.RollDie(6, "Die Alright");
            game.DealDamageMany(game.Enemies(ctx.Player).ToList(), n, "Die Alright");
        }

        static double Worth(Game game, Minion m) => game.AttackOf(m) + 0.6 * (m.Life + m.Armor) + 0.3 * Math.Min(game.MpOf(m), 4);

        // Paws Off and the spell Bow Meow: for big enemy minions, never for my own.
        static double RemovalTargetValue(Game game, int player, Aim target)
        {
            if (target.Minion == null) return 0.0;
            if (target.Minion.Owner == player) return -8.0;
            return 0.25 * Worth(game, target) - 1.5;
        }

        static double LarvaTargetValue(Game game, int player, Aim target)
        {
            if (target.Minion != null && target.Minion.Owner == player && game.MpOf(target) == 0)
            {
                // do not shuffle my own walls about
                return -1.0;
            }
            return 0.0;
        }

        // A comeback card: bad when my own board is the better one (the look-ahead sees the Sows, not what my minions
        // would have done on the following turns).
        static double BoarValue(Game game, int player, GameAction action)
        {
            var mine = game.Allies(player).Sum(m => game.AttackOf(m) + m.Life + m.Armor);
            var theirs = game.Enemies(player).Sum(m => game.AttackOf(m) + m.Life + m.Armor);
            return -0.5 * Math.Max(0, mine - theirs) + 0.15 * Math.Max(0, theirs - mine);
        }

        static double JorisValue(Game game, int player, GameAction action) => 0.15 * game.Players[1 - player].Hand.Count;

        static double MeethaineValue(Game game, int player, GameAction action) => 0.2 * (game.Players[player].Hand.Count - 4);

        public static CardSet Set()
        {
            var set = new CardSet { Name = "BowMeow2", Notes = notes };
            set.Cards.AddRange(new[]
            {
                new CardDef("Eliacube", 4, 0, 7, 0)
                { Keywords = { "wall" }, Rarity = "krosmic", OnAnyDeath = EliacubeAnyDeath, Hint = new Hint { Order = 8, HandValue = 0.5, Sequences = new[] { new[] { "Eliacube", "Bulb Hut" } } } },
                new CardDef("Green Larva", 4, 1, 2, 2)
                { Rarity = "rare", Target = "minion", TargetFilter = LarvaFilter, OnPlay = Larva, Hint = new Hint { Random = true, TargetValue = LarvaTargetValue } },
                new CardDef("Maine Goon", 4, 4, 5, 1) { Tags = { "bow_meow" }, OnEndOfTurn = MaineGoonEot, Hint = new Hint { Order = 45 } },
                new CardDef("Sham Moon", 4, 4, 4) { Rarity = "infinite", OnEndOfTurn = ShamMoonEot, Hint = new Hint { Order = 85 } },
                new CardDef("Untamed Recruit", 4, 5, 4)
                { Keywords = { "necro" }, God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "uncommon", OnPlay = Untamed, Hint = new Hint { Random = true } },
                new CardDef("Golden Egg Piwi", 5, 2, 3)
                { Rarity = "krosmic", OnCardPlayed = PiwiCardPlayed, Hint = new Hint { Order = 5, HandValue = 0.5, Sequences = new[] { new[] { "Golden Egg Piwi", "Bow Meow Die" } } } },
                new CardDef("Meethaine", 5, 1, 5)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "rare", OnPlay = Meethaine, Hint = new Hint { Order = 12, Value = MeethaineValue } },
                new CardDef("Serval Bow Meow", 5, 3, 2) { Tags = { "bow_meow" }, Rarity = "rare", OnEndOfTurn = ServalEot, Hint = new Hint { Order = 80 } },
                new CardDef("Tormented Lily", 5, 2, 6, 2) { Rarity = "rare", OnEndOfTurn = LilyEot, Hint = new Hint { Order = 80 } },
                new CardDef("Master Joris", 6, 4, 5)
                { Rarity = "infinite", CostAura = JorisCostAura, Hint = new Hint { Value = JorisValue, Sequences = new[] { new[] { "Master Joris", "Jiji" } } } },
                new CardDef("Paws Off", 6)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "krosmic", Target = "minion", OnPlay = PawsOff, Hint = new Hint { TargetValue = RemovalTargetValue, Hold = 0.5 } },
                new CardDef("Golden Young Wild Boar", 7, 2, 3)
                { Rarity = "krosmic", OnPlay = Boar, Hint = new Hint { NeedsEnemies = 2, Order = 15, Value = BoarValue, Sequences = new[] { new[] { "Golden Young Wild Boar", "Transcatmation" }, new[] { "Golden Young Wild Boar", "Die Alright" } } } },
                new CardDef("Young Wild Sow", 1, 1, 2) { Token = false, SelfAura = SowSelf },
                new CardDef("Black Crow", 8, 7, 7) { Rarity = "infinite", OnPlay = BlackCrow },
                new CardDef("Crobak", 1, 2, 1) { Token = true, OnPlay = Crobak },
                new CardDef("Bow Meow", 8)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "krosmic", Target = "minion", OnPlay = BowMeowSpell, Hint = new Hint { TargetValue = RemovalTargetValue, Hold = 0.5 } },
                new CardDef("Goultard the Barbarian", 9, 6, 4)
                { Keywords = { "first_strike" }, Rarity = "infinite", Aura = GoultardAura, Hint = new Hint { Order = 85 } },
                new CardDef("Die Alright", 10)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "rare", DynamicCost = DieAlrightCost, OnPlay = DieAlright, TargetRequired = false, Hint = new Hint { Random = true, NeedsEnemies = 2, Order = 20 } },
            });
            return set;
        }

        static readonly string[] notes =
        {
            "Eliacube: +1 reserve AP for every other minion that dies, on either side (KNOWLEDGE). Transformations, returns to hand or deck and minions leaving at a Dofus are not deaths. Its own death gives nothing.",
            "Green Larva: the target (any minion of either side with 3 AT or less, auras included, chosen by the player) moves to a free adjacent row of its column, picked at random; nothing happens when both are taken or off the board. The logs do not print the move, so the choice of the row and what happens on a taken cell are a reading of the text. The moved minion takes a prism or object of the new cell. Played with no target when no minion qualifies.",
            "Maine Goon: at the end of its owner's turn its base MP becomes the number of allied Bow Meows in play, itself included (m30 t9: alone it walks 1). Goultard's +1 MP comes on top. If it is silenced its MP goes back to 1 (silence removes buffs, see engine.py).",
            "Sham Moon: at the end of his owner's turn every other minion, enemy included, has its base attack SET to Sham Moon's own attack, auras included (m96 t16: 6 next to Goultard), for good. Auras (Goultard) still add on top of the new value (m96 t16: Cra Ghost 6 -> 8).",
            "END OF TURN effects of several minions resolve in the order the minions entered play (engine order). The real order of Tormented Lily or Serval against Sham Moon is not known: here a Lily that arrived before Sham Moon is erased by him the same turn, a Lily that arrived after him adds +1 on top of his 4.",
            "Untamed Recruit: APPEARANCE throws a two-sided die, as in the logs ('dice: 1' = +1 AR, 'dice: 2' = suffers 1 damage; 7 and 3 of 10 logged plays). The +1 AR is armor (minion.armor). NECRO (engine): one Orb, and a second one when the player shows one of their own hidden Dofus (Action.reveal); the bots never show one.",
            "Golden Egg Piwi: draws 1 card each time its owner plays a minion card from hand, token cards such as Black Bow Meow included, after that minion's APPEARANCE; not for itself, not for minions summoned by effects. Bow Meow Post counts because bowmeow_a.py defines it as a minion.",
            "Meethaine: +1 AT per card in hand counted after Meethaine has left the hand and after the prism of its cell is taken (m02 t5: hand of 5 with her, she hits for 5; m26: 8 in hand, hits for 8). Whether a prism card really counts is not checked.",
            "Serval Bow Meow: +1 AT and +1 AR (armor) to the other allied Bow Meows at the end of its owner's turn, from the turn it is played (m19 t9).",
            "Tormented Lily: the OTHER allied minions get +1 AT for good, then she suffers 1 damage (order of m40 t8). She does not buff herself (m11 t12: she hits for 2 after two ticks).",
            "Master Joris: every spell card in the enemy hand costs 3 AP more, tokens included (Jiji Hair cost 4 in m19; Curse and Orb are assumed to be taxed too). Cards that are spells in the client but minions here (Bow Meow Post) are not taxed.",
            "Paws Off: the minion leaves the board and its card goes on top of its owner's deck, so the owner draws it next turn; a token just vanishes. Not a death (no Eliacube AP, no DEATH effect). Buffs are lost.",
            "Golden Young Wild Boar: every other minion of both sides becomes a 1/2 MP3 Young Wild Sow of the same owner on the same cell, keeping its right to move (engine transform). Not a death. Only when played from hand or summoned, not when a minion is transformed into a Boar.",
            "Young Wild Sow: +1 MP while its owner has a Glai in play (engine self-aura). A real card, not a token: when it dies it goes to the discard pile (204 of 204 recorded).",
            "Black Crow: 'line' is its column (KNOWLEDGE). A Crobak is summoned on every free cell of the column, all first (prisms of those cells are taken then), then each Crobak charges 1 cell, top row first, fights included. The Crow's 'Your Crobaks charge 1 cell' and the Crobak's own 'APPEARANCE: Charges 1 cell' are read as the same single charge (m08 t9: Crobaks end one cell ahead of the Crow). Crobaks on the board before the Crow do not charge again.",
            "Crobak: 2/1 MP3 token; its own APPEARANCE (charge 1) fires when it is played from hand or summoned by anything other than Black Crow.",
            "Bow Meow (spell): any minion, the caster's own included, becomes a Black Bow Meow of the caster on the same cell, keeping the replaced minion's right to move (m08 t11: it hits the Dofus the same turn). Golden Bow Meow in play then replaces it (bowmeow_a.py, m29).",
            "Goultard the Barbarian: FIRST STRIKE; LEADER as an aura: +2 AT and +1 MP to the other allied minions while he is in play. Minions whose base MP is 0 (walls) do not get the MP, so walls stay put: what the real game does with a wall under Goultard is not known.",
            "Die Alright: one d6, that damage to every enemy minion at once. Costs 1 less per allied minion with the 'bow_meow' tag in play (m12 t13: 5 AP with five tokens; m08 t9: 10 with Will Skass, Crow and Crobaks), never below 0. Playable with no enemy on the board.",
            "Bot hints in this file are guesses about value, not rules.",
        };
    }
}
