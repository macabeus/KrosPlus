#nullable disable
using System;

namespace KrosPlus.Sim
{
    /// <summary>
    /// A position at the start of a turn, everything open, as numbers for the neural judge. `p` is the player
    /// to move; player 1's columns are mirrored. Used on imagined copies, where nothing hidden is in reach.
    /// </summary>
    public static class NetInput
    {
        public const int CELL = 17, ROW = 15 + 8 * CELL, HAND = 12, IDS = 40 + 2 * HAND;
        public static readonly int GLOBAL = 2 * Judge.Count + 11;
        public static readonly int FLOATS = 5 * ROW + GLOBAL;
        [ThreadStatic] static double[] judge;
        [ThreadStatic] static (bool, bool)[] known;

        /// <summary>card: the number of a card by name.</summary>
        public static void Read(Game g, int p, Func<string, short> card, float[] x, short[] id)
        {
            Array.Clear(x, 0, x.Length); Array.Clear(id, 0, id.Length);
            for (int r = 0; r < 5; r++)
            {
                int b = r * ROW;
                x[b + (r == 0 || r == 4 ? 0 : r == 2 ? 1 : 2)] = 1;
                for (int s = 0; s < 2; s++)
                {
                    int w = s == 0 ? p : 1 - p; var d = g.Dofus[w][r];
                    if (g.Prisms[w][r]) x[b + 3 + s] = 1;
                    int k = b + 5 + 5 * s;
                    if (d.Destroyed) x[k] = 1; if (d.Real) x[k + 1] = 1; if (d.Revealed) x[k + 2] = 1;
                    x[k + 3] = d.Destroyed ? 0 : d.Life / 5f; x[k + 4] = d.Destroyed || !d.Real ? 0 : d.Life / 5f;
                }
                for (int c = 0; c < 8; c++)
                {
                    var o = g.Objects[p == 0 ? c + 1 : 8 - c, r];
                    if (o != null) x[b + 15 + c * CELL + (o.Owner == p ? 15 : 16)] = 1;
                }
            }
            foreach (var m in g.Minions)
            {
                int c = p == 0 ? m.Col - 1 : 8 - m.Col; if (c < 0 || c > 7) continue;
                int b = m.Row * ROW + 15 + c * CELL, k = b + (m.Owner == p ? 0 : 5);
                x[k] = 1; x[k + 1] = Math.Min(g.AttackOf(m), 12) / 4f; x[k + 2] = Math.Min(Math.Max(1, g.LastsFor(m)), 15) / 4f; x[k + 3] = Math.Min(g.MpOf(m), 8) / 3f; x[k + 4] = g.RangeOf(m) - 1;
                if (g.IsWall(m)) x[b + 10] = 1; if (m.Silenced) x[b + 11] = 1;
                if (g.HasKw(m, "first_strike")) x[b + 12] = 1; if (g.HasKw(m, "shield")) x[b + 13] = 1; if (g.HasKw(m, "untargetable")) x[b + 14] = 1;
                id[m.Row * 8 + c] = card(m.Card);
                if (m.Owner != p) id[m.Row * 8 + c] = (short)-id[m.Row * 8 + c];
            }
            var f = judge ??= new double[Judge.Count];
            int q = 5 * ROW;
            for (int s = 0; s < 2; s++)
            {
                int w = s == 0 ? p : 1 - p;
                Judge.Read(g, w, Bot.Knowledge(g, w, known ??= new (bool, bool)[Game.ROWS]), f);
                for (int i = 0; i < f.Length; i++) x[q++] = (float)f[i];
            }
            for (int s = 0; s < 2; s++)
            {
                int w = s == 0 ? p : 1 - p; var pl = g.Players[w];
                x[q++] = pl.Hand.Count / 5f; x[q++] = pl.Deck.Count / 20f; x[q++] = pl.Ap / 5f; x[q++] = pl.Reserve / 3f; x[q++] = pl.Seeds / 3f;
                for (int i = 0; i < Math.Min(HAND, pl.Hand.Count); i++) id[40 + s * HAND + i] = card(pl.Hand[i].Name);
            }
            x[q++] = Math.Min(g.Round, 25) / 10f;
        }
    }
}
