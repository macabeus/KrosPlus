#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Cards
{
    static class Basics
    {

        // Any enemy Dofus. The text says 'a Dofus' and the game allows the caster's own (m11 t13, t14: an opponent plays
        // Curse on his own Dofus to trigger Julith Jurgen); they are offered only when one of the caster's minions
        // reacts to damage on its owner's Dofus.
        static List<Target> CurseTargets(Game game, int player)
        {
            var found = Enumerable.Range(0, 5).Where(r => !(game.Dofus[1 - player][r].Destroyed)).Select(r => Target.Dofus(1 - player, r)).ToList();
            if (game.Allies(player).Any(m => !m.Silenced && m.Def.OnDofusDamage != null))
                found.AddRange(Enumerable.Range(0, 5).Where(r => !(game.Dofus[player][r].Destroyed)).Select(r => Target.Dofus(player, r)));
            return found;
        }

        static void Curse(Game game, PlayCtx ctx)
        {
            var (owner, row) = ctx.TargetDofus;
            game.DamageDofus(owner, row, 1, "Curse");
        }

        static void Orb(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.DealDamage(ctx.Target, 2, "Orb");
        }

        static void OrbMerge(Game game, int player, Card card)
        {
            var (count, into) = card.Name == "Orb" ? (3, "Golden Orb") : (2, "Necronomigore");
            if (game.Players[player].Hand.Count(c => c.Name == card.Name) >= count) game.Fuse(player, card.Name, count, into);
        }

        static void GoldenOrb(Game game, PlayCtx ctx) => game.SetDofusInvulnerable(ctx.Player, 1);

        static void BambooMilk(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Charge(ctx.Target, 2, label: "Bamboo Milk");
        }

        static bool PileEnter(Game game, GroundObject obj, Minion m)
        {
            if (m.Owner == obj.Owner && game.HasTag(m, "chafer"))
            {
                if (game.Logging) game.Ev($"    <{m.Owner}> {m.Card} takes the Pile of Bones (row {m.Row}): +1 AT, +1 AR");
                game.Buff(m, attack: 1, armor: 1);
            }
            else
            {
                if (game.Logging) game.Ev($"    <{m.Owner}> {m.Card} takes the Pile of Bones (row {m.Row})");
            }
            // the pile is removed
            return false;
        }

        static List<Target> PileCells(Game game, int player)
        {
            return (from c in game.HalfCols(player) from r in Enumerable.Range(0, 5) where !game.Grid.Has(c, r) && !game.Objects.Has(c, r) select Target.At(c, r)).ToList();
        }

        static void PilePlay(Game game, PlayCtx ctx)
        {
            if (!ctx.TargetCell.IsNone) game.PlaceObject(ctx.TargetCell, "Pile of Bones", ctx.Player);
        }

        public static CardSet Set()
        {
            var set = new CardSet { Name = "Basics", Notes = notes };
            set.Cards.AddRange(new[]
            {
                new CardDef("Curse", 3) { TargetsFrom = CurseTargets, Tags = { "curse" }, Token = true, OnPlay = Curse, Hint = new Hint { Order = 90 } },
                new CardDef("Orb", 4) { Target = "minion", Token = true, OnPlay = Orb, OnAddToHand = OrbMerge },
                new CardDef("Golden Orb", 4) { Token = true, OnPlay = GoldenOrb, OnAddToHand = OrbMerge, Hint = new Hint { Hold = 2.0 } },
                new CardDef("Jiji Hair", 1) { Token = true, Tags = { "junk" }, Hint = new Hint { Order = 95, Junk = true } },
                new CardDef("Bamboo Milk", 2) { Target = "minion", Token = true, OnPlay = BambooMilk },
                new CardDef("Pile of Bones", 0) { TargetsFrom = PileCells, Puts = true, Token = true, OnPlay = PilePlay },
            });
            set.Objects["Pile of Bones"] = PileEnter;
            return set;
        }

        static readonly string[] notes =
        {
            "Curse: 1 damage to an enemy Dofus. The text says 'a Dofus': the caster's own Dofus are a target only while one of his minions reacts to damage on them (Julith Jurgen, Sire Flexington), as an opponent did in m11 t13 and t14.",
            "Orb: 2 damage to a minion (seen in matches 25, 30, 35). Three Orbs in one hand merge into a Golden Orb; two Golden Orbs merge into the Necronomigore.",
            "Golden Orb: your Dofus take no damage until your next turn starts.",
            "Jiji Hair: a 1 AP card that does nothing (it only fills the hand).",
            "Bamboo Milk: any minion charges 2 cells in its own walking direction, fights included.",
            "Pile of Bones: left on the cell where a minion with the PILE OF BONES keyword dies. An allied minion with the 'chafer' tag walking on it gains +1 AT and +1 AR; any minion arriving on it removes it. As a card (0 AP) it is put on a free cell of your half.",
        };
    }
}
