#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim.Cards
{
    static class XelorFecaEnutrof
    {
        static readonly string[] LootItems = { "Shovel", "Elixir of Life", "Antique Draw" };
        static readonly string[] JellyPool = { "Strawberry Jelly", "Blue Raspberry Jelly", "Lemon Jelly", "Mint Jelly", "Ink Jelly", "Sugary Jelly" };

        // on_play of 'Inflicts n damage' on the chosen minion.
        static Action<Game, PlayCtx> Dmg(int n, string name)
        {
            return (game, ctx) =>
            {
                if (ctx.Target != null) game.DealDamage(ctx.Target, n, ctx.Minion != null ? ctx.Minion : name);
            };
        }

        static void ChargeMp(Game game, Minion m)
        {
            if (m != null && m.Alive) game.Charge(m, game.MpOf(m));
        }

        // Columns of player p's half, from the summoning column outwards.
        static int[] OwnHalf(int p) => p == 0 ? new[] { 1, 2, 3, 4 } : new[] { 8, 7, 6, 5 };

        static List<Cell> OwnHalfFree(Game game, int p)
        {
            return (from c in OwnHalf(p) from r in Enumerable.Range(0, Game.ROWS) where game.MinionAt(c, r) == null && !game.Objects.Has(c, r) select new Cell(c, r)).ToList();
        }

        static List<Target> OwnHalfTargets(Game game, int player) => (from it in OwnHalfFree(game, player) select Target.At(it.Col, it.Row)).ToList();

        // Free cells of the summoning zone, for a minion that summons another one there.
        static List<Target> ZoneTargets(Game game, int player) => (from it in game.SummonCells(player) select Target.At(it.Col, it.Row)).ToList();

        // A second cell the player chooses (game.choose). Default: the first of `prefer` that is in `cells`, else a
        // random one.
        static Cell SecondCell(Game game, int player, List<Cell> cells, List<Cell> prefer, string prompt)
        {
            if (cells.Count == 0) return default;
            if (cells.Contains(game.Pointed)) { game.SecondPlace(game.Pointed); return game.Pointed; }
            int otherwise = cells.IndexOf(prefer.FirstOrDefault(cells.Contains));
            bool chance = otherwise < 0;
            if (chance) otherwise = game.Rng.Randrange(cells.Count);
            var i = game.Choose(player, cells.Select(c => $"{c.Col},{c.Row}").ToList(), prompt, otherwise);
            game.SecondPlace(cells[i]);
            if (!chance) game.Second = cells[i];
            return cells[i];
        }


        // on_play of a RALLYING minion: the rally move (only when played from hand), then its own APPEARANCE (m15 t7,
        // m40 t8: in that order).
        static Action<Game, PlayCtx> Rallying(Action<Game, PlayCtx> effect = default)
        {
            return (game, ctx) =>
            {
                var m = ctx.Minion;
                if (ctx.How == "play" && m != null && m.Alive && game.HasKw(m, "rallying")) game.Rally(m);
                if (effect != null && m != null && m.Alive) effect(game, ctx);
            };
        }

        static void IgorRally(Game game, Minion me, Minion rallied)
        {
            // m40 t6, m15 t13, m34 t12: +1 MP to the minion Igor Tex rallies. The game only counts a rally when he
            // reaches its column (m40 t6: Melita, stopped on the way, rallied nobody).
            if (rallied.Alive && rallied.Col == me.Col) game.Buff(rallied, mp: 1);
        }

        static void DooRallied(Game game, Minion me, Minion from)
        {
            // m34 t12
            if (from.Alive && from.Col == me.Col) game.GiveKeyword(me, "shield");
        }

        // Free cells of the own half: all 44 recorded Glyphs lie there, whatever put them down.
        // Recorded: a prism, a Loot of the opponent or an older Glyph on the cell is replaced.
        static List<Target> GlyphCells(Game game, int player)
        {
            return (from c in game.HalfCols(player) from r in Enumerable.Range(0, Game.ROWS) where game.MinionAt(c, r) == null select Target.At(c, r)).ToList();
        }

        static List<Minion> Around(Game game, Cell cell)
        {
            var found = new List<Minion>();
            foreach (var dc in new[] { -1, 0, 1 })
            {
                foreach (var dr in new[] { -1, 0, 1 })
                {
                    if (dc != 0 || dr != 0)
                    {
                        var m = game.MinionAt(cell.Col + dc, cell.Row + dr);
                        if (m != null) found.Add(m);
                    }
                }
            }
            return found;
        }

        // The rows with a Glyph of player p, a bit for each: look-aheads ask this all the time, so no objects.
        static int GlyphRows(Game game, int p)
        {
            int rows = 0;
            var cells = game.Objects.Cells;
            for (int i = 0; i < cells.Count; i++) if (game.Objects[cells[i]] is GroundObject o && o.Owner == p && o.Name == "Glyph") rows |= 1 << cells[i].Row;
            return rows;
        }
        static bool HasRow(int rows, int row) => (rows >> row & 1) != 0;

        static bool IsFeca(Game game, Minion m) => game.HasTag(m, "feca") || game.HasTag(m, "glyph_armor");

        // A Glyph of player p on a cell. A prism there is destroyed (m15 t5: Retreat Glyph on 8,0 removed the AP prism,
        // and the minion played there next took no prism).
        static bool PlaceGlyph(Game game, Cell cell, int p)
        {
            if (cell.IsNone) return false;
            return game.PlaceObject(cell, "Glyph", p);
        }

        // Glyph: a Feca of its owner that walks onto it gains 1 AR for each row that holds one of that player's Glyphs.
        // An enemy minion that walks onto it destroys it.
        static bool GlyphEnter(Game game, GroundObject obj, Minion m)
        {
            if (m.Owner != obj.Owner)
            {
                if (game.Logging) game.Ev($"    <{m.Owner}> {m.Card} takes the Glyph (row {m.Row})");
                return false;
            }
            if (IsFeca(game, m))
            {
                int n = 0;
                for (int rows = GlyphRows(game, obj.Owner); rows != 0; rows &= rows - 1) n++;
                if (game.Logging) game.Ev($"    <{m.Owner}> {m.Card} takes the Glyph (row {m.Row}): +{n} AR");
                game.AddArmor(m, n);
            }
            // an allied minion leaves the Glyph where it is
            return true;
        }

        static void BurningGlyph(Game game, PlayCtx ctx)
        {
            PlaceGlyph(game, ctx.TargetCell, ctx.Player);
            game.DealDamageMany(Around(game, ctx.TargetCell), 3, "Burning Glyph");
        }

        static void DeathGlyph(Game game, PlayCtx ctx)
        {
            // the far side of the board first, as each player sees it (recorded for both)
            int ahead = Game.Direction(ctx.Player);
            foreach (var m in Around(game, ctx.TargetCell).OrderByDescending(m => ahead * m.Col).ThenByDescending(m => ahead * m.Row).ToList()) game.Destroy(m, "Death Glyph");
            PlaceGlyph(game, ctx.TargetCell, ctx.Player);
        }

        static void LethargyGlyph(Game game, PlayCtx ctx)
        {
            PlaceGlyph(game, ctx.TargetCell, ctx.Player);
            foreach (var m in game.Front(Around(game, ctx.TargetCell))) game.Stun(m);
        }

        static void RenewalGlyph(Game game, PlayCtx ctx)
        {
            PlaceGlyph(game, ctx.TargetCell, ctx.Player);
            var n = Around(game, ctx.TargetCell).Count;
            if (n != 0) game.Draw(ctx.Player, n);
        }

        // Each minion around the Glyph is repelled 3 cells towards its own Dofus (game.push: walls stay, it stops at the
        // first obstacle), whichever side of the Glyph it stands on: m109 t6, Glyph on 4,4: the caster's Gwavah 4,3 ->
        // 1,3 and Jade 5,4 -> 2,4, over the Glyph (+1 AR); m40 t8: an enemy minion 3,3 -> 5,3 behind a minion, the
        // caster's minion on column 1 stayed. The ones closest to their own Dofus move first, then row by row.
        static void RetreatGlyph(Game game, PlayCtx ctx)
        {
            var cell = ctx.TargetCell;
            PlaceGlyph(game, cell, ctx.Player);
            foreach (var m in Around(game, cell).OrderBy(o => Math.Abs(o.Col - Game.DofusCol(o.Owner))).ThenBy(o => o.Row).ToList()) game.Push(m, 3);
        }

        // target_value for the bots: count the minions around the cell (kept small: it ranks the cells, the look-ahead
        // decides).
        static Func<Game, int, Aim, double> GlyphTv(double signEnemy, double signAlly)
        {
            return (game, p, t) =>
            {
                if (!!t.IsNone || t.Target.Kind != 'c') return 0.0;
                var s = 0.0;
                foreach (var m in Around(game, new Cell(t.Target.A, t.Target.B))) s += m.Owner == p ? signAlly : signEnemy;
                return s;
            };
        }

        // A Glyph that hurts, with no enemy around it and no own Feca that may walk over it for its armor.
        static bool GlyphForNobody(Game game, int p, GameAction a)
        {
            if (a.Target.Kind != 'c') return false;
            var cell = new Cell(a.Target.A, a.Target.B);
            if (Around(game, cell).Any(m => m.Owner != p)) return false;
            int dir = p == 0 ? 1 : -1;
            return !game.Minions.Any(m => m.Owner == p && m.Row == cell.Row && game.HasTag(m, "feca") && (cell.Col - m.Col) * dir is int far && far > 0 && game.MpOf(m) > 0);
        }

        static int AlchemistCost(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player == me.Owner && cdef.Tags.Contains("glyph")) return cost - 1;
            return cost;
        }

        static void NewWave(Game game, PlayCtx ctx)
        {
            // per-player state, copied with the game
            var c = game.Players[ctx.Player].Counters;
            c["new_wave"] = c.Int("new_wave") + 1;
        }

        static double NewWaveValue(Game game, int p, GameAction action)
        {
            var n = game.Players[p].Hand.Count(c => c.Def.Tags.Contains("feca")) - 1;
            // the discount pays over the whole match: worth much more early (seen on turns 2 and 3) Both recorded Fecas
            // played it on turn 2 or 3, before any minion. A minion play scores 10 to 30 in the look-ahead, so the early
            // value must be that high to come first.
            var early = game.Round <= 3 ? 25.0 : game.Round <= 5 ? 12.0 : game.Round <= 7 ? 6.0 : 1.0;
            return early + 0.8 * Math.Max(0, n);
        }

        // One target per column that holds an allied minion: the cell of its first minion.
        static List<Target> WarningCols(Game game, int player)
        {
            var found = new List<Target>();
            for (int c = 1; c < 9; c++)
            {
                var rows = game.Allies(player).Where(m => m.Col == c).Select(m => m.Row).ToList();
                if (rows.Count > 0) found.Add(Target.At(c, rows.Min()));
            }
            return found;
        }

        static void Warning(Game game, PlayCtx ctx)
        {
            if (ctx.TargetCell.IsNone) return;
            foreach (var m in game.Allies(ctx.Player))
            {
                if (m.Col == ctx.TargetCell.Col) game.Buff(m, attack: 3);
            }
        }

        static List<Target> ArmoredAllies(Game game, int player) => Target.List(game.Allies(player).Where(m => m.Armor > 0));

        static void Meteorite(Game game, PlayCtx ctx)
        {
            var src = ctx.Target;
            var p = ctx.Player;
            if (src != null && src.Alive && src.Armor > 0)
            {
                var x = src.Armor;
                var pool = game.Enemies(p).Where(m => m.Alive && !game.HasKw(m, "untargetable")).OrderBy(m => m.Row).ThenBy(m => m.Col).ToList();
                if (pool.Count > 0)
                {
                    var dies = pool.Where(m => !game.HasKw(m, "shield") && game.Toughness(m) + m.Resistance <= x).ToList();
                    var otherwise = pool.IndexOf(game.Rng.Choice(dies.Count > 0 ? dies : pool));
                    var on = game.SecondMinion(ctx, pool, "Meteorite Shower: the minion hit", otherwise);
                    if (on == null)
                    {
                        game.Draw(ctx.Player, 1);
                        game.AddArmor(src, -x);
                        return;
                    }
                    // m34 t12: the hit, then the AR goes
                    game.DealDamage(on, x, "Meteorite Shower");
                    using (game.AfterHit(on)) game.AddArmor(src, -x);
                }
                else game.AddArmor(src, -x);
            }
            game.Draw(ctx.Player, 1);
        }

        static void FecaShield(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null)
            {
                // m40 t9
                game.AddArmor(ctx.Target, 3);
            }
        }

        static double AllyTv(Game game, int p, Aim t) => t.Minion != null && t.Minion.Owner == p ? 0.5 : -6.0;

        // Free cells of the own half; the rows that hold no allied Glyph yet come first (all three recorded Glyphs of
        // Melita went on such a row: a new row is 1 AR more per Glyph).
        static List<Target> MelitaCells(Game game, int player)
        {
            var rows = GlyphRows(game, player);
            var cells = OwnHalfFree(game, player).OrderBy(c => HasRow(rows, c.Row)).ToList();
            return (from it in cells select Target.At(it.Col, it.Row)).ToList();
        }

        static void Melita(Game game, PlayCtx ctx)
        {
            var cell = ctx.TargetCell;
            if (cell.IsNone)                                 // on a Glyph of its own it replaces it (recorded)
            {
                var cells = OwnHalfFree(game, ctx.Player);
                cell = cells.Count > 0 ? game.Rng.Choice(cells) : default;
            }
            if (!cell.IsNone && game.PlaceObject(cell, "Glyph", ctx.Player))
            {
                if (game.Logging) game.Ev($"      <{ctx.Player}> Melita puts a Glyph at {cell.Col},{cell.Row}");
            }
        }

        static double MelitaTv(Game game, int p, Aim t)
        {
            if (!!t.IsNone || t.Target.Kind != 'c') return 0.0;
            // a new row: more AR per Glyph
            return !HasRow(GlyphRows(game, p), t.Target.B) ? 0.3 : 0.0;
        }

        static void Lynn(Game game, PlayCtx ctx) => game.TakeFromDeck(ctx.Player, d => d.Tags.Contains("glyph"));

        static void JadeEot(Game game, Minion me)
        {
            if (GlyphRows(game, me.Owner) != 0) game.Buff(me, attack: 1);
        }

        static void Jeanne(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.GiveKeyword(ctx.Target, "shield");
        }

        static void HardenedAnyDamage(Game game, Minion me, Minion damaged, int amount, Source source)
        {
            if (damaged.Owner == me.Owner) game.AddArmor(me, 1);
        }

        static void Byron(Game game, PlayCtx ctx)
        {
            var n = game.Minions.Count(m => m.Alive && (m.Armor > 0 || game.HasKw(m, "shield")));
            if (n != 0) game.Buff(ctx.Minion, attack: n);
        }

        static void Crail(Game game, PlayCtx ctx)
        {
            // each Glyph strikes, the newest first (recorded: two on a row hit it twice)
            foreach (int row in game.Objects.Items().Where(o => o.Value.Name == "Glyph" && o.Value.Owner == ctx.Player).Select(o => o.Cell.Row).Reverse().ToList())
            {
                var hit = game.Enemies(ctx.Player).Where(m => m.Row == row).ToList();
                if (hit.Count > 0) game.DealDamageMany(hit, 2, ctx.Minion);
            }
        }

        static void Bump(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Allies(ctx.Player))
            {
                if (m != ctx.Minion) game.AddArmor(m, 2);
            }
        }

        static List<Cell> AlliedGlyphs(Game game, int p)
        {
            return (from it in game.Objects.Items() where it.Value.Name == "Glyph" && it.Value.Owner == p select it.Cell).ToList();
        }

        static void AnonymousExecutioner(Game game, PlayCtx ctx)
        {
            // NECRO gives the first Orb; a second one with 3 allied Glyphs or more
            if (AlliedGlyphs(game, ctx.Player).Count >= 3) game.Make(ctx.Player, "Orb");
        }

        // A shield on a Dofus: the next hit on it does no damage (engine: damage_dofus).
        static void ShieldDofus(Game game, int owner, int row)
        {
            var dof = game.Dofus[owner][row];
            if (!dof.Destroyed)
            {
                dof.Counters["shield"] = 1;
                if (game.Logging) game.Ev($"      <{owner}> Dofus row {row} gets a shield");
            }
        }

        static void Indoctrinated(Game game, PlayCtx ctx)
        {
            // m58 t8 (3 minions against 1) and t9: not outnumbered, no shield
            var p = ctx.Player;
            if (game.Allies(p).Count < game.Enemies(p).Count) ShieldDofus(game, p, ctx.Minion.Row);
        }

        static void Saul(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t != null && t != ctx.Minion && t.Alive)
            {
                // m58 t6: Armored Alchemist 0 -> 2 AR
                game.AddArmor(t, 2);
            }
        }

        static List<Target> SaulTargets(Game game, int player)
        {
            return Target.List(game.Minions.Where(m => !(m.Owner != player && game.HasKw(m, "untargetable"))));
        }

        static void CrashingWave(Game game, PlayCtx ctx)
        {
            // m58 t10: 2 Glyphs, 2 damage
            var n = AlliedGlyphs(game, ctx.Player).Count;
            if (ctx.Target != null && n != 0) game.DealDamage(ctx.Target, n, "Crashing Wave");
        }

        static void FecaMaster(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            // m65 t10, m109 t11 (raw events: 'property 4')
            foreach (var m in game.Allies(p)) game.GiveKeyword(m, "shield");
            for (int r = 0; r < Game.ROWS; r++) ShieldDofus(game, p, r);
        }

        static void Break(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t != null && t.Alive)
            {
                if (t.Armor != 0) game.AddArmor(t, -t.Armor);
                // m109 t10: 2 damage
                game.DealDamage(t, 2, "Break");
            }
        }

        static void GlyphCard(Game game, PlayCtx ctx)
        {
            if (!ctx.TargetCell.IsNone)
            {
                // m109 t10: 2,0 and 1,1
                PlaceGlyph(game, ctx.TargetCell, ctx.Player);
            }
        }

        // m109 t10: the two allied Glyphs leave the board and two Glyph cards come to the hand.
        static void Rearrangement(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            foreach (var cell in AlliedGlyphs(game, p).OrderByDescending(c => Game.Direction(p) * c.Col).ThenByDescending(c => Game.Direction(p) * c.Row).ToList())
                game.ToHand(cell, p);
        }

        static bool DesyncOk(Game game, int player) => game.Players[player].Ap >= 1;

        static void Desync(Game game, PlayCtx ctx)
        {
            var pl = game.Players[ctx.Player];
            var n = pl.Ap;
            pl.Ap = 0;
            if (game.Stats != null) game.Stats[ctx.Player].ApSpent += n;
            if (ctx.Target != null && n > 0) game.DealDamage(ctx.Target, n, "Desynchronization");
        }

        static double DesyncValue(Game game, int p, GameAction action)
        {
            var t = action.Target;
            var m = !t.IsNone && t.Kind == 'm' ? game.MinionByUid(t.A) : null;
            if (m == null) return -5.0;
            var ap = game.Players[p].Ap;
            var need = m.Life + m.Resistance + (game.HasKw(m, "shield") ? 1 : 0);
            if (ap < need) return -3.0;
            return -0.6 * (ap - need);
        }

        static void Hand(Game game, PlayCtx ctx)
        {
            // 2 damage, 5 with at least 5 AP in the reserve (m48 t10, m49 t11, m53 t12: 5; m53 t3, m55 t5: 2 with less)
            if (ctx.Target != null)
            {
                var n = game.Players[ctx.Player].Reserve >= 5 ? 5 : 2;
                game.DealDamage(ctx.Target, n, "Hand");
            }
        }

        static void TemporalBurn(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.DealDamage(ctx.Target, 2, "Temporal Burn");
            game.GainReserve(ctx.Player, 1);
        }

        static void TemporalDust(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t != null)
            {
                game.WithDeath(t, () => game.GainReserve(ctx.Player, 5), () => game.DealDamage(t, 2, "Temporal Dust"));
            }
        }

        // A Sinistro of `player` on the Dofus (owner, row). The life of the Dofus is remembered: a Sinistro
        // goes when its Dofus is hurt (m29 t9, m32 t7, m36 t10: gone at the first damage).
        static void SinistroPut(Game game, int player, int owner, int row)
        {
            var dof = game.Dofus[owner][row];
            if (dof.Destroyed) return;
            game.AttachToDofus(owner, row, "Sinistro", by: player);
            dof.Counters["sinistro_life"] = dof.Life;
        }

        static void SinistroPlay(Game game, PlayCtx ctx)
        {
            if (!ctx.TargetDofus.IsNone) SinistroPut(game, ctx.Player, ctx.TargetDofus.Owner, ctx.TargetDofus.Row);
        }

        // End of each turn of the Sinistro's player, before the END OF TURN effects (m32 t6).
        static void SinistroEot(Game game, int owner, int row)
        {
            var dof = game.Dofus[owner][row];
            if (dof.Life < dof.Counters.Int("sinistro_life", dof.Life))
            {
                if (game.DetachFromDofus(owner, row, "Sinistro") > 0)
                {
                    if (game.Logging) game.Ev($"      <{owner}> Dofus row {row} was injured: its Sinistro is destroyed");
                }
                dof.Counters.Remove("sinistro_life");
                return;
            }
            var from = game.Active;
            using var shot = game.Shooting(owner, row);
            // the enemy minion of the row closest to the Sinistro; allied minions do not block (m36 t12: it shot 2,1
            // past the allied minion on 5,1; m25 t6: a minion on 8,2 from 0,2)
            var foes = game.RowMinions(row).Where(m => m.Owner != from && m.Alive).ToList();
            if (foes.Count > 0)
            {
                var target = foes.OrderBy(m => Math.Abs(m.Col - Game.DofusCol(owner))).First();
                // no source name: the game's log prints "takes 1 -> 3 life" for this hit and "leaves the board" with no
                // killer (m29 t9, m36 t6)
                game.DealDamage(target, 1, default);
            }
            else
            {
                // m25 t4, m32 t7, m36 t13
                game.DamageDofus(1 - from, row, 1, "Sinistro");
            }
        }

        static double SinistroValue(Game game, int p, GameAction action)
        {
            // the pings of the turns to come
            return game.Round <= 6 ? 3.5 : 2.0;
        }

        // Prefer a Dofus that is whole (a hit destroys the Sinistro) and carries none yet.
        static double SinistroTv(Game game, int p, Aim t)
        {
            if (!!t.IsNone || t.Target.Kind != 'd') return 0.0;
            var dof = game.Dofus[t.Target.A][t.Target.B];
            return (dof.Life >= 5 ? 0.5 : 0.0) - (dof.Attached.Count > 0 ? 1.0 : 0.0);
        }

        static void AytDiod(Game game, PlayCtx ctx)
        {
            var t = ctx.TargetDofus;
            // summoned by an effect: a random Dofus
            if (t.IsNone)
            {
                var rows = Enumerable.Range(0, Game.ROWS).Where(r => !(game.Dofus[ctx.Player][r].Destroyed)).ToList();
                if (rows.Count == 0) return;
                t = new DofusSpot(ctx.Player, game.Rng.Choice(rows));
            }
            SinistroPut(game, ctx.Player, t.Owner, t.Row);
        }

        static List<Target> TeleportTargets(Game game, int player)
        {
            var half = OwnHalf(player);
            return Target.List(game.Minions.Where(m => half.Contains(m.Col) && !(m.Owner != player && game.HasKw(m, "untargetable"))));
        }

        static void Teleportation(Game game, PlayCtx ctx)
        {
            var m = ctx.Target;
            if (m == null || !m.Alive) return;
            var cells = (from c in OwnHalf(ctx.Player) from r in Enumerable.Range(0, Game.ROWS) where game.MinionAt(c, r) == null select new Cell(c, r)).ToList();
            var cell = SecondCell(game, ctx.Player, cells, new List<Cell> { new Cell(m.Col, m.Row + 1), new Cell(m.Col, m.Row - 1) }, "Teleportation: the cell");
            if (!cell.IsNone)
            {
                // m23 t16: it takes the prism of the cell
                game.MoveTo(m, cell);
            }
        }

        static int Nox9Cost(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player == me.Owner && cdef.IsMinion) return 4;
            return cost;
        }

        static void SummonMummyOnDeath(Game game, Minion me, Source killer)
        {
            game.Summon(me.Owner, "Mummy", new Cell(me.Col, me.Row));
        }

        static void MummyDamage(Game game, Minion me, int amount, Source source) => game.GainReserve(me.Owner, 1);

        static void Devotion(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Transform(ctx.Target, "Mummy", owner: ctx.Player, source: "Devotion");
        }

        static void Instantina(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null)
            {
                var n = game.Players[ctx.Player].Reserve >= 5 ? 5 : 2;
                game.DealDamage(ctx.Target, n, ctx.Minion);
            }
        }

        static void MasterTeller(Game game, PlayCtx ctx)
        {
            if (game.Allies(ctx.Player).Count < game.Enemies(ctx.Player).Count) game.GainReserve(ctx.Player, 5);
        }

        static void Casey(Game game, PlayCtx ctx) => game.Buff(ctx.Minion, attack: game.Players[ctx.Player].Reserve);

        // Target function: the prisms on the board, as cells.
        static Func<Game, int, List<Target>> PrismTargets(bool ownFirst)
        {
            return (game, player) =>
            {
                var sides = ownFirst ? new[] { player, 1 - player } : new[] { 1 - player, player };
                return (from s in sides from r in new[] { 2, 1, 3, 0, 4 } where game.Prisms[s][r] select Target.At(Game.SummonCol(s), r)).ToList();
            };
        }

        // Kip Agau: a prism, or a Drheller to become one with (recorded: an Armored Young Drheller).
        static List<Target> PrismOrDrheller(Game game, int player) =>
            PrismTargets(true)(game, player).Concat(game.Allies(player).Where(m => game.HasTag(m, "phorreur")).Select(Target.Of)).ToList();

        // (side, row) of the prism on a cell, or None.
        static Cell PrismAt(Game game, Cell cell)
        {
            if (cell.IsNone) return default;
            foreach (var side in new[] { 0, 1 })
            {
                if (cell.Col == Game.SummonCol(side) && game.Prisms[side][cell.Row]) return new Cell(side, cell.Row);
            }
            return default;
        }

        static void Patek(Game game, PlayCtx ctx)
        {
            var pr = PrismAt(game, ctx.TargetCell);
            if (!pr.IsNone)
            {
                game.RemovePrism(pr.Col, pr.Row);
                if (game.Logging) game.Ev($"      <{ctx.Player}> Patek Tag destroys a Prism ({ctx.TargetCell.Col},{ctx.TargetCell.Row})");
            }
        }

        static void Sarcophagus(Game game, PlayCtx ctx)
        {
            // m48 t10, m57 t4: 1 card; 2 with at least 5 AP in the reserve (m105 t5, m117 t11)
            game.Draw(ctx.Player, game.Players[ctx.Player].Reserve >= 5 ? 2 : 1);
        }

        // An allied minion dies and its cost goes to the reserve. The printed cost (m49 t6: Ghoul, 0 -> 4;
        // m117 t3: Patek Tag, 0 -> 1). It is a death: Nox's DEATH fires (m105 t12, m106 t8).
        static void Embalming(Game game, PlayCtx ctx)
        {
            var m = ctx.Target;
            if (m == null || !m.Alive) return;
            game.GainReserve(ctx.Player, m.Def.Cost);
            game.Destroy(m, "Embalming");
        }

        static int DenteCost(Game game, int player, int cost)
        {
            // free with 5 AP or more in the reserve, which is not spent (m55 t14: reserve 14, 0 AP; m116 t6: reserve 2,
            // 4 AP)
            return game.Players[player].Reserve >= 5 ? 0 : cost;
        }

        static void Exactitude(Game game, PlayCtx ctx)
        {
            game.GainReserve(ctx.Player, 5);
            game.GainReserve(1 - ctx.Player, 3);
        }

        // This turn's AP go to the reserve. It costs 0 and moves all the AP left (the log prints both: '[0 AP] [8
        // AP]', m88 t8; m89 t5: 5 AP).
        static void Frostbite(Game game, PlayCtx ctx)
        {
            var pl = game.Players[ctx.Player];
            var n = pl.Ap;
            pl.Ap = 0;
            if (game.Stats != null) game.Stats[ctx.Player].ApSpent += n;
            game.GainReserve(ctx.Player, n);
        }

        static void Gravity(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null)
            {
                // m80 t9: Goultard walks 1 cell a turn after it
                game.SetMp(ctx.Target, 1);
            }
        }

        static void MissNightCard(Game game, Minion me, int player, CardDef card)
        {
            if (player != me.Owner) game.GainReserve(me.Owner, 1);
        }

        static void MissizFreezzDeath(Game game, Minion me, Source killer)
        {
            // m106 t14: the reserve 5 -> 4 and the card comes back to the hand
            var pl = game.Players[me.Owner];
            if (pl.Reserve >= 1)
            {
                pl.Discard.Remove(me.Card);
                game.Give(me.Owner, me.Card);
                using (game.AllLeaving(new List<Minion>())) pl.Reserve--;             // told after the card
            }
        }

        static bool RadorisOk(Game game, int player) => game.Players[player].Reserve >= 1;

        // Costs 0; 1 AP of the reserve, then all the AP left: +1 AT +1 AR each (m53 t11: '[0 AP] [4 AP]', reserve 5 -> 4
        // before the AP prism; m53 t13: 4 AR).
        static void RadorisPaid(Game game, int p)
        {
            var pl = game.Players[p];
            if (pl.Reserve >= 1) pl.Reserve--;
            pl.Counters["radoris"] = pl.Ap;
            if (game.Stats != null) game.Stats[p].ApSpent += pl.Ap;
            pl.Ap = 0;
        }

        static void Radoris(Game game, PlayCtx ctx)
        {
            var pl = game.Players[ctx.Player];
            if (ctx.How != "play") { pl.Reserve++; RadorisPaid(game, ctx.Player); }        // summoned: the reserve stays
            int n = pl.Counters.Int("radoris");
            if (n != 0 && ctx.Minion != null) game.Buff(ctx.Minion, attack: n, armor: n);
        }

        static void RadoxEot(Game game, Minion me)
        {
            if (game.Players[me.Owner].Reserve >= 1) game.Buff(me, attack: 1, armor: 1);
        }

        static void LomegaEot(Game game, Minion me)
        {
            // m121 t2, t9: 0 -> 1
            if (game.Players[me.Owner].Reserve == 0) game.GainReserve(me.Owner, 1);
        }

        // Empties the reserve; allied minions charge as many cells. The most advanced first (m53
        // t15, m55 t14, m57 t13).
        static void Rollback(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var pl = game.Players[p];
            var n = pl.Reserve;
            pl.Reserve = 0;
            if (n <= 0) return;
            // the match is decided once all have charged (recorded: the second real Dofus fell to the first of them)
            game.Together(() =>
            {
                foreach (var m in game.Allies(p).OrderBy(o => -o.Col * Game.Direction(p)).ThenBy(o => o.Row).ToList()) if (m.Alive && m.OnBoard) game.Charge(m, n, label: "Rollback");
            });
        }

        // Removes one curse from the enemy hand. Not the Curse card of the prisms: both recorded deaths (m80 t11
        // ME, t12 OPP) left the Curse in the player's hand and the hand size as it was. Which cards are 'curses' is not
        // known: nothing happens here.
        static void PocketWatchDeath(Game game, Minion me, Source killer)
        {
            var hand = game.Players[1 - me.Owner].Hand;
            var curse = hand.LastOrDefault(c => c.Name == "Curse");
            if (curse != null) hand.Remove(curse);
        }

        static void Noxine(Game game, PlayCtx ctx)
        {
            var foe = game.Players[1 - ctx.Player];
            if (foe.Reserve >= 1)
            {
                foe.Reserve--;
                game.GainReserve(ctx.Player, 1);
            }
            else game.Dry(1 - ctx.Player);
        }

        // The other spells in hand, cards made during the match too, go back into the deck; then as many minions come from
        // the deck, the first ones from the top. With fewer minions left the hand gets smaller (6 for 6, then 1 for 2 recorded).
        static void Eternity(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var pl = game.Players[p];
            var spells = pl.Hand.Where(c => !c.Def.IsMinion).ToList();
            foreach (var c in spells)
            {
                pl.Hand.Remove(c);
                pl.Deck.Insert(game.Rng.Randrange(pl.Deck.Count + 1), c);
            }
            foreach (var _ in spells) if (game.TakeFromDeck(p, d => d.IsMinion) == null) break;
        }

        const int NECRO_WAIT = 6;

        // Recorded once: a counter from 6, one less at the end of each turn of its owner; the match ended at 3.
        // The damage was seen by a player: 5 to every enemy Dofus. That it starts when the counter reaches 0 is read from the card.
        static void NecronomigoreEot(Game game, int owner, int row)
        {
            var left = game.Dofus[owner][row].Counters;
            int n = left.Int("necronomigore", NECRO_WAIT);
            if (n > 0) left["necronomigore"] = --n;
            if (n > 0) return;
            int foe = 1 - game.Active;
            game.Together(() => { for (int r = Game.ROWS - 1; r >= 0; r--) if (!game.Dofus[foe][r].Destroyed) game.DamageDofus(foe, r, 5, "Necronomigore"); });
        }

        static void Necronomigore(Game game, PlayCtx ctx)
        {
            if (!ctx.TargetDofus.IsNone)
                game.AttachToDofus(ctx.TargetDofus.Owner, ctx.TargetDofus.Row, "Necronomigore", by: ctx.Player);
        }

        // m105 t17: Ush on row 0; the Dofus of row 0 and the destroyed Dofus of row 2 trade places (raw events: 'move
        // Dofus row 0: 0,0 -> 0,2', 'row 2: 0,2 -> 0,0').
        static List<Target> DestroyedDofus(Game game, int player) =>
            Enumerable.Range(0, Game.ROWS).Where(r => game.Dofus[player][r].Destroyed).Select(r => Target.Dofus(player, r)).ToList();

        static void Ush(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var m = ctx.Minion;
            if (m == null) return;
            var gone = Enumerable.Range(0, Game.ROWS).Where(r => r != m.Row && game.Dofus[p][r].Destroyed).ToList();
            if (gone.Count == 0 || game.Dofus[p][m.Row].Destroyed) return;
            game.SwapDofus(p, m.Row, !ctx.TargetDofus.IsNone && gone.Contains(ctx.TargetDofus.Row) ? ctx.TargetDofus.Row : gone[0]);
        }

        static void GrougaPlay(Game game, PlayCtx ctx) => game.SetDofusInvulnerable(ctx.Player, 1);

        static void GrougaEot(Game game, Minion me)
        {
            // until his owner's next turn
            game.SetDofusInvulnerable(me.Owner, 1);
        }

        static void GrougaLeaves(Game game, Minion me)
        {
            if (!game.Allies(me.Owner).Any(o => o.Card == "Grougaloragran#3" && o.Alive)) game.DofusInvulnerable[me.Owner] = -1;
        }

        static List<Target> MajorArachneeTargets(Game game, int player)
        {
            var half = OwnHalf(player);
            return Target.List(game.Minions.Where(m => half.Contains(m.Col) && !(m.Owner != player && game.HasKw(m, "untargetable"))));
        }

        static void ReturnTarget(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null && ctx.Target.Alive)
            {
                // m116 t10: an allied Black Widow
                game.ReturnToHand(ctx.Target, source: ctx.Minion);
            }
        }

        static void Jahash(Game game, PlayCtx ctx)
        {
            var c = game.TakeFromDeck(ctx.Player, d => !d.IsMinion);
            if (c != null) c.CostDelta -= 2;
        }

        static List<Minion> Ghouls(Game game, int p, Minion but = default) => game.Allies(p).Where(m => m != but && m.Alive && game.HasTag(m, "horde")).ToList();

        static void Ghourmand(Game game, PlayCtx ctx)
        {
            // m48 t8: +3 with only Kokoko in play
            if (Ghouls(game, ctx.Player, ctx.Minion).Count == 0) game.Buff(ctx.Minion, attack: 3);
        }

        static void BeefyBat(Game game, PlayCtx ctx)
        {
            // m48 t8: +1 with Ghourmand
            var n = Ghouls(game, ctx.Player, ctx.Minion).Count;
            if (n != 0) game.Buff(ctx.Minion, attack: n);
        }

        // Damage equal to its cost to the other minions of its row: the cost paid, HORDE discount included
        // (m48 t14: 8 AP, 8 damage, its own Bakara too; m88 t10: 10).
        static void Garghoul(Game game, PlayCtx ctx)
        {
            var m = ctx.Minion;
            var n = ctx.Card != null ? game.CostOf(ctx.Player, ctx.Card) : m.Def.Cost;
            var hit = game.RowMinions(m.Row).Where(o => o != m && o.Alive).ToList();
            if (hit.Count > 0 && n > 0) game.DealDamageMany(hit, n, m);
        }

        static bool IsPiwi(Game game, Minion m) => m.Card.Contains("Piwi");

        static void PurplePiwi(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Allies(ctx.Player))
            {
                if (m != ctx.Minion && IsPiwi(game, m)) game.Buff(m, attack: 1, armor: 1);
            }
        }

        static void RedPiwi(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null) game.Buff(ctx.Target, attack: 1);
        }

        static void MilkarPlay(Game game, PlayCtx ctx) => ChargeMp(game, ctx.Minion);

        static void MilkarKill(Game game, Minion me, Minion victim) => ChargeMp(game, me);

        static Action<Game, Minion, Minion> BoowolfKill(string name)
        {
            return (game, me, victim) =>
            {
                if (me.Alive && me.OnBoard) game.Transform(me, name);
            };
        }

        static List<Minion> Vigilantes(Game game, int p, Minion but = default) => game.Allies(p).Where(m => m != but && m.Alive && game.HasTag(m, "vigilante")).ToList();

        static void LardDevil(Game game, PlayCtx ctx) => game.TakeFromDeck(ctx.Player, d => d.Tags.Contains("vigilante"));

        // m121 t9: the enemy Meethaine is repelled from 5,3 to 8,3, then takes 4 (Lard Devil in play).
        static void Shadow(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            if (t == null || !t.Alive) return;
            game.Push(t, 7);
            if (t.Alive && Vigilantes(game, ctx.Player, ctx.Minion).Count > 0) game.DealDamage(t, 4, ctx.Minion);
        }

        static bool At3OrLess(Game game, int player, Minion m) => game.AttackOf(m) <= 3;

        // Marline#2, the 4 AP version (m48 t14): she and the enemy minion trade cells and sides (raw events: both
        // TELEPORT, then 'changes side'); the minion taken does not walk that turn.
        static void MarlineSwap(Game game, PlayCtx ctx)
        {
            var t = ctx.Target;
            var me = ctx.Minion;
            if (t == null || me == null || !t.OnBoard || !me.Alive) return;
            if (game.HasKw(t, "irremovable") && t.Owner != ctx.Player) return;
            game.Swap(me, t);
            if (me.OnBoard && t.OnBoard)
            {
                game.TakeControl(t, ctx.Player);
                game.TakeControl(me, 1 - ctx.Player);
            }
        }

        static void KrissKrass(Game game, PlayCtx ctx) => game.Make(1 - ctx.Player, "Gobbowl Ball");

        static int KrissCost(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player == me.Owner && cdef.Name == "Gobbowl Ball")
            {
                // m89 t9: played for 0 AP
                return 0;
            }
            return cost;
        }

        static void Gobbowl(Game game, PlayCtx ctx)
        {
            // m89 t9, t11: it goes back and forth
            game.Make(1 - ctx.Player, "Gobbowl Ball");
        }

        // m89: the ball reached the opponent during my turn 11; at the end of the opponent's second turn holding it
        // (t12), before the walk, my minions got +2 AT and +1 AR (raw events, 'by Gobbowl Ball') and the ball left that
        // hand (hand 7, Milkar, a Curse, hand 6). Played in the first or second own turn it does nothing of that (m89
        // t9, t9, t11).
        static void GobbowlTimeUp(Game game, int player, Card card)
        {
            if (game.Logging) game.Ev($"    <{player}> Gobbowl Ball: the enemy minions get +2 AT and +1 AR");
            var them = game.Enemies(player).ToList();
            foreach (var m in them) game.Buff(m, attack: 2);
            foreach (var m in them) game.Buff(m, armor: 1);
        }

        // Player p picks up a Loot: a random loot card, and p's Ratchets hit the Dofus. A Golgor in p's hand costs 1 AP
        // less (m107 t9, t10: 'cost -1 ... by Golgor' at each Loot).
        internal static void CollectLoot(Game game, int p, Cell? taken = null)
        {
            foreach (var c in game.Players[p].Hand)
            {
                if (c.Name == "Golgor") c.CostDelta--;
            }
            game.Make(p, game.Rng.Choice(LootItems));
            if (taken is Cell at) game.Objects.Remove(at);          // recorded: before the Ratchets hit
            foreach (var r in game.Allies(p).ToList())
            {
                if (r.Card == "Ratchet" && r.Alive && !r.Silenced && game.Winner == null) game.DamageDofus(1 - p, r.Row, 1, r);
            }
        }

        static bool LootEnter(Game game, GroundObject obj, Minion m)
        {
            if (game.Logging) game.Ev($"    <{m.Owner}> {m.Card} takes the Loot (row {m.Row})");
            CollectLoot(game, m.Owner, m.Cell);
            return false;
        }

        static int LootItemCost(Game game, Minion me, int player, CardDef cdef, int cost)
        {
            if (player == me.Owner && (LootItems.Contains(cdef.Name) || cdef.Tags.Contains("loot_item"))) return 0;
            return cost;
        }

        static void InTheBag(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var c = Game.SummonCol(p);
            var n = 0;
            var turned = new List<Cell>();
            // the empty cells first, then the prisms
            foreach (int r in Enumerable.Range(0, Game.ROWS).Reverse().OrderBy(r => game.Prisms[p][r] ? 1 : 0).ToList())
            {
                var cell = new Cell(c, r);
                if (game.Grid.Has(cell)) continue;
                if (!game.Prisms[p][r]) { game.PlaceObject(cell, "Loot", p); continue; }
                n++;
                game.Transmute(cell, () => game.PlaceObject(cell, "Loot", p));
                turned.Add(cell);
            }
            foreach (var cell in turned) using (game.Laid(cell)) game.Buff(ctx.Minion, attack: 1, armor: 1);
            if (n != 0 && game.Logging) game.Ev($"      <{p}> In the Bag turns {n} Prism(s) into Loot: +{n} AT, +{n} AR");
        }

        static void KipAgau(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var cell = ctx.TargetCell;
            var pr = PrismAt(game, cell);
            if (!pr.IsNone)
            {
                game.Transmute(cell, () => game.PlaceObject(cell, "Loot", pr.Col));      // it belongs to the side of the prism
                if (game.Logging) game.Ev($"      <{p}> Kip Agau turns a Prism into Loot ({cell.Col},{cell.Row})");
            }
        }

        static void LuckyFind(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var cells = OwnHalfFree(game, p);
            var first = ctx.TargetCell;
            if (!cells.Contains(first)) first = cells.Count > 0 ? game.Rng.Choice(cells) : default;
            if (first.IsNone) return;
            game.PlaceObject(first, "Loot", p);
            if (game.Logging) game.Ev($"      <{p}> Loot at {first.Col},{first.Row}");
            var rest = cells.Where(c => c != first).ToList();
            var second = SecondCell(game, p, rest, new List<Cell> { new Cell(first.Col, first.Row + 2), new Cell(first.Col, first.Row - 2) }, "Lucky Find: the second Loot");
            if (!second.IsNone)
            {
                game.PlaceObject(second, "Loot", p);
                if (game.Logging) game.Ev($"      <{p}> Loot at {second.Col},{second.Row}");
            }
        }

        static double LuckyFindValue(Game game, int p, GameAction action)
        {
            // two loot cards to come, which the look-ahead cannot see
            return 3.0;
        }

        static void Outdated(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Enemies(ctx.Player))
            {
                if (m.Mp > 0) game.SetMp(m, 2);
            }
        }

        static void SitStay(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var ms = game.Allies(p).OrderBy(m => -m.Col * Game.Direction(p)).ThenBy(m => m.Row).ToList();
            foreach (var m in ms) game.Buff(m, attack: 1);
            game.Together(() => { foreach (var m in ms) if (m.Alive && game.Winner == null) game.Charge(m, 1, label: "Sit... Stay!"); });
        }

        static void Senility(Game game, PlayCtx ctx)
        {
            foreach (var m in game.Enemies(ctx.Player)) game.Buff(m, attack: -2, temporary: true, turns: 2);
        }

        static Bonus CanneAura(Game game, Minion me) => game.FirstEnemyAhead(me, 8).Minion != null ? Given.Mp1 : null;


        static void ChestDeath(Game game, Minion me, Source killer)
        {
            var cell = new Cell(Game.SummonCol(me.Owner), me.Row);
            if (game.MinionAt(cell) == null && !game.Objects.Has(cell)) game.PlaceObject(cell, "Loot", me.Owner);
        }

        static List<Target> LootCells(Game game, int player) =>
            (from it in game.Objects.Items() where it.Value.Name == "Loot" select it.Cell).OrderBy(x => x).Select(Target.At).ToList();

        static void Snoofle(Game game, PlayCtx ctx)
        {
            var cells = (from it in game.Objects.Items() where it.Value.Name == "Loot" && it.Value.Owner == ctx.Player select it.Cell).OrderBy(x => x).ToList();
            if (!ctx.TargetCell.IsNone) cells = new List<Cell> { ctx.TargetCell };           // the one the player points at
            if (cells.Count > 0)
            {
                game.Objects.Remove(game.Rng.Choice(cells));
                CollectLoot(game, ctx.Player);
            }
        }

        // Any cell of the board: the minion on it, or the free cell (m107 t14: 2,2, a free cell on the caster's side;
        // m87 t13: 1,3, under an enemy Golden Bow Meow).
        static List<Target> ShakerTargets(Game game, int player)
        {
            var found = new List<Target>();
            for (int c = 1; c < 9; c++)
            {
                for (int r = 0; r < Game.ROWS; r++)
                {
                    var m = game.MinionAt(c, r);
                    if (m == null) found.Add(Target.At(c, r));
                    else if (!(m.Owner != player && game.HasKw(m, "untargetable"))) found.Add(m);
                }
            }
            return found;
        }

        // 3 damage to the enemy minions of the row (m107 t14: three of them, m47 t5, m87 t13), then an allied Loot on
        // the cell when it is free.
        static void ShovelShaker(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var cell = !ctx.TargetCell.IsNone ? ctx.TargetCell : ctx.Target != null ? ctx.Target.Cell : default;
            if (cell.IsNone) return;
            var hit = game.Enemies(p).Where(m => m.Row == cell.Row).ToList();
            if (hit.Count > 0) game.DealDamageMany(hit, 3, "Shovel Shaker");
            if (game.MinionAt(cell) == null && !game.Objects.Has(cell)) game.PlaceObject(cell, "Loot", p);
        }

        static List<Target> EnutrofAllies(Game game, int player) => Target.List(game.Allies(player).Where(m => m.Def.God == "Enutrof"));

        static void Transdrhellzerker(Game game, PlayCtx ctx)
        {
            // m50 t7 Canne Jalman, m107 t3 Belgodass, t15 Kip Agau: the Drhellzerker walks that same turn when the
            // Enutrof had arrived earlier (m107 t3)
            if (ctx.Target != null && ctx.Target.Alive) game.Transform(ctx.Target, "Drhellzerker", source: "Transdrhellzerker");
        }

        static void Breeding(Game game, PlayCtx ctx)
        {
            for (int i = 0; i < 2; i++) game.Make(ctx.Player, "Armored Young Drheller");
        }

        static void AydAnyDeath(Game game, Minion me, Minion dead, Source killer)
        {
            // m50 t7: an Armored Young Drheller dies, the other one gets +1 AT +1 AR; Canne Jalman's death (t6) gave
            // nothing
            if (dead.Owner == me.Owner && dead != me && dead.Card.Contains("Drheller")) game.Buff(me, attack: 1, armor: 1);
        }

        static List<Cell> SamsonCells(Game game, int player)
        {
            var loot = (from it in game.Objects.Items() where it.Value.Name == "Loot" && it.Value.Owner == player select it.Cell).ToList();
            return game.SummonCells(player).Concat(loot.Where(c => !game.Grid.Has(c)).ToList()).ToList();
        }

        // m87 t9: Kibri on 1,2; the Curse prism of 1,1 goes and the three other allied minions get +1 AT +1 AR. The
        // player chooses the prism (second cell of the play).
        static void Kibri(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var pr = PrismAt(game, ctx.TargetCell);
            if (pr.IsNone || pr.Col != p)
            {
                var rows = Enumerable.Range(0, Game.ROWS).Where(r => game.Prisms[p][r]).ToList();
                if (rows.Count == 0) return;
                pr = new Cell(p, rows[0]);
            }
            game.RemovePrism(pr.Col, pr.Row);
            foreach (var m in game.Allies(p))
            {
                if (m != ctx.Minion) game.Buff(m, attack: 1, armor: 1);
            }
        }

        static List<Target> OwnPrisms(Game game, int player)
        {
            return new[] { 2, 1, 3, 0, 4 }.Where(r => game.Prisms[player][r]).Select(r => Target.At(Game.SummonCol(player), r)).ToList();
        }

        static void ChestankhamunKill(Game game, Minion me, Minion victim)
        {
            var cell = new Cell(victim.Col, victim.Row);
            if (game.MinionAt(cell) == null && !game.Objects.Has(cell)) game.PlaceObject(cell, "Loot", me.Owner);
        }

        static void ForbankAfterWalk(Game game, Minion me)
        {
            // m107 t8 to t10: after the walk a Loot lies on the cell in front of him, which he takes on his next walk
            var cell = new Cell(me.Col + Game.Direction(me.Owner), me.Row);
            if (1 <= cell.Col && cell.Col <= 8 && game.MinionAt(cell) == null && !game.Objects.Has(cell))
                game.PlaceObject(cell, "Loot", me.Owner);
        }

        static void BelgodassDamage(Game game, Minion me, int amount, Source source)
        {
            // m107 t12: Maine Goon kills Belgodass and dies in the same fight; it is still silenced
            if (source.Minion != null && !source.Is(me))
            {
                // it has left already: only the server's message is left
                if (source.Minion.Dead)
                {
                    if (game.Logging) game.Ev($"      <{source.Minion.Owner}> {source.Minion.Card} is silenced");
                    source.Minion.Silenced = true;
                }
                game.Silence(source.Minion);
            }
        }

        static void CatchUp(Game game, PlayCtx ctx)
        {
            foreach (var q in new[] { ctx.Player, 1 - ctx.Player })
            {
                var n = 5 - game.Players[q].Hand.Count;
                if (n > 0) game.Draw(q, n);
            }
        }

        // m46 t9: the player, with 5 minions in play, mills 5.
        static void Rascal(Game game, PlayCtx ctx)
        {
            foreach (var q in new[] { ctx.Player, 1 - ctx.Player })
            {
                game.Mill(q, game.Allies(q).Count);
            }
        }

        static void Swindler(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            var deck = game.Players[1 - p].Deck;
            if (deck.Count > 0)
            {
                var c = deck.TakeAt(deck.Count - 1);
                if (game.Logging) game.Ev($"    <{p}> draws from the opponent's deck");
                game.Give(p, c.Name);
            }
            // m46 t10: 'draws Untamed Recruit'
            game.Draw(1 - p, 1);
        }

        static void Greed(Game game, PlayCtx ctx)
        {
            foreach (var c in game.Players[ctx.Player].Hand) c.CostDelta--;
        }

        static void AncestralVitality(Game game, PlayCtx ctx)
        {
            // m47 t8; recorded: a wall counts them too, and still does not walk
            foreach (var m in game.Minions) game.SetMp(m, 4);
        }

        static void Alibert(Game game, PlayCtx ctx) => game.Make(ctx.Player, "Frying Pan");

        static void NoxDeath(Game game, Minion me, Source killer)
        {
            var pl = game.Players[me.Owner];
            var n = pl.Reserve;
            if (n > 0)
            {
                game.DealDamageMany(game.Enemies(me.Owner), n, me);
                // The reserve is spent after all that comes of the damage, and not at all when a Belgodass that it killed
                // silenced the Nox meanwhile (both recorded).
                game.SettleInside();
                if (!me.Silenced) pl.Reserve = 0;
            }
        }

        static Bonus SkidmonkAura(Game game, Minion me, Minion other) => other.Owner == me.Owner ? Given.Attack1 : null;

        static void Maskemane(Game game, PlayCtx ctx) => game.Draw(1 - ctx.Player, 5);

        static double MaskemaneValue(Game game, int p, GameAction action)
        {
            var n = game.Players[1 - p].Hand.Count;
            // cards over the limit are burnt
            return 4.5 + (n > 5 ? 1.5 * (n - 5) : 0.0);
        }

        static int ArpagoneCost(Game game, int player, int cost) => cost - game.Enemies(player).Count;

        static void WobotDeath(Game game, Minion me, Source killer)
        {
            game.Summon(me.Owner, "Wabbit", new Cell(me.Col, me.Row));
        }

        // APPEARANCE: summons `name` on the cell of the summoning zone the player chose (the raw play events carry it:
        // Strawberry Jelly m32 t2, Amalia m23 t11); a random one when the minion was itself summoned or the cell is no
        // longer free.
        static Action<Game, PlayCtx> SummonOnChosenCell(string name)
        {
            return (game, ctx) =>
            {
                var cell = ctx.TargetCell;
                if (cell.IsNone || game.MinionAt(cell) != null) cell = game.RandomSummonCell(ctx.Player);
                game.Summon(ctx.Player, name, cell);
            };
        }

        static List<Minion> OtherJellies(Game game, Minion me) => game.Allies(me.Owner).Where(m => m != me && m.Alive && game.HasTag(m, "jelly")).ToList();

        static void BlueJellyEnter(Game game, Minion me, Minion entering, string how)
        {
            // m32 t7: Emperor Jellix is played, Blue Raspberry Jelly goes from 2 AT to 3 and gets 1 AR
            if (how != "transform" && game.HasTag(entering, "jelly")) game.Buff(me, attack: 1, armor: 1);
        }

        static void EmperorDamage(Game game, Minion me, int amount, Source source)
        {
            if (!me.Alive) return;
            var cells = (from it in new[] { new Cell(1, 0), new Cell(-1, 0), new Cell(0, 1), new Cell(0, -1) } select new Cell(me.Col + it.Col, me.Row + it.Row)).ToList();
            cells = cells.Where(c => 1 <= c.Col && c.Col <= 8 && 0 <= c.Row && c.Row < Game.ROWS && game.MinionAt(c) == null).ToList();
            if (cells.Count > 0) game.Summon(me.Owner, game.Rng.Choice(JellyPool), game.Rng.Choice(cells));
        }

        static void LemonJelly(Game game, PlayCtx ctx)
        {
            var p = ctx.Player;
            game.Together(() =>
            {
                foreach (var m in OtherJellies(game, ctx.Minion).OrderBy(o => -o.Col * Game.Direction(p)).ThenBy(o => o.Row).ToList()) if (game.Winner == null) ChargeMp(game, m);
            });
        }

        static void MintJelly(Game game, PlayCtx ctx)
        {
            foreach (var m in OtherJellies(game, ctx.Minion)) game.Buff(m, mp: 1);
        }

        static void InkJellyDeath(Game game, Minion me, Source killer)
        {
            foreach (var m in OtherJellies(game, me)) game.Buff(m, attack: 1, armor: 1);
        }

        static void SugaryJelly(Game game, PlayCtx ctx)
        {
            for (int i = 0; i < 2; i++) game.TakeFromDeck(ctx.Player, d => d.Tags.Contains("jelly"));
        }

        static void Albinarachnee(Game game, PlayCtx ctx)
        {
            if (ctx.Target != null)
            {
                // m32 t9
                game.ReturnToHand(ctx.Target, source: ctx.Minion);
            }
        }

        static void ChaferArcher(Game game, PlayCtx ctx)
        {
            var cell = ctx.TargetCell;
            if (cell.IsNone || game.Objects.Has(cell) || game.MinionAt(cell) != null)
            {
                var cells = OwnHalfFree(game, ctx.Player);
                cell = cells.Count > 0 ? game.Rng.Choice(cells) : default;
            }
            if (!cell.IsNone) game.PlaceObject(cell, "Pile of Bones", ctx.Player);
        }

        static void Ghoul(Game game, PlayCtx ctx) => game.TakeFromDeck(ctx.Player, d => d.Tags.Contains("ghoul"));

        public static CardSet Set()
        {
            var set = new CardSet { Name = "XelorFecaEnutrof", Notes = notes };
            set.Cards.AddRange(new[]
            {
                new CardDef("New Wave", 4)
                { Tags = { "feca" }, God = "Feca", Rarity = "uncommon", OnPlay = NewWave, Hint = new Hint { Order = 5, Value = NewWaveValue, Mulligan = "keep" } },
                new CardDef("Burning Glyph", 4)
                { Tags = { "feca", "glyph" }, God = "Feca", Rarity = "uncommon", TargetsFrom = GlyphCells, OnPlay = BurningGlyph, Hint = new Hint { Pointless = GlyphForNobody, TargetValue = GlyphTv(0.3, -0.3), NeedsEnemies = 1 } },
                new CardDef("Renewal Glyph", 5)
                { Tags = { "feca", "glyph" }, God = "Feca", TargetsFrom = GlyphCells, OnPlay = RenewalGlyph, Hint = new Hint { TargetValue = GlyphTv(0.2, 0.2) } },
                new CardDef("Death Glyph", 7)
                { Tags = { "feca", "glyph" }, God = "Feca", Rarity = "krosmic", TargetsFrom = GlyphCells, OnPlay = DeathGlyph, Hint = new Hint { Pointless = GlyphForNobody, TargetValue = GlyphTv(0.4, -0.4), NeedsEnemies = 1 } },
                new CardDef("Retreat Glyph", 2)
                { Tags = { "feca", "glyph" }, God = "Feca", Rarity = "rare", TargetsFrom = GlyphCells, OnPlay = RetreatGlyph, Hint = new Hint { Pointless = GlyphForNobody, TargetValue = GlyphTv(0.3, -0.3) } },
                new CardDef("Lethargy Glyph", 2)
                { Tags = { "feca", "glyph" }, God = "Feca", TargetsFrom = GlyphCells, OnPlay = LethargyGlyph, Hint = new Hint { Pointless = GlyphForNobody, TargetValue = GlyphTv(0.3, -0.3), NeedsEnemies = 1 } },
                new CardDef("Warning", 2)
                { Tags = { "feca" }, God = "Feca", Rarity = "uncommon", TargetsFrom = WarningCols, OnPlay = Warning },
                new CardDef("Meteorite Shower", 2)
                { Tags = { "feca" }, God = "Feca", TargetsFrom = ArmoredAllies, OnPlay = Meteorite, Hint = new Hint { NeedsEnemies = 1, Random = true } },
                new CardDef("Feca Shield", 2)
                { Tags = { "feca" }, God = "Feca", Target = "minion", OnPlay = FecaShield, Hint = new Hint { TargetValue = AllyTv, NeedsAllies = 1 } },
                new CardDef("Dieter Gent", 1, 1, 1)
                { Keywords = { "rallying", "shield" }, Tags = { "feca" }, God = "Feca", OnPlay = Rallying() },
                new CardDef("Lynn Dakartta", 2, 2, 1, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "uncommon", OnPlay = Rallying(Lynn) },
                new CardDef("Jade", 3, 2, 4)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "uncommon", OnPlay = Rallying(), OnEndOfTurn = JadeEot },
                new CardDef("Igor Tex", 3, 3, 3, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "uncommon", OnPlay = Rallying(), OnRally = IgorRally },
                new CardDef("Gwavah", 3, 3, 4)
                { Keywords = { "piercing", "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "uncommon", OnPlay = Rallying() },
                new CardDef("Jeanne Kholmine", 4, 3, 3, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "rare", Target = "ally", OnPlay = Rallying(Jeanne) },
                new CardDef("Melita", 4, 3, 3, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "uncommon", TargetsFrom = MelitaCells, AnyCell = true, OnPlay = Rallying(Melita), Hint = new Hint { TargetValue = MelitaTv } },
                new CardDef("Armored Alchemist", 5, 5, 4)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "rare", OnPlay = Rallying(), CostAura = AlchemistCost },
                new CardDef("Doo Rex", 5, 3, 5, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "rare", OnPlay = Rallying(), OnRallied = DooRallied },
                new CardDef("Hardened Hero", 5, 5, 4, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "krosmic", OnPlay = Rallying(), OnAnyDamage = HardenedAnyDamage },
                new CardDef("Byron Llyoung", 7, 4, 8, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "rare", OnPlay = Rallying(Byron) },
                new CardDef("Crail", 7, 5, 6, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "krosmic", OnPlay = Rallying(Crail) },
                new CardDef("Anonymous Executioner", 7, 5, 5, 2)
                { Keywords = { "necro", "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "rare", OnPlay = Rallying(AnonymousExecutioner) },
                new CardDef("Indoctrinated Champion", 4, 3, 4, 2)
                { Keywords = { "necro", "rallying" }, Tags = { "feca" }, God = "Feca", Rarity = "uncommon", OnPlay = Rallying(Indoctrinated) },
                new CardDef("Saul Armissyl", 2, 2, 2, 2)
                { Keywords = { "rallying" }, Tags = { "feca" }, God = "Feca", TargetsFrom = SaulTargets, OnPlay = Rallying(Saul), Hint = new Hint { TargetValue = AllyTv } },
                new CardDef("Crashing Wave", 6)
                { Tags = { "feca" }, God = "Feca", Rarity = "rare", Target = "minion", OnPlay = CrashingWave, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Feca Master", 8) { Tags = { "feca" }, God = "Feca", Rarity = "krosmic", OnPlay = FecaMaster },
                new CardDef("Break", 3)
                { Tags = { "feca" }, God = "Feca", Target = "minion", OnPlay = Break, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Glyph", 0) { Tags = { "feca", "glyph" }, God = "Feca", Token = true, TargetsFrom = GlyphCells, OnPlay = GlyphCard },
                new CardDef("Rearrangement", 1) { Tags = { "feca" }, God = "Feca", Rarity = "uncommon", OnPlay = Rearrangement },
                new CardDef("Desynchronization", 0)
                { Tags = { "xelor" }, God = "Xelor", Rarity = "uncommon", Target = "enemy", CanPlay = DesyncOk, OnPlay = Desync, Hint = new Hint { Order = 95, Value = DesyncValue } },
                new CardDef("Hand", 3) { Tags = { "xelor" }, God = "Xelor", Target = "enemy", OnPlay = Hand },
                new CardDef("Temporal Burn", 3) { Tags = { "xelor" }, God = "Xelor", Target = "enemy", OnPlay = TemporalBurn },
                new CardDef("Temporal Dust", 5) { Tags = { "xelor" }, God = "Xelor", Rarity = "uncommon", Target = "enemy", OnPlay = TemporalDust },
                new CardDef("Devotion", 8)
                { Tags = { "xelor" }, God = "Xelor", Rarity = "krosmic", Target = "minion", OnPlay = Devotion, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Sinistro", 4)
                { Tags = { "sinistro", "xelor" }, God = "Xelor", Rarity = "uncommon", Target = "ally_dofus", OnPlay = SinistroPlay, OnDofusEndOfTurn = SinistroEot, Hint = new Hint { Value = SinistroValue, TargetValue = SinistroTv } },
                new CardDef("Teleportation", 5)
                { Tags = { "xelor" }, God = "Xelor", Rarity = "rare", TargetsFrom = TeleportTargets, OnPlay = Teleportation, Hint = new Hint { Hold = 3.0 } },
                new CardDef("Mummy", 2, 2, 2) { Tags = { "xelor" }, God = "Xelor", Token = true, OnDamage = MummyDamage },
                new CardDef("Quartz", 3, 2, 3) { Tags = { "xelor" }, God = "Xelor", OnDeath = SummonMummyOnDeath },
                new CardDef("Corum", 6, 6, 4) { Tags = { "xelor" }, God = "Xelor", OnDeath = SummonMummyOnDeath },
                new CardDef("Ayt Diod", 5, 1, 4)
                { Tags = { "xelor" }, God = "Xelor", Rarity = "uncommon", Target = "ally_dofus", OnPlay = AytDiod, Hint = new Hint { TargetValue = SinistroTv, Value = SinistroValue } },
                new CardDef("Instantina", 7, 5, 6) { Tags = { "xelor" }, God = "Xelor", Rarity = "krosmic", Target = "enemy", OnPlay = Instantina },
                new CardDef("Master Teller", 6, 3, 4) { Keywords = { "necro" }, Tags = { "xelor" }, God = "Xelor", Rarity = "rare", OnPlay = MasterTeller },
                new CardDef("Casey Yoh", 4, 2, 5) { Tags = { "xelor" }, God = "Xelor", Rarity = "uncommon", OnPlay = Casey },
                new CardDef("Patek Tag", 1, 1, 2) { Tags = { "xelor" }, God = "Xelor", Rarity = "uncommon", TargetsFrom = PrismTargets(false), OnPlay = Patek },
                new CardDef("Sarcophagus", 2) { Tags = { "xelor" }, God = "Xelor", OnPlay = Sarcophagus },
                new CardDef("Embalming", 1) { Tags = { "xelor" }, God = "Xelor", Target = "ally", OnPlay = Embalming, Hint = new Hint { Hold = 2.0 } },
                new CardDef("Dente Letyme", 4, 4, 3) { Tags = { "xelor" }, God = "Xelor", DynamicCost = DenteCost },
                new CardDef("Exactitude", 2) { Tags = { "xelor" }, God = "Xelor", OnPlay = Exactitude },
                new CardDef("Frostbite", 0) { Tags = { "xelor" }, God = "Xelor", CanPlay = DesyncOk, OnPlay = Frostbite, Hint = new Hint { Order = 99 } },
                new CardDef("Gravity", 1) { Tags = { "xelor" }, God = "Xelor", Target = "minion", OnPlay = Gravity, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Miss Night", 4, 3, 4) { Tags = { "xelor" }, God = "Xelor", OnCardAnnounced = MissNightCard },
                new CardDef("Missiz Freezz", 3, 3, 4) { Tags = { "xelor" }, God = "Xelor", OnDeath = MissizFreezzDeath, Rests = true },
                new CardDef("Radoris Montrouge", 0, 1, 1) { Tags = { "xelor" }, God = "Xelor", CanPlay = RadorisOk, OnPaid = RadorisPaid, OnPlay = Radoris, Hint = new Hint { Order = 95 } },
                new CardDef("Radox", 2, 1, 1) { Tags = { "xelor" }, God = "Xelor", OnEndOfTurn = RadoxEot },
                new CardDef("Lomega", 2, 2, 2) { Tags = { "xelor" }, God = "Xelor", OnEndOfTurn = LomegaEot },
                new CardDef("Rollback", 8) { Tags = { "xelor" }, God = "Xelor", Rarity = "krosmic", OnPlay = Rollback, Hint = new Hint { NeedsAllies = 2 } },
                new CardDef("Pocket Watch Maker", 5, 4, 4) { Keywords = { "necro" }, Tags = { "xelor" }, God = "Xelor", OnDeath = PocketWatchDeath },
                new CardDef("Eternity", 2) { Tags = { "xelor" }, God = "Xelor", OnPlay = Eternity },
                new CardDef("Noxine", 2, 1, 2) { OnPlay = Noxine },
                new CardDef("Grougaloragran#3", 9, 6, 6) { OnPlay = GrougaPlay, OnEndOfTurn = GrougaEot, OnLeave = GrougaLeaves },
                new CardDef("Ush#1", 3, 4, 3) { TargetsFrom = DestroyedDofus, TargetRequired = false, OnPlay = Ush },
                new CardDef("Major Arachnee", 6, 4, 5) { TargetsFrom = MajorArachneeTargets, OnPlay = ReturnTarget },
                new CardDef("Necronomigore", 5) { Token = true, Target = "ally_dofus", OnPlay = Necronomigore, OnDofusEndOfTurn = NecronomigoreEot,
                    Hint = new Hint { Value = (g, p, a) => 6, TargetValue = (g, p, t) => t.Target.Kind == 'd' ? g.Dofus[t.Target.A][t.Target.B].Life : 0 } },
                new CardDef("Jahash#1", 5, 4, 4) { OnPlay = Jahash },
                new CardDef("Bat", 2, 2, 2) { Tags = { "ghoul", "horde" } },
                new CardDef("Beefy Bat", 6, 2, 6) { Rarity = "uncommon", Tags = { "ghoul", "horde" }, OnPlay = BeefyBat },
                new CardDef("Ghourmand", 4, 2, 3) { Tags = { "ghoul", "horde" }, OnPlay = Ghourmand },
                new CardDef("Garghoul", 12, 7, 8, 2) { Rarity = "krosmic", Tags = { "ghoul", "horde" }, OnPlay = Garghoul },
                new CardDef("Purple Piwi", 3, 3, 2, 4) { Tags = { "piwi" }, OnPlay = PurplePiwi },
                new CardDef("Red Piwi", 3, 3, 2, 4) { Tags = { "piwi" }, Target = "minion", OnPlay = RedPiwi },
                new CardDef("Milkar", 10, 7, 7, 2) { OnPlay = MilkarPlay, OnKill = MilkarKill },
                new CardDef("Miliboowerewolf", 3, 3, 3) { OnKill = BoowolfKill("Boowolf") },
                new CardDef("Boowolf", 5, 4, 4) { Rarity = "uncommon", OnKill = BoowolfKill("Alpha Boowolf") },
                new CardDef("Lard Devil", 4, 3, 3) { Tags = { "vigilante" }, OnPlay = LardDevil },
                new CardDef("Shadow", 6, 4, 5) { Tags = { "vigilante" }, Target = "minion", OnPlay = Shadow },
                new CardDef("Kriss Krass#3", 6, 5, 7) { Rarity = "infinite", OnPlay = KrissKrass, CostAura = KrissCost },
                new CardDef("Gobbowl Ball", 2) { Token = true, OnPlay = Gobbowl, Turns = 2, OnTimeUp = GobbowlTimeUp },
                new CardDef("Sambalinette", 2, 2, 2) { Resistance = 1, Tags = { "enutrof" }, God = "Enutrof" },
                new CardDef("Canne Jalman", 4, 5, 5, 2) { Tags = { "enutrof" }, God = "Enutrof", Rarity = "uncommon", SelfAura = CanneAura },
                new CardDef("In the Bag", 7, 4, 6) { Tags = { "enutrof" }, God = "Enutrof", Rarity = "krosmic", OnPlay = InTheBag },
                new CardDef("Outdated Champion", 4, 3, 4) { Keywords = { "necro" }, Tags = { "enutrof" }, God = "Enutrof", Rarity = "rare", OnPlay = Outdated },
                new CardDef("Kip Agau", 3, 4, 3) { Tags = { "enutrof" }, God = "Enutrof", Rarity = "rare", TargetsFrom = PrismOrDrheller, OnPlay = KipAgau },
                new CardDef("Toot", 2, 2, 2) { Tags = { "enutrof" }, God = "Enutrof", Rarity = "uncommon", CostAura = LootItemCost },
                new CardDef("Ratchet", 5, 2, 5) { Tags = { "enutrof" }, God = "Enutrof" },
                new CardDef("Sit… Stay!", 4) { Tags = { "enutrof" }, God = "Enutrof", Rarity = "rare", OnPlay = SitStay, Hint = new Hint { NeedsAllies = 2 } },
                new CardDef("Lucky Find", 1)
                { Tags = { "enutrof" }, God = "Enutrof", Rarity = "uncommon", TargetsFrom = OwnHalfTargets, Puts = true, TargetRequired = false, OnPlay = LuckyFind, Hint = new Hint { Value = LuckyFindValue } },
                new CardDef("Senility", 4) { Tags = { "enutrof" }, God = "Enutrof", OnPlay = Senility, Hint = new Hint { NeedsEnemies = 2 } },
                new CardDef("Shovel Kiss", 3) { Tags = { "enutrof" }, God = "Enutrof", Target = "enemy", OnPlay = Dmg(3, "Shovel Kiss") },
                new CardDef("Shovel Shaker", 4)
                { Tags = { "enutrof" }, God = "Enutrof", TargetsFrom = ShakerTargets, OnPlay = ShovelShaker, Hint = new Hint { NeedsEnemies = 1 } },
                new CardDef("Transdrhellzerker", 2) { Tags = { "enutrof" }, God = "Enutrof", TargetsFrom = EnutrofAllies, OnPlay = Transdrhellzerker },
                new CardDef("Drhellzerker", 3, 5, 5, 2) { Token = true },
                new CardDef("Breeding", 1) { Tags = { "enutrof" }, God = "Enutrof", OnPlay = Breeding },
                new CardDef("Armored Young Drheller", 1, 2, 1, 2) { Token = true, OnAnyDeath = AydAnyDeath },
                new CardDef("Samson Deur", 4, 2, 3, 4) { Tags = { "enutrof" }, God = "Enutrof", Cells = SamsonCells },
                new CardDef("Kibri", 5, 3, 4) { Tags = { "enutrof" }, God = "Enutrof", TargetsFrom = OwnPrisms, OnPlay = Kibri },
                new CardDef("Decrepit Champion", 5, 4, 7, 2) { Keywords = { "irremovable", "necro" }, Tags = { "enutrof" }, God = "Enutrof" },
                new CardDef("Forbank", 3, 2, 4, 2) { Tags = { "enutrof" }, God = "Enutrof", OnAfterWalk = ForbankAfterWalk },
                new CardDef("Golgor", 7, 4, 6) { Tags = { "enutrof" }, God = "Enutrof" },
                new CardDef("Belgodass", 1, 1, 3) { Tags = { "enutrof" }, God = "Enutrof", OnDamage = BelgodassDamage },
                new CardDef("Catch-Up", 2) { Tags = { "enutrof" }, God = "Enutrof", OnPlay = CatchUp },
                new CardDef("Rascal", 3) { Tags = { "enutrof" }, God = "Enutrof", OnPlay = Rascal },
                new CardDef("Swindler", 3) { Tags = { "enutrof" }, God = "Enutrof", OnPlay = Swindler },
                new CardDef("Greed", 3) { Tags = { "enutrof" }, God = "Enutrof", OnPlay = Greed },
                new CardDef("Ancestral Vitality", 3) { Tags = { "enutrof" }, God = "Enutrof", OnPlay = AncestralVitality },
                new CardDef("Chestankhamun", 7, 6, 3, 2) { Resistance = 2, OnKill = ChestankhamunKill },
                new CardDef("Corrupted Drheller", 6, 3, 6, 2)
                { OnDraw = (g, me, p) => { if (p == me.Owner) g.DealDamageMany(g.RowMinions(me.Row).Where(m => m != me), 1, me); } },
                new CardDef("Shovel", 2) { Token = true, Tags = { "loot_item" }, Target = "enemy", OnPlay = Dmg(2, "Shovel") },
                new CardDef("Big-Locked Chest", 3, 3, 2) { Resistance = 1, OnDeath = ChestDeath },
                new CardDef("Snoofle", 3, 3, 3) { TargetsFrom = LootCells, TargetRequired = false, OnPlay = Snoofle },
                new CardDef("Black Tiwabbit", 1, 1, 1) { Target = "enemy", OnPlay = Dmg(1, "Black Tiwabbit") },
                new CardDef("Bump#3", 6, 4, 4)
                { Keywords = { "rallying" }, Rarity = "infinite", Tags = { "forgotten", "glyph_armor" }, OnPlay = Rallying(Bump), Hint = new Hint { NeedsAllies = 2, Order = 70 } },
                new CardDef("Alibert#2", 3, 2, 4) { Rarity = "infinite", OnPlay = Alibert },
                new CardDef("Nox#2", 5, 3, 5) { Rarity = "infinite", OnDeath = NoxDeath },
                new CardDef("Skidmonk", 6, 4, 5, 2) { Aura = SkidmonkAura },
                new CardDef("Psychopath Maskemane", 6, 3, 4) { Rarity = "infinite", OnPlay = Maskemane, Hint = new Hint { Value = MaskemaneValue } },
                new CardDef("Arpagone#3", 9, 8, 8) { Rarity = "infinite", DynamicCost = ArpagoneCost },
                new CardDef("Wobot 02", 7, 5, 4, 2) { Rarity = "rare", OnDeath = WobotDeath },
                new CardDef("Wabbit", 3, 3, 4),
                new CardDef("Wild Gobball", 4, 5, 4),
                new CardDef("Strawberry Jelly", 3, 2, 3, 2) { Tags = { "jelly" }, TargetsFrom = ZoneTargets, OnPlay = SummonOnChosenCell("Gelatine") },
                new CardDef("Gelatine", 1, 2, 1, 2) { Tags = { "jelly" }, Token = true },
                new CardDef("Blue Raspberry Jelly", 2, 2, 1, 2) { Tags = { "jelly" }, Rarity = "uncommon", AnswersLast = true, OnAllyEnter = BlueJellyEnter },
                new CardDef("Emperor Jellix", 6, 3, 6, 2) { Tags = { "jelly" }, Rarity = "krosmic", OnDamage = EmperorDamage, Hint = new Hint { Random = true } },
                new CardDef("Lemon Jelly", 4, 2, 4, 2) { Tags = { "jelly" }, OnPlay = LemonJelly },
                new CardDef("Mint Jelly", 3, 2, 3, 2) { Tags = { "jelly" }, Rarity = "uncommon", OnPlay = MintJelly },
                new CardDef("Ink Jelly", 2, 2, 2, 2) { Tags = { "jelly" }, Rarity = "rare", OnDeath = InkJellyDeath },
                new CardDef("Sugary Jelly", 4, 3, 3, 2) { Tags = { "jelly" }, Rarity = "uncommon", OnPlay = SugaryJelly },
                new CardDef("Albinarachnee", 4, 2, 3) { Rarity = "uncommon", Target = "ally", OnPlay = Albinarachnee, Hint = new Hint { Hold = 2.0 } },
                new CardDef("Chafer Archer", 2, 2, 1)
                { Range = 2, Keywords = { "pile_of_bones" }, Tags = { "chafer" }, TargetsFrom = OwnHalfTargets, Puts = true, OnPlay = ChaferArcher },
                new CardDef("Ghoul", 4, 2, 2) { Rarity = "uncommon", Tags = { "ghoul", "horde" }, OnPlay = Ghoul },
                new CardDef("Nox#3", 9, 5, 7) { Rarity = "infinite", CostAura = Nox9Cost },
                new CardDef("Marline#2", 4, 2, 3) { Rarity = "infinite", Target = "enemy", TargetFilter = At3OrLess, OnPlay = MarlineSwap },
                new CardDef("Adamai#3", 8, 5, 5) { Rarity = "infinite", Tags = { "tofu_brotherhood" }, Target = "minion", OnPlay = ReturnTarget },
                new CardDef("Kriss Krass#1", 4, 3, 5) { Rarity = "infinite", OnPlay = KrissKrass, CostAura = KrissCost },
                new CardDef("Kriss Krass#2", 5, 4, 6) { Rarity = "infinite", OnPlay = KrissKrass, CostAura = KrissCost },
            });
            set.Objects["Glyph"] = GlyphEnter;
            set.Objects["Loot"] = LootEnter;
            return set;
        }

        static readonly string[] notes =
        {
            "RALLYING: the engine's game.rally, called when the minion is played from hand, before its APPEARANCE (m15 t7: Bump runs to Jade, then gives the armor; m40 t8: Byron Llyoung counts the armor he picked up on the way). Igor Tex's +1 MP and Doo Rex's shield need the two minions to end on the same column (m40 t6: Melita stopped behind an enemy, no rally). The minion runs to the NEAREST RALLYING ally ahead on an adjacent row (m65 t10, m109 t11), and every RALLYING ally on an adjacent row of the column it ends on is rallied (m58 t7: two rally events).",
            "Feca cards of matches 46 to 123. Anonymous Executioner: a second Orb with 3 allied Glyphs or more (never seen with 3). Indoctrinated Champion and Feca Master: a 'shield' on a Dofus is the engine's Dofus counter 'shield', which takes the next hit (no recorded hit on a shielded Dofus). Saul Armissyl: +2 AR to another minion of either side (m58 t6: an ally). Crashing Wave: damage = allied Glyphs on the board (m58 t10). Break: all AR, then 2 damage (m109 t10). Rearrangement: allied Glyphs leave the board, one 0 AP 'Glyph' card each (m109 t10: both played again the same turn).",
            "Glyph (ground object): a Glyph card puts a Glyph on a free cell with no object of the own half (all 44 recorded ones; a prism on that cell is destroyed: m15 t5), then applies its effect to the minions on the 8 cells around it, of both sides (m34 t6: Burning Glyph killed one of the caster's own minions; m15 t4: a diagonal neighbour). An allied Feca minion that arrives on it or walks over it gains as many AR as there are rows with an allied Glyph, and the Glyph stays (m40: the Glyph of 4,0 gave +2 on turn 6 and +3 on turn 8; m15 t11, t12: +4, +5). An enemy minion that walks on it destroys it (m15 t7, m34 t13). Other allied minions walk over it and nothing happens (m15 t11: Alibert). Bump counts as a Feca (m15 t7: +2).",
            "Burning Glyph: 3 damage (matches 15 and 34). Death Glyph: destroys. Lethargy Glyph: stuns (m40 t5: the stunned minion skipped one walk). Renewal Glyph: 1 card per minion around, of either side (m15 t10: 2 cards with one minion of each side; t11, t13: 3).",
            "Retreat Glyph: each minion around is repelled 3 cells towards its own Dofus, whichever side of the Glyph it stands on, stopping at the first obstacle (m109 t6: Jade 5,4 -> 2,4 over the Glyph on 4,4, Gwavah 4,3 -> 1,3; m40 t8: 3,3 -> 5,3 behind a minion; the caster's own minion on column 1 stayed).",
            "New Wave: every later Feca card of that player costs 1 AP less for the rest of the match (seen: Dieter Gent for 0, Jade for 2, Burning Glyph for 3); several New Waves add up.",
            "Warning: 'a line' is a column (raw events of m15 t6, t13 and m40 t2: the card is played on a column; m15 t6: the two minions of column 8 got +3 AT, the one on 5,4 did not). The +3 AT lasts (m15: Melita hit for 6 two turns later).",
            "Meteorite Shower: the target is the allied minion whose AR is destroyed (as the log prints it: m34 t12); the minion that takes the damage is a second choice the engine asks with game.choose, among the enemy minions. Its default (bots, replay) is a random one among those the damage kills, else a random one. Own minions are never hit.",
            "Melita: the player chooses the cell of the Glyph on the own half (the raw play event has the cell: m15 t5 8,3, m40 t4 2,2, m40 t6 3,1); the Glyph comes after the rally move.",
            "Jeanne Kholmine: the shield goes to an allied minion (m15 t6, m34 t12); the text says a Minion. Feca Shield: any minion.",
            "Jade: +1 AT at the end of her owner's turn, before the walk, when an allied Glyph lies on the board (m15 t4 to t7: 3, 4, 5, 6).",
            "Crail: each allied Glyph deals 2 damage to the enemy minions of its row, the newest Glyph first; two Glyphs on a row hit it twice.",
            "Hardened Hero: +1 AR for each hit on another allied minion, also a hit that only used armor (m15 t12, t13); not for a hit on himself (m15 t12).",
            "Byron Llyoung: +1 AT per minion in play, of either side and himself included, that has AR or a shield, counted after his rally move (m40 t8: +2 with Igor Tex and himself).",
            "Bump#3: the 6 AP version, +2 AR to all other allied minions, RALLYING (this file's definition is the one registered; it carries the 'forgotten' family tag).",
            "Versions: 'Alibert#2' (adds a Frying Pan; matches 15, 23, 33), 'Arpagone#3' (9 AP 8/8, m36), 'Poo#2' (4 AP 4/3, m20), 'Nox#3' (9 AP 5/7, m29) and 'Amalia#1' (3 AP 3/3 with an Inflatable Doll, m23) are the versions these opponents played; the plain names are the versions registered by the files loaded earlier.",
            "Sinistro: a spell played on an allied Dofus (m25 t4, m29 t9, m36 t10, t12); it stays on it (game.attach_to_dofus). At the end of each turn of its owner, before the END OF TURN effects, it deals 1 damage to the enemy minion of its row that is closest to it (allied minions do not block: m36 t12), or to the enemy Dofus of the row when there is none. It goes as soon as its Dofus has taken damage (m29 t9, m32 t7, m36 t10): the simulator notices that at the next end of turn, when it would shoot. Nothing can target it.",
            "Ayt Diod: the player chooses the allied Dofus (raw events of m32 t6, m36 t6).",
            "Damage cards whose text only says 'Inflicts N damage' (Hand, Temporal Burn, Temporal Dust, Desynchronization, Frying Pan, Shovel, Instantina, Black Wabbit, Black Tiwabbit) target enemy minions only: in the logs none of them was ever aimed at a Dofus.",
            "Hand: 2 damage, or 5 with 5 AP or more in the reserve (both seen: m53 t3, m48 t10).",
            "Temporal Burn: 2 damage and 1 reserve AP. Temporal Dust: 2 damage, and 5 reserve AP when the minion dies (both seen in match 23).",
            "Desynchronization: costs 0, needs at least 1 AP left, spends all AP left and deals that much damage to an enemy minion (the log prints both payments: '[0 AP] [2 AP]'). The reserve only counts when it was poured in before.",
            "Teleportation: the target is a minion that stands on the caster's half; the cell it goes to is a second choice (game.choose) among the free cells of that half. Its default is the next row on the same column (the one recorded play, m23 t16: 8,2 -> 8,3), else the row before, else a random cell.",
            "Devotion: the Mummy keeps the 'arrived' state of the minion it replaces, so it walks the same turn when the victim had arrived earlier (seen in matches 25, 29, 36).",
            "Quartz, Corum: the Mummy appears on the cell where they died.",
            "Nox#2: the 5 AP version (DEATH: damage to enemy minions equal to the reserve, which is spent). 'Nox#3' is the 9 AP 5/7 one of m29: its owner's minion cards cost 4 AP.",
            "Master Teller: 'outnumbered' means fewer allied minions than enemy minions, counted with Master Teller on the board.",
            "Patek Tag: the player chooses the prism, on either summoning column (m29 t3: the opponent's Curse prism).",
            "Instantina: 2 damage, or 5 with 5 AP or more in the reserve.",
            "Xelor cards of matches 46 to 123. Embalming: the printed cost goes to the reserve and the minion is destroyed, a death (m49 t6, m117 t3, m105 t12: Nox's DEATH). Dente Letyme: 0 AP with 5 or more in the reserve, which is not spent (m55 t14). Frostbite and Radoris Montrouge: 0 AP cards that take all the AP left (the log prints '[0 AP] [N AP]': m88 t8, m53 t11); Radoris also takes 1 reserve AP. Rollback: allies charge, the most advanced first (m53 t15). Missiz Freezz: m106 t14. Lomega: m121 t2. Gravity: m80 t9. Pocket Watch Maker: its DEATH does nothing, since the two recorded deaths (m80 t11, t12) left the prism Curse in hand and which cards are 'curses' is not known. Miss Night, Radox, Exactitude, Eternity, Sarcophagus (2 cards with reserve >= 5: m105 t5): from the text.",
            "Loot (ground object): the owner of the minion that arrives on it, whoever placed the Loot, gets a random card among Shovel (2 AP, 2 damage), Elixir of Life (2 AP, +1 AT +1 AR) and Antique Draw (2 AP, draw 1 card that costs 1 AP less). Match 20 shows the player's minion getting an Antique Draw from the opponent's Loot.",
            "Ratchet: 1 damage to the enemy Dofus of his row each time a minion of his owner picks up a Loot, himself included (m20 t14: played on a Loot, this ended the match).",
            "In the Bag: every prism left on its owner's summoning column becomes a Loot on the same cell; +1 AT and +1 AR for each (match 20: 3 prisms, then 7 damage).",
            "Kip Agau: the player chooses the prism, on either summoning column (m20 t10: 1,3).",
            "Lucky Find: the player chooses both cells on the own half. The first is the target; the second is asked with game.choose and its default is the cell two rows further on the same column (the one recorded play, m20 t13: 2,0 and 2,2), else two rows before, else a random free cell.",
            "Toot: Shovel, Elixir of Life and Antique Draw cost 0 for his owner (seen in match 20).",
            "Sit... Stay!: +1 AT, lasting, to all allied minions; each then charges 1 cell, the most advanced first (match 20: In the Bag hit a Dofus for 8).",
            "Senility: -2 AT to the enemy minions on the board until the end of the opponent's next turn.",
            "Outdated Champion: sets the MP of every enemy minion that has MP to 2 (walls keep 0).",
            "Canne Jalman: +1 MP for the walk when an enemy minion is ahead on her row at the end of her owner's turn.",
            "Sambalinette, Big-Locked Chest: RESISTANCE 1 (match 20: 4 attack did 3).",
            "Big-Locked Chest and Snoofle were NOT seen in the recordings: they fill the Enutrof deck, which had only 16 different cards in the one recorded match. Chest: the Loot goes on its owner's summoning-column cell of the row when that cell has no minion and no object. Snoofle: picks up a random allied Loot from the board.",
            "Enutrof cards of matches 46 to 123. Shovel Kiss: 3 damage (m46 t7, m107 t6). Shovel Shaker: 3 damage to the enemy minions of the row of the chosen cell, then an allied Loot on that cell when it is free (m107 t14, m47 t5, m87 t13). Transdrhellzerker: the Drhellzerker is the 3 AP 5/5 token (data 800). Armored Young Drheller: +1 AT +1 AR per OTHER allied Drheller death (m50 t7). Kibri: the player chooses the prism (m87 t9). Forbank: the Loot comes on the free cell in front after the walk (m107 t8 to t10). Golgor: 1 AP less for each Loot its owner collects (m107 t9, t10). Belgodass: silences the attacker even when both die (m107 t12). Ancestral Vitality: walls keep their 0 MP (an assumption; m47 t8 had none). Swindler, Rascal (m46 t9, t10), Catch-Up, Greed: from the text. Corrupted Drheller: 1 damage to the others of its row at each card drawn, from the card alone (m87 had nobody else on its row). Chestankhamun: RESISTANCE 2 (m107 t18 raw), a minion it kills leaves an allied Loot (never seen).",
            "Bakara#2: the 5 AP version (seen in matches 20, 23, 32): the last spell of each player's discard pile goes to Bakara's owner. Tokens (Curse, Orb, Jiji Hair...) are skipped.",
            "Deserboss: 1 damage to the enemy minions that stand in the opponent's half of the board ('on your opponent's side' read as a place; m20 t12, m23 t6).",
            "Royal Moogrr, Protoflex, Poo: 'charges' means an immediate move of its MP, fights and Dofus hits included; Royal Moogrr only with an enemy minion ahead on her row (m36 t12).",
            "Magmog the Gobbalrog: an enemy minion becomes a Black Gobball (2/3). Golden Young Wild Boar: every other minion becomes a Young Wild Sow (1/2) of the same owner.",
            "Arpagone#3: the 9 AP 8/8 version, 1 AP less per enemy minion in play (m36 t7: 2 AP with 7 enemy minions; t8: 8 damage, 8 life).",
            "Psychopath Maskemane: the opponent draws 5 cards (cards over the hand limit are lost).",
            "Jellies (m32). Strawberry Jelly and 'Amalia#1': the player chooses the cell of the Gelatine / Inflatable Doll in the summoning zone (raw events of m32 t2, m23 t11). Blue Raspberry Jelly: +1 AT +1 AR when another allied Jelly is played or summoned (m32 t7: Emperor Jellix counts); Gelatine is taken for a Jelly. Emperor Jellix: a random Jelly among Strawberry, Blue Raspberry, Lemon, Mint, Ink and Sugary Jelly on a free cell next to him (4 neighbours) after each hit he survives; never seen (m32 t7: he died on the first hit). Lemon, Mint, Ink and Sugary Jelly are written from their text for that pool.",
            "Albinarachnee: returns an allied minion chosen by the player (m32 t9). Chafer Archer: RANGE 2 (raw events of m23), the player chooses the cell of the Pile of Bones on the own half. Ghoul: takes the first Ghoul of the deck; HORDE is read from m33 t7 (when a Ghoul died its owner's other Ghouls cost 1 AP less): a Ghoul in hand costs 1 AP less for each allied HORDE minion that dies.",
            "Alibert (Frying Pan version), Jiji, Golden Egg Piwi, Lela, Glai, Grinch, Black Wabbit, Black Tiwabbit, Stubbyob Chopper, Skidmonk, Grambo Chief, Wobot 02, Kamasutar: plain readings of the text; targets of APPEARANCE effects are chosen by the player (Lela and Glai: an allied minion, m20 t7, m23, m25).",
            "Neutral cards of the Xelor and Feca opponents of matches 46 to 123. HORDE family (Ghouls): Bat, Beefy Bat (+1 AT per other Ghoul, m48 t8), Ghourmand (+3 AT with no other Ghoul, m48 t8), Garghoul (damage = the AP paid, HORDE discount included, own minions too: m48 t14 8, m88 t10 10). Ush: the Dofus objects of his row and of a destroyed allied row trade places (m105 t17 raw events); the log lists Dofus by identity, so the replay shows that turn as a difference. Shadow: push 7 towards the target's own Dofus, then 4 damage with another vigilante in play (m121 t9). Gobbowl Ball: the holder's second own end of turn with it in hand gives the enemies +2 AT +1 AR and the ball goes (m89 t12, hook on_hand_end_of_turn). Kriss Krass: its owner's Gobbowl Balls cost 0 (m89 t9). Marline#2: swaps cells and sides with an enemy of 3 AT or less (m48 t14). Major Arachnee: a minion on the own half (m116 t10). Versions: Adamai#3 (8 AP, any minion, m87 t12), Kriss Krass#1, #879 (m89 t8, m121). Noxine, Grougaloragran, Jahash, Purple and Red Piwi, Milkar, Miliboowerewolf, Boowolf, Lard Devil, Necronomigore (no effect modelled): from the text.",
        };
    }
}
