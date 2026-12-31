#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Cards
{
    static class Ecaflip
    {
        const string Bow = "bow_meow";
        static readonly string[] DiceCards = { "Bow Meow Die", "Die Alright", "Ecaflip Die", "Loaded Die", "Feline Leap" };
        static readonly string[] NomekopPool = { "Chafer Bow Meow", "Chestnut Bow Meow", "Mumbow Meow Jumble", "Golden Bow Meow", "Maine Goon", "Serval Bow Meow" };

        // An 'X OR Y' effect: True for the first option.
        static bool D2(Game game, string name) => game.RollDie(2, name) == 1;

        static void CrookDie(Game game, PlayCtx ctx) => game.SetDieFloor(ctx.Player, 3);

        static bool CrookActive(Game game, int player)
        {
            var (floor, turn) = game.DieFloor[player];
            return floor >= 3 && turn == game.TurnId;
        }

        static void Cheating(Game game, PlayCtx ctx) => game.ForceCoins(ctx.Player);

        // Worth playing only before a die card that can still be paid this turn.
        static double CrookValue(Game game, int player, GameAction action)
        {
            if (CrookActive(game, player)) return -2.0;
            var pl = game.Players[player];
            foreach (var c in pl.Hand)
            {
                if (DiceCards.Contains(c.Name) && game.CostOf(player, c) <= pl.Ap + pl.Reserve) return 0.8;
            }
            return -2.0;
        }

        static double CheatingValue(Game game, int player, GameAction action)
        {
            // only to empty a full hand
            return game.Players[player].Hand.Count >= 9 ? 0.5 : -0.2;
        }

        static int MilkCost(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player == me.Owner && cdef.IsMinion && cdef.Tags.Contains(Bow)) return cost - 1;
            return cost;
        }

        static double BowCardsInHand(Game game, int player, GameAction action)
        {
            var n = game.Players[player].Hand.Count(c => c.Def.IsMinion && c.Def.Tags.Contains(Bow));
            // -1: the card being played is still in the hand
            return 0.45 * Math.Min(4, Math.Max(0, n - 1));
        }

        static void GranyEnter(Game game, Minion me, Minion entering, string how)
        {
            if (entering.OnBoard && game.HasTag(entering, Bow)) game.Buff(entering, armor: 1);
        }

        static void Wild(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            var me = ctx.Minion;
            if (t == null || me == null || t == me || !t.OnBoard) return;
            var a = me.Mp;
            var b = t.Mp;
            game.SetMp(me, b);
            game.SetMp(t, a);
            if (game.Logging) game.Ev($"      <{ctx.Player}> Wild Bow Meow exchanges MP with {t.Card} ({a} <-> {b})");
        }

        static void Nomekop(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            var d = Game.Direction(ctx.Player);
            var done = 0;
            foreach (var cell in new[] { new Cell(me.Col, me.Row + 1), new Cell(me.Col, me.Row - 1), new Cell(me.Col + d, me.Row), new Cell(me.Col - d, me.Row) })
            {
                if (done == 2) break;
                if (game.Summon(ctx.Player, game.Rng.Choice(NomekopPool), cell) != null) done++;
            }
        }

        static void PersianDeath(Game game, Minion me, Source killer)
        {
            game.Summon(me.Owner, "Black Bow Meow", new Cell(me.Col, me.Row));
        }

        static void Attractive(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null || !t.Alive) return;
            // towards my own Dofus
            var step = -Game.Direction(ctx.Player);
            var col = t.Col;
            for (int i = 0; i < 7; i++)
            {
                var nc = col + step;
                if (nc < 1 || nc > 8 || game.MinionAt(nc, t.Row) != null) break;
                col = nc;
            }
            if (col != t.Col)
            {
                if (game.Logging) game.Ev($"      <{t.Owner}> {t.Card} is attracted to {col},{t.Row}");
                game.MoveTo(t, new Cell(col, t.Row));
            }
        }

        static void GrimPreacher(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Allies(ctx.Player))
            {
                if (m != ctx.Minion) game.Buff(m, armor: 1);
            }
        }

        static void DrawOnDeath(Game game, Minion me, Source killer) => game.Draw(me.Owner, 1);

        static void DrawOnStart(Game game, Minion me) => game.Draw(me.Owner, 1);

        static void Tofoone(Game game, PlayCtx ctx)
        {
            // recorded: a card that is no Tofu goes straight to the discard pile
            var deck = game.Players[ctx.Player].Deck;
            if (deck.Count == 0 || deck[deck.Count - 1].Def.Tags.Contains("tofu")) { game.Draw(ctx.Player, 1); return; }
            var c = deck[deck.Count - 1];
            deck.RemoveAt(deck.Count - 1);
            game.ToPile(ctx.Player, c.Name);
        }

        static void BluePiwi(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Buff(ctx.Target, armor: 1);
        }

        static int JorisModify(Game game, Minion me, Minion target, int amount, Source source)
        {
            if (target.Owner != me.Owner || source.Text == null || game.SourceOwner(source) == me.Owner) return amount;
            if (!Registry.Known(source.Text) || game.Def(source.Text).IsMinion) return amount;
            return Math.Max(0, amount - 2);
        }

        static bool FelineHeroDofus(Game game, Minion me, int owner, int row)
        {
            var card = game.ReturnToHand(me);
            if (card != null)
            {
                card.CostSet = 0;
                card.CostDelta = 0;
            }
            return true;
        }

        static void RemusEot(Game game, Minion me) => game.RollDie(2, "Remus", then: n => game.Make(me.Owner, n == 1 ? "Crook Die" : "Cheating"));

        static void RollAgain(Game game, PlayCtx ctx) => game.Draw(ctx.Player, D2(game, "Roll Again") ? 2 : 1);

        static void Catar(Game game, PlayCtx ctx)
        {
            if (D2(game, "Catar")) game.Buff(ctx.Minion, attack: 2);
            else game.DealDamage(ctx.Minion, 2, "Catar");
        }

        static void ArtyEot(Game game, Minion me)
        {
            if (D2(game, "Arty Romi")) game.Draw(me.Owner, 1);
        }

        static void LoadedDie(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null) return;
            var row = t.Row;
            var n = game.RollDie(6, "Loaded Die");
            game.DealDamage(t, n, "Loaded Die");
            if (n <= 3) game.RevealDofus(1 - ctx.Player, row);
        }

        static void Wendy(Game game, PlayCtx ctx)
        {
            if (!D2(game, "Wendy Fall")) game.ReturnToHand(ctx.Minion);
        }

        public static CardSet Set()
        {
            var set = new CardSet { Name = "Ecaflip", Notes = notes };
            set.Cards.AddRange(new[]
            {
                new CardDef("Grany", 3, 1, 3, 2)
                { Rarity = "krosmic", Tags = { "bow_meow" }, OnAllyEnter = GranyEnter, Hint = new Hint { Order = 8, Value = BowCardsInHand, Mulligan = "keep" } },
                new CardDef("Milk Bow Meow", 3, 2, 2)
                { Rarity = "uncommon", Tags = { "bow_meow" }, CostAura = MilkCost, Hint = new Hint { Order = 6, Value = BowCardsInHand, Mulligan = "keep" } },
                new CardDef("Wild Bow Meow", 2, 2, 3, 2)
                { Rarity = "uncommon", Tags = { "bow_meow" }, Target = "minion", OnPlay = Wild, Hint = new Hint { Mulligan = "keep" } },
                new CardDef("Nomekop Wodly", 7, 4, 5) { Rarity = "krosmic", God = "Ecaflip", Tags = { "ecaflip" }, OnPlay = Nomekop },
                new CardDef("Persian", 5, 4, 2) { Rarity = "uncommon", Tags = { "bow_meow" }, OnDeath = PersianDeath },
                new CardDef("Attractive Bow Meow", 3, 2, 3, 4) { Tags = { "bow_meow" }, Target = "minion", OnPlay = Attractive },
                new CardDef("Infantry Whisperers", 2, 1, 4) { Hint = new Hint { Mulligan = "keep" } },
                new CardDef("Trunknid", 2, 3, 3, 2) { Hint = new Hint { Mulligan = "keep" } },
                new CardDef("Wendy Fall", 2, 4, 4) { Rarity = "uncommon", God = "Ecaflip", Tags = { "ecaflip" }, OnPlay = Wendy, Hint = new Hint { Random = true } },
                new CardDef("Tofoone", 2, 3, 3) { OnPlay = Tofoone },
                new CardDef("Blue Piwi", 3, 2, 3, 4) { Target = "ally", OnPlay = BluePiwi },
                new CardDef("Dragon Pig#1", 3, 4, 5) { Rarity = "infinite" },
                new CardDef("Joris#2", 4, 4, 3) { Rarity = "infinite", ModifyDamage = JorisModify },
                new CardDef("Grim Preacher", 7, 5, 6, 2) { OnPlay = GrimPreacher, Hint = new Hint { NeedsAllies = 2 } },
                new CardDef("Stubbyob Chopper", 3, 3, 2) { Keywords = { "piercing" }, OnDeath = DrawOnDeath },
                new CardDef("Elite Drheller", 5, 2, 4, 2) { Rarity = "uncommon", OnStartOfTurn = DrawOnStart },
                new CardDef("Remus", 4, 3, 4) { Rarity = "uncommon", God = "Ecaflip", Tags = { "ecaflip" }, OnEndOfTurn = RemusEot },
                new CardDef("Crook Die", 0) { God = "Ecaflip", Tags = { "ecaflip" }, OnPlay = CrookDie, Hint = new Hint { Order = 4, Value = CrookValue } },
                new CardDef("Cheating", 0) { God = "Ecaflip", Tags = { "ecaflip" }, OnPlay = Cheating, Hint = new Hint { Order = 95, Value = CheatingValue } },
                new CardDef("Loaded Die", 4) { God = "Ecaflip", Tags = { "ecaflip" }, Target = "enemy", OnPlay = LoadedDie, Hint = new Hint { Random = true } },
                new CardDef("Roll Again", 1) { God = "Ecaflip", Tags = { "ecaflip" }, OnPlay = RollAgain, Hint = new Hint { Random = true, Order = 5 } },
                new CardDef("Catar", 1, 1, 3) { God = "Ecaflip", Tags = { "ecaflip" }, OnPlay = Catar, Hint = new Hint { Random = true } },
                new CardDef("Arty Romi", 5, 4, 4) { Rarity = "rare", God = "Ecaflip", Tags = { "ecaflip" }, OnEndOfTurn = ArtyEot },
                new CardDef("Feline Hero", 4, 5, 5) { Rarity = "krosmic", God = "Ecaflip", Tags = { "ecaflip" }, OnDestroyDofus = FelineHeroDofus },
            });
            return set;
        }

        static readonly string[] notes =
        {
            "Bow Meow family: no data file gives the family of neutral minions. Milk Bow Meow, Wild Bow Meow, Attractive Bow Meow (name), Grany ('your OTHER Bow Meows') and Persian (a cat breed, like Maine Goon and Serval which Mumbow does fetch) carry the tag 'bow_meow'. Nomekop Wodly does not. None of these was ever seen in a log; one Mumbow fetch would settle it.",
            "Milk Bow Meow: -1 AP on every MINION card with the tag 'bow_meow' in its owner's hand (Black Bow Meow tokens included, the 8 AP spell named 'Bow Meow' excluded). Several Milk Bow Meows add up. Never seen in a log.",
            "Grany: +1 AR (armor) to another allied Bow Meow that is played, summoned OR created by a transformation (Transcatmation, Golden Bow Meow's replacement). Whether transformations count is not known; counting them is the generous reading.",
            "Wild Bow Meow: exchanges BASE MP (permanent buffs included, auras not) with the chosen minion of either side; the exchange is mandatory when another minion is on the board. A wall that receives MP keeps its WALL keyword and starts to walk.",
            "Nomekop Wodly: the 2 'Bow Meows' are Black Bow Meows. Cells are tried in this order: row above, row below, cell in front, cell behind; fewer than 2 free cells means fewer cats.",
            "Persian: the Black Bow Meow appears on the cell where Persian died.",
            "Attractive Bow Meow: 'attracts 7 cells' is read as: the minion is moved up to 7 cells towards the Dofus of Attractive Bow Meow's owner, on its own row, stopping at the first occupied cell, without fighting; it takes a prism only on the cell where it stops. An enemy attracted to the last column stands in front of your Dofus.",
            "Crook Die: until the end of the player-turn in which it was played, every 6-sided die thrown by its player that shows less than 3 becomes 3 (raised, not re-rolled): Bow Meow Die, Die Alright, Ecaflip Die, Feline Leap, Loaded Die. Not applied to the 2-sided dice used for 'X OR Y' effects (which side it would force is unknown). In the logs an opponent played it twice before a die spell (results 5 and 4), so the raise itself was never observed.",
            "Cheating: forces the engine's coins (game.flip_coin) for its player this turn. Only All or Nothing uses a coin; the 'X OR Y' effects are 2-sided dice as in the logs and are not forced (which side would be 'Tails' is unknown). The bot only plays it to empty a nearly full hand.",
            "Every 'X OR Y' effect of this file is a 2-sided die, 1 = the first option, as in the logs ('dice: 1 (Arty Romi)' then a draw; 'dice: 1 (Catar)' with no damage line): Catar, Arty Romi, Roll Again, Wendy Fall, Remus.",
            "Roll Again: the owned card (1 AP, 'Draw 2 cards OR draw 1 card'), not the tutorial version of cards.json (2 AP, the opponent draws). Both logged plays show 'dice: 2'.",
            "Loaded Die: targets an enemy minion only; on 3 or less the enemy Dofus of that row is revealed (after a Crook Die a raised 3 still reveals).",
            "Feline Hero: when his attack destroys a Dofus he returns to his owner's hand and that copy costs 0 AP (recorded; that a full hand loses him is not).",
            "Remus: the 'Cheating OR Crook Die' choice is a 2-sided die, 1 = Cheating (first option, as 'dice: 1 (Arty Romi)' = draw in the logs). Never seen in a log.",
            "Wendy Fall: 2-sided die, 1 = stays in play, 2 = returns to hand. Never seen in a log.",
            "Joris (4 AP, 4/3 version, the one owned): damage whose source is a spell card played by the opponent is lowered by 2 before it is dealt, for every allied minion, Joris included. Damage dealt by minions (APPEARANCE effects included) is not a spell.",
            "Tofoone: draws 1 card and discards it unless it has the tag 'tofu' (none in this deck: it burns the top card).",
            "Blue Piwi: +1 AR on an ALLIED minion only (the text allows any minion).",
            "Dragon Pig#1: the 3 AP 4/5 version (the level owned per owned_pool.md); cards.json also has 5 AP and 7 AP versions under the same name.",
            "Infantry Whisperers, Trunknid, Dragon Pig: no text, printed values.",
            "Owned candidates that are NOT defined here because cards/opp_iop_cra_sacrier.py already defines them (opponents played them in the logs) and is loaded later: Standard-Bearing Whisperers, Kamasutar, Young Drheller, Barry, Cowardly Maskemane, Nun, Sergeant Izungry. Their approximations are listed in that file (Nun there costs 15 minus half the round number). This file only adds bot hints for some of them (HINTS).",
        };
    }
}
