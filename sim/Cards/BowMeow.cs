#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Cards
{
    static class BowMeow
    {
        const string Black = "Black Bow Meow";
        const string Golden = "Golden Bow Meow";

        static bool IsEcaflip(Game game, Minion m) => game.HasTag(m, "ecaflip") || (m.Def.God ?? "").ToLowerInvariant() == "ecaflip";

        // The Black Bow Meows already in play change when the Golden Bow Meow arrives.
        static void GoldenAppearance(Game game, PlayCtx ctx)
        {
            var blacks = game.Allies(ctx.Player).Where(m => m.Card == Black && m.OnBoard).ToList();
            if (blacks.Count > 0) game.TransformMany(blacks, Golden);
        }

        // Engine hook: an allied Black Bow Meow about to enter play enters as a Golden one, so every other card (Chafer
        // Bow Meow, Grany...) sees one arrival, of the Golden token.
        static string GoldenReplaceEntering(Game game, Minion me, int owner, string name, string how)
        {
            if (owner == me.Owner && name == Black) return Golden;
            return null;
        }

        static void ChaferAllyEnter(Game game, Minion me, Minion entering, string how)
        {
            if (!game.HasTag(entering, "bow_meow")) return;
            // In the raw events a transformation is a removal followed by a summon, and the Chafer grows for that
            // summon. m24 t4: Golden Bow Meow played next to a Black one, +1 for the card and +1 for the Black one that
            // became Golden. m07 t4: a Black Bow Meow summoned with Golden Bow Meow in play is summoned, then replaced
            // by a Golden one: +2 (here it arrives already replaced, so that one arrival counts twice).
            var n = entering.Replaced && how != "transform" ? 2 : 1;
            for (int i = 0; i < n; i++)
            {
                game.Buff(me, attack: 1, armor: 1);
                if (game.Logging) game.Ev($"      <{me.Owner}> Chafer Bow Meow grows: {me.Attack}/{me.Life}+{me.Armor}AR");
            }
        }

        static void ChestnutAnyDamage(Game game, Minion me, Minion damaged, int amount, Source source)
        {
            // another allied Bow Meow: its own damage does not count (m14 t5, m35 t10)
            if (damaged != me && damaged.Owner == me.Owner && game.HasTag(damaged, "bow_meow") && me.Alive)
                game.Charge(me, 1, label: null);
        }

        static void ComenGoeDeath(Game game, Minion me, Source killer)
        {
            var n = game.RollDie(2, "Comen Goe");
            var to = n == 1 ? me.Owner : 1 - me.Owner;
            var discard = game.Players[me.Owner].Discard;
            if (discard.Contains("Comen Goe")) discard.Remove("Comen Goe");
            game.Give(to, "Comen Goe");
        }

        static void Hunter(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var pl = game.Players[p];
            if (pl.Deck.Count == 0) return;
            var top = pl.Deck[pl.Deck.Count - 1];
            if (top.Def.IsMinion)
            {
                foreach (var card in game.Draw(p, 1))
                {
                    card.CostSet = 0;
                    card.CostDelta = 0;
                }
            }
            else
            {
                pl.Deck.TakeAt(pl.Deck.Count - 1);
                game.ToPile(p, top.Name);
                if (game.Logging) game.EvTo(p, $"    <{p}> mills {top.Name} (deck to discard)", $"    <{p}> discards the card drawn by Hunter");
            }
        }

        static void Transcatmation(Game game, PlayCtx ctx)
        {
            // m36 t13: with Golden Bow Meows in play, every minion (the Golden ones too) becomes a Black Bow Meow and
            // then every one of them becomes a Golden Bow Meow: the lasting effect still applies to the cast that
            // removes the minion carrying it.
            var allies = game.Allies(ctx.Player);
            var golden = allies.Any(m => !m.Silenced && m.Def.ReplaceEntering == GoldenReplaceEntering);
            game.TransformMany(allies, Black, source: "Transcatmation");
            if (golden)
            {
                var blacks = game.Allies(ctx.Player).Where(m => m.Card == Black && m.OnBoard).ToList();
                if (blacks.Count > 0) game.TransformMany(blacks, Golden, source: Golden);
            }
        }

        static void WillSkass(Game game, PlayCtx ctx)
        {
            var me = ctx.Minion;
            foreach (var m in game.Allies(ctx.Player))
            {
                if (m != me && (game.HasTag(m, "bow_meow") || IsEcaflip(game, m))) game.Buff(m, attack: 2);
            }
        }

        // Without anything to buff he is a 2 AP 2/1: better kept for a board.
        static double WillSkassValue(Game game, int player, GameAction action)
        {
            var n = game.Allies(player).Count(m => (game.HasTag(m, "bow_meow") || IsEcaflip(game, m)));
            return n == 0 ? -1.0 : 0.0;
        }

        static void Alibert(Game game, PlayCtx ctx) => game.Make(ctx.Player, "Bamboo Milk");

        static void PostDamage(Game game, Minion me, int amount, Source source) => game.Make(me.Owner, Black);

        static void FelineLeap(Game game, PlayCtx ctx)
        {
            var n = game.RollDie(6, "Feline Leap");
            if (ctx.Target != null) game.Teleport(ctx.Target, n);
        }

        static void JijiEndOfTurn(Game game, Minion me)
        {
            for (int i = 0; i < 2; i++) game.Make(1 - me.Owner, "Jiji Hair");
        }

        static bool IsBowMeowDef(CardDef cdef) => cdef.Tags.Contains("bow_meow");

        static void Mumbow(Game game, PlayCtx ctx) => game.TakeFromDeck(ctx.Player, IsBowMeowDef);

        static List<Target> ShesearchCells(Game game, int player) => (from it in game.SummonCells(player) select Target.At(it.Col, it.Row)).ToList();

        static void Shesearch(Game game, PlayCtx ctx)
        {
            var cell = ctx.TargetCell;
            if (cell.IsNone || game.Grid.Has(cell)) cell = game.RandomSummonCell(ctx.Player);
            game.Summon(ctx.Player, Black, cell);
        }

        static void BowMeowDie(Game game, PlayCtx ctx)
        {
            var n = game.RollDie(6, "Bow Meow Die");
            for (int i = 0; i < n; i++) game.Make(ctx.Player, Black);
        }

        static void BulbHutAfterWalk(Game game, Minion me)
        {
            // nothing off the board or on a taken cell
            game.SummonAll(me.Owner, "Baby Puddly", new[] { new Cell(me.Col, me.Row + Game.Direction(me.Owner)), new Cell(me.Col, me.Row - Game.Direction(me.Owner)) });      // recorded: from the player's left
            if (me.Alive) game.DealDamage(me, 1, me);
        }

        static void EcaflipDie(Game game, PlayCtx ctx)
        {
            var n = game.RollDie(6, "Ecaflip Die");
            if (ctx.Target != null) game.DealDamage(ctx.Target, n, "Ecaflip Die");
            if (n <= 3) ctx.Keep = true;
        }

        public static CardSet Set()
        {
            var set = new CardSet { Name = "BowMeow", Notes = notes };
            set.Cards.AddRange(new[]
            {
                new CardDef("Black Bow Meow", 2, 1, 2, 6) { Tags = { "bow_meow" }, Token = true },
                new CardDef("Baby Puddly", 1, 1, 1, 3) { Token = true, Rarity = "rare" },
                new CardDef("Scareguts", 1, 1, 3, 0) { Keywords = { "wall" } },
                new CardDef("Chafer Bow Meow", 2, 2, 1)
                { Keywords = { "pile_of_bones" }, Tags = { "bow_meow", "chafer" }, Rarity = "uncommon", OnAllyEnter = ChaferAllyEnter, Counts = true, Hint = new Hint { Order = 10, Mulligan = "keep" } },
                new CardDef("Chestnut Bow Meow", 2, 2, 2) { Tags = { "bow_meow" }, OnAnyDamage = ChestnutAnyDamage },
                new CardDef("Comen Goe", 2, 3, 3) { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "rare", OnDeath = ComenGoeDeath, Rests = true },
                new CardDef("Will Skass", 2, 2, 1)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "uncommon", OnPlay = WillSkass, Hint = new Hint { Order = 85, Value = WillSkassValue } },
                new CardDef("Alibert#3", 3, 2, 4) { Rarity = "infinite", OnPlay = Alibert, Hint = new Hint { Order = 30 } },
                new CardDef("Bow Meow Post", 3, 1, 5, 0)
                { Keywords = { "wall" }, God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "uncommon", OnDamage = PostDamage, Hint = new Hint { Mulligan = "keep" } },
                new CardDef("Jiji", 3, 1, 3) { Rarity = "krosmic", OnEndOfTurn = JijiEndOfTurn },
                new CardDef("Mumbow Meow Jumble", 3, 3, 2) { Tags = { "bow_meow" }, OnPlay = Mumbow, Hint = new Hint { Order = 20 } },
                new CardDef("Shesearch", 3, 3, 3)
                { God = "Ecaflip", Tags = { "ecaflip" }, TargetsFrom = ShesearchCells, Puts = true, OnPlay = Shesearch, Hint = new Hint { Mulligan = "keep" } },
                new CardDef("Bulb Hut", 4, 1, 3, 0) { Keywords = { "wall" }, Rarity = "rare", OnAfterWalk = BulbHutAfterWalk },
                new CardDef("Golden Bow Meow", 4, 2, 2, 7)
                { Tags = { "bow_meow" }, Rarity = "krosmic", OnPlay = GoldenAppearance, ReplaceEntering = GoldenReplaceEntering, Hint = new Hint { Order = 15 } },
                new CardDef("Hunter", 2) { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "rare", OnPlay = Hunter, Hint = new Hint { Order = 5, Random = true } },
                new CardDef("Transcatmation", 2)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "uncommon", OnPlay = Transcatmation, Hint = new Hint { NeedsAllies = 3, Hold = 1.5, Combo = new[] { new[] { "Transcatmation", "Golden Bow Meow", "Will Skass" }, new[] { "Transcatmation", "Die Alright", "Golden Bow Meow", "Sham Moon" }, new[] { "Transcatmation", "Golden Bow Meow", "Sham Moon" }, new[] { "Transcatmation", "Golden Bow Meow" }, new[] { "Transcatmation", "Will Skass" }, new[] { "Transcatmation", "Sham Moon" }, new[] { "Transcatmation", "Serval Bow Meow" }, new[] { "Transcatmation", "Die Alright" } } } },
                new CardDef("Feline Leap", 3)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "rare", Target = "ally", OnPlay = FelineLeap, Hint = new Hint { NeedsAllies = 1, Random = true, Order = 70 } },
                new CardDef("Bow Meow Die", 4)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "uncommon", OnPlay = BowMeowDie, Hint = new Hint { Order = 12, Random = true } },
                new CardDef("Ecaflip Die", 4)
                { God = "Ecaflip", Tags = { "ecaflip" }, Rarity = "uncommon", Target = "enemy", OnPlay = EcaflipDie, Hint = new Hint { NeedsEnemies = 1, Random = true } },
            });
            return set;
        }

        static readonly string[] notes =
        {
            "Golden Bow Meow: the ones its effect makes are the same card: they go to the discard pile, or under the deck after crossing (50 and 8 times in the recordings).",
            "Golden Bow Meow: the tokens carry the lasting effect too (they are the same card in the game), so the effect goes on after the played Golden Bow Meow dies while one token lives. The logs do not settle this.",
            "Golden Bow Meow: a replacement is a transformation: the Golden token is fresh (2/2), so buffs on the replaced Black Bow Meow (Serval, Will Skass) are lost. The logs do not settle this. Enemy Black Bow Meows are never replaced.",
            "Transcatmation with a Golden Bow Meow (card or token, not silenced) in play: all allied minions become Black Bow Meows and then all of them become Golden ones, the former Golden ones included (m36 t13: eight minions, three of them Golden, end as eight Golden Bow Meows). The lasting effect is not kept after that for a Black Bow Meow arriving later unless a Golden one is in play, which is then always the case.",
            "Chafer Bow Meow: counts allied Bow Meows that are played or summoned, and minions that become Bow Meows by a transformation (m24 t4: a Black Bow Meow turned Golden by a played Golden Bow Meow counts; no log shows Transcatmation or the spell Bow Meow next to a Chafer, they are counted the same way). A Black Bow Meow that arrives and is replaced at once by a Golden one counts twice (m07 t4).",
            "Chafer Bow Meow: is treated as a Chafer for Piles of Bones (+1 AT, +1 AR when it walks on an allied pile). No log shows a Chafer Bow Meow on a pile.",
            "Chestnut Bow Meow: reacts to damage on ANOTHER allied Bow Meow, not to its own. Three logs fit this reading and no other single one: m14 t5 (it takes 1 from Uppercut, then a Maine Goon takes 5: 1 cell), m16 t7 (it, a Black Bow Meow and a Chafer Bow Meow whose armor takes the whole hit are damaged: 2 cells, so a hit stopped by armor counts), m35 t10 (it alone is hit: 0 cells). The charge is 1 cell forward at once, also during the opponent's turn; next to an enemy minion it attacks instead of moving and next to the enemy Dofus it hits the Dofus (no log shows these two cases).",
            "Comen Goe: DEATH throws a two-sided die, 1 = its owner's hand, 2 = the opponent's hand (the logs show 'dice: 1' before every return to the owner, 13 throws). A full hand loses it.",
            "Hunter: a spell on top of the deck goes straight to the discard pile. Bow Meow Post is a minion. The 0 AP stays on that copy for as long as it is in hand. With an empty deck Hunter does nothing.",
            "Will Skass: +2 AT, lasting, to the other allied minions that are Bow Meows or belong to the god Ecaflip (tag 'ecaflip' or god 'Ecaflip'), on the board when he appears.",
            "Bow Meow Post: one Black Bow Meow card per hit that does damage, the killing hit included; a full hand loses it.",
            "Feline Leap: the engine's teleport: 1d6 cells forward over anything, stopping on the last column before the enemy Dofus, or on the nearest free cell before the landing cell. It takes the prism or object of the landing cell only. The Dofus hit comes with the walk.",
            "Jiji: 2 Jiji Hairs to the opponent at the end of each of its owner's turns, the turn it is played included; Hairs that do not fit in the hand are lost.",
            "Mumbow Meow Jumble: takes the Bow Meow closest to the top of the deck; nothing when the deck has none. It also fetches when an effect summons it.",
            "Shesearch: the player chooses the cell of the Black Bow Meow among the free cells of the summoning zone (the logs show it on the summoning column, mostly on prism rows). When Shesearch is put on that very cell, or is summoned by an effect, the cell is random; with no free cell nothing is summoned.",
            "Bulb Hut: after the allied walk (the turn it is played too) a Baby Puddly appears on the cell above and on the cell below, on its column, when free; then it takes 1 damage (@damage@ read as 1: 3 life, 2, 1, gone in every log).",
            "Ecaflip Die: enemy minions only (every logged play is on an enemy minion; the text names no target, so Dofus and allied minions may be legal in the game). On 3 or less the card goes back to the hand instead of the discard pile.",
            "Bow Meow Die: 1d6 Black Bow Meow cards; those that do not fit in the hand are lost.",
            "Alibert#3: the Bamboo Milk version (cards.json id 221), as played in the logs.",
        };
    }
}
