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
        readonly Func<string, short> card;
        readonly Dictionary<string, short> index = new Dictionary<string, short>();
        [ThreadStatic] static float[] x, row, h1, gl, k1, k2;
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
            card = Card;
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
        // The game's Mono knows Vector4 as an instruction but not Vector<T>, which is 37 times slower there.
        static unsafe void Layer(float[] x, int n, float[] M, float[] b, float[] y, int m)
        {
            Array.Copy(b, y, m);
            int* at = stackalloc int[n]; int k = 0;
            fixed (float* X = x, W = M, Y = y)
            {
                int i = 0;
                for (; i + 2 <= n; i += 2) if (*(long*)(X + i) != 0) { if (X[i] != 0) at[k++] = i; if (X[i + 1] != 0) at[k++] = i + 1; }      // most are zero: two at a time
                if (i < n && X[i] != 0) at[k++] = i;
                int done = 0;
                if (Vector.IsHardwareAccelerated) done = Wide(X, at, k, W, Y, m);
                else if (four) done = Four(X, at, k, W, Y, m);
                // what does not fill a vector; every step rounded to a float, as in the vectors
                for (int q = 0; q < k && done < m; q++) { float a = X[at[q]]; float* A = W + at[q] * m; for (int j = done; j < m; j++) Y[j] = (float)(Y[j] + (float)(a * A[j])); }
                int* bits = (int*)Y; for (int j = 0; j < m; j++) bits[j] &= ~(bits[j] >> 31);        // below 0: 0. A branch would be guessed wrong half the time
            }
        }

        static readonly bool four = HasFour();
        static bool HasFour() { try { return Try(); } catch (Exception) { return false; } }           // a game without System.Numerics.dll
        [MethodImpl(MethodImplOptions.NoInlining)] static bool Try() => new Vector4(1).X == 1;

        static unsafe int Wide(float* X, int* at, int k, float* W, float* Y, int m)
        {
            int w = Vector<float>.Count, whole = m - m % w, q = 0;
            for (; q + 4 <= k; q += 4)
            {
                float* A = W + at[q] * m, B = W + at[q + 1] * m, C = W + at[q + 2] * m, D = W + at[q + 3] * m;
                var a = new Vector<float>(X[at[q]]); var b = new Vector<float>(X[at[q + 1]]); var c = new Vector<float>(X[at[q + 2]]); var d = new Vector<float>(X[at[q + 3]]);
                for (int j = 0; j < whole; j += w) V(Y + j) = V(Y + j) + a * V(A + j) + b * V(B + j) + c * V(C + j) + d * V(D + j);
            }
            for (; q < k; q++)
            {
                float* A = W + at[q] * m; var a = new Vector<float>(X[at[q]]);
                for (int j = 0; j < whole; j += w) V(Y + j) = V(Y + j) + a * V(A + j);
            }
            return whole;
        }

        static unsafe int Four(float* X, int* at, int k, float* W, float* Y, int m)
        {
            int n = m / 4, q = 0;
            var y = (Vector4*)Y;
            for (; q + 4 <= k; q += 4)
            {
                Vector4* A = (Vector4*)(W + at[q] * m), B = (Vector4*)(W + at[q + 1] * m), C = (Vector4*)(W + at[q + 2] * m), D = (Vector4*)(W + at[q + 3] * m);
                var a = new Vector4(X[at[q]]); var b = new Vector4(X[at[q + 1]]); var c = new Vector4(X[at[q + 2]]); var d = new Vector4(X[at[q + 3]]);
                for (int j = 0; j < n; j++) y[j] = y[j] + a * A[j] + b * B[j] + c * C[j] + d * D[j];
            }
            for (; q < k; q++)
            {
                var A = (Vector4*)(W + at[q] * m); var a = new Vector4(X[at[q]]);
                for (int j = 0; j < n; j++) y[j] = y[j] + a * A[j];
            }
            return 4 * n;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe ref Vector<float> V(float* p) => ref *(Vector<float>*)p;

        // What the first network said of the last rows it saw: from one position to the next most rows stay as they are.
        const int KEPT = 1024;
        sealed class Rows
        {
            public Net Of;
            public readonly float[][] In = new float[KEPT][], Out = new float[KEPT][];
            public readonly short[][] Ids = new short[KEPT][];
            public readonly int[] Hash = new int[KEPT];
        }
        [ThreadStatic] static Rows rows;

        // r2 numbers for row r.
        float[] Row(float[] x, short[] id, int r)
        {
            if (rows == null || rows.Of != this) rows = new Rows { Of = this };
            int from = r * NetInput.ROW, ids = r * 8, hash = 17;
            for (int q = 0; q < 8; q++) hash = hash * 31 + id[ids + q];
            for (int i = 0; i < NetInput.ROW; i++) if (x[from + i] != 0) hash = hash * 31 + i * 1009 + (int)(x[from + i] * 60);
            int k = (hash ^ hash >> 15) & KEPT - 1;
            if (rows.Out[k] != null && rows.Hash[k] == hash && Same(rows.In[k], rows.Ids[k], x, from, id, ids)) return rows.Out[k];
            Array.Copy(x, from, row, 0, NetInput.ROW);
            for (int q = 0; q < 8; q++)
            {
                int c = id[ids + q]; if (c < 0) c = nc - c;
                for (int j = 0; j < E; j++) row[NetInput.ROW + q * E + j] = c == 0 ? 0 : ec[c * E + j];
            }
            var y = rows.Out[k] ??= new float[r2];
            Layer(row, RI, a, a0, h1, r1); Layer(h1, r1, b, b0, y, r2);
            Array.Copy(x, from, rows.In[k] ??= new float[NetInput.ROW], 0, NetInput.ROW);
            Array.Copy(id, ids, rows.Ids[k] ??= new short[8], 0, 8);
            rows.Hash[k] = hash;
            return y;
        }

        static bool Same(float[] a, short[] ai, float[] x, int from, short[] id, int ids)
        {
            for (int q = 0; q < 8; q++) if (ai[q] != id[ids + q]) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != x[from + i]) return false;
            return true;
        }

        public double LogOdds(Game g, int p)
        {
            x ??= new float[NetInput.FLOATS]; id ??= new short[NetInput.IDS];
            NetInput.Read(g, p, card, x, id);
            return LogOdds(x, id);
        }

        public double LogOdds(float[] x, short[] id)
        {
            row ??= new float[RI];
            if (h1 == null || h1.Length != r1) h1 = new float[r1];
            if (gl == null || gl.Length != GL + 2 * H + r2) gl = new float[GL + 2 * H + r2];
            if (k1 == null || k1.Length != g1) k1 = new float[g1];
            if (k2 == null || k2.Length != g2) k2 = new float[g2];
            Array.Clear(gl, 0, gl.Length);
            for (int r = 0; r < 5; r++)
            {
                var h2 = Row(x, id, r);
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
