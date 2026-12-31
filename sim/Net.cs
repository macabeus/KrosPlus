#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace KrosPlus.Sim
{
    /// <summary>
    /// The neural judge: how likely the player to move is to win an open position (NetInput), in log-odds. It learned
    /// from who won some 215,000 matches of bot against bot and from imagined positions played on; what a deck itself is worth was learned apart and left out.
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

        /// <summary>A card's number. One the network never saw counts as unknown.</summary>
        public short Card(string name)
        {
            return index.TryGetValue(name, out short k) ? k : (short)1;
        }

        // y = max(0, x M + b); most of x is zero. Four inputs at a time, added in the same order: the same bits as one by one.
        static unsafe void Layer(float[] x, int n, float[] M, float[] b, float[] y, int m)
        {
            Array.Copy(b, y, m);
            int* at = stackalloc int[n]; int k = 0;
            fixed (float* X = x, W = M, Y = y)
            {
                for (int i = 0; i < n; i++) if (X[i] != 0) at[k++] = i;
                int w = Vector<float>.Count, whole = m - m % w, q = 0;
                for (; q + 4 <= k; q += 4)
                {
                    float* A = W + at[q] * m, B = W + at[q + 1] * m, C = W + at[q + 2] * m, D = W + at[q + 3] * m;
                    float a = X[at[q]], bb = X[at[q + 1]], c = X[at[q + 2]], d = X[at[q + 3]];
                    var va = new Vector<float>(a); var vb = new Vector<float>(bb); var vc = new Vector<float>(c); var vd = new Vector<float>(d);
                    int j = 0;
                    for (; j < whole; j += w) V(Y + j) = V(Y + j) + va * V(A + j) + vb * V(B + j) + vc * V(C + j) + vd * V(D + j);
                    for (; j < m; j++) Y[j] = Y[j] + a * A[j] + bb * B[j] + c * C[j] + d * D[j];
                }
                for (; q < k; q++)
                {
                    float* A = W + at[q] * m; float a = X[at[q]]; var va = new Vector<float>(a); int j = 0;
                    for (; j < whole; j += w) V(Y + j) = V(Y + j) + va * V(A + j);
                    for (; j < m; j++) Y[j] += a * A[j];
                }
                int t = 0;
                for (; t < whole; t += w) V(Y + t) = Vector.Max(V(Y + t), Vector<float>.Zero);
                for (; t < m; t++) if (Y[t] < 0) Y[t] = 0;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe ref Vector<float> V(float* p) => ref *(Vector<float>*)p;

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
