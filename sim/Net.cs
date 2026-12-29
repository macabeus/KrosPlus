#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace KrosPlus.Sim
{
    /// <summary>
    /// The neural judge: how likely the player to move is to win an open position (NetInput), in log-odds. It learned
    /// from who won some 150,000 matches of bot against bot; what a deck itself is worth was learned apart and left out.
    /// The rows share one small network; its sums, the numbers of the whole board and the cards in hand go into a second one.
    /// </summary>
    public sealed class Net
    {
        const int E = 8, H = 12, RI = NetInput.ROW + 8 * E;
        static readonly int GL = NetInput.GLOBAL;
        readonly int nc, r1, r2, g1, g2;
        readonly float[] ec, eh, a, a0, b, b0, c, c0, d, d0, e, e0, s;
        readonly Dictionary<string, short> index = new Dictionary<string, short>();
        [ThreadStatic] static float[] x, row, h1, h2, gl, k1, k2;
        [ThreadStatic] static short[] id;

        static readonly Lazy<Net> built = new Lazy<Net>(() =>
        {
            using var from = Assembly.GetExecutingAssembly().GetManifestResourceStream("judge.net");
            return new Net(from);
        });
        /// <summary>The one that comes with KrosPlus.</summary>
        public static Net BuiltIn => built.Value;

        /// <summary>The names of the cards it learned, the sizes of its layers, then their weights as half floats.</summary>
        public Net(Stream from)
        {
            using var f = new BinaryReader(from);
            nc = f.ReadInt32();
            for (int i = 0; i < nc; i++) index[f.ReadString()] = (short)i;     // 0: no card, 1: an unknown one
            int gl = f.ReadInt32();
            if (gl != GL) throw new InvalidDataException($"the network was trained on {gl} numbers of the board, not {GL}");
            r1 = f.ReadInt32(); r2 = f.ReadInt32(); g1 = f.ReadInt32(); g2 = f.ReadInt32();
            float[] Take(int n) { var v = new float[n]; for (int i = 0; i < n; i++) v[i] = Half(f.ReadUInt16()); return v; }
            ec = Take(2 * nc * E); eh = Take(2 * nc * H); a = Take(RI * r1); a0 = Take(r1); b = Take(r1 * r2); b0 = Take(r2);
            c = Take((GL + 2 * H + r2) * g1); c0 = Take(g1); d = Take(g1 * g2); d0 = Take(g2); e = Take(g2); e0 = Take(1); s = Take(GL);
        }

        // the game's Mono has no System.Half
        static float Half(int h)
        {
            int exp = h >> 10 & 31, m = h & 1023;
            double v = exp == 0 ? m * Math.Pow(2, -24) : (1024 + m) * Math.Pow(2, exp - 25);
            return (float)(h >> 15 == 1 ? -v : v);
        }

        /// <summary>A card's number. One the network never saw counts as unknown; a level it does not know, as the card.</summary>
        public short Card(string name)
        {
            if (index.TryGetValue(name, out short k)) return k;
            int hash = name.IndexOf('#');
            return hash > 0 && index.TryGetValue(name.Substring(0, hash), out k) ? k : (short)1;
        }

        // y = max(0, x M + b); most of x is zero
        static void Layer(float[] x, int n, float[] M, float[] b, float[] y, int m)
        {
            for (int j = 0; j < m; j++) y[j] = b[j];
            int w = System.Numerics.Vector<float>.Count, whole = m - m % w;
            for (int i = 0; i < n; i++)
            {
                float v = x[i]; if (v == 0) continue;
                int k = i * m, j = 0; var vv = new System.Numerics.Vector<float>(v);
                for (; j < whole; j += w) (new System.Numerics.Vector<float>(y, j) + vv * new System.Numerics.Vector<float>(M, k + j)).CopyTo(y, j);
                for (; j < m; j++) y[j] += v * M[k + j];
            }
            for (int j = 0; j < m; j++) if (y[j] < 0) y[j] = 0;
        }

        public double LogOdds(Game g, int p)
        {
            x ??= new float[NetInput.FLOATS]; id ??= new short[NetInput.IDS];
            NetInput.Read(g, p, Card, x, id);
            return LogOdds(x, id);
        }

        public double LogOdds(float[] x, short[] id)
        {
            row ??= new float[RI];
            if (h1 == null || h1.Length != r1) h1 = new float[r1];
            if (h2 == null || h2.Length != r2) h2 = new float[r2];
            if (gl == null || gl.Length != GL + 2 * H + r2) gl = new float[GL + 2 * H + r2];
            if (k1 == null || k1.Length != g1) k1 = new float[g1];
            if (k2 == null || k2.Length != g2) k2 = new float[g2];
            Array.Clear(gl, 0, gl.Length);
            for (int r = 0; r < 5; r++)
            {
                Array.Copy(x, r * NetInput.ROW, row, 0, NetInput.ROW);
                for (int q = 0; q < 8; q++)
                {
                    int k = id[r * 8 + q]; if (k < 0) k = nc - k;
                    for (int j = 0; j < E; j++) row[NetInput.ROW + q * E + j] = k == 0 ? 0 : ec[k * E + j];
                }
                Layer(row, RI, a, a0, h1, r1); Layer(h1, r1, b, b0, h2, r2);
                for (int j = 0; j < r2; j++) gl[GL + 2 * H + j] += h2[j];
            }
            double z = e0[0];
            for (int i = 0; i < GL; i++) { gl[i] = x[5 * NetInput.ROW + i]; z += gl[i] * s[i]; }
            for (int i = 0; i < 2 * NetInput.HAND; i++)
            {
                int k = id[40 + i]; if (k == 0) continue;
                int side = i / NetInput.HAND; k += side * nc;
                for (int j = 0; j < H; j++) gl[GL + side * H + j] += eh[k * H + j];
            }
            Layer(gl, gl.Length, c, c0, k1, g1); Layer(k1, g1, d, d0, k2, g2);
            for (int j = 0; j < g2; j++) z += k2[j] * e[j];
            return z;
        }
    }
}
