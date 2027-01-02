#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KrosPlus.Sim
{
    /// <summary>
    /// The random generator of a match: Python's random.Random (Mersenne Twister), draw for draw.
    /// The simulator was first written in Python; the same generator let every match be compared.
    /// The same seed always gives the same match, on every platform.
    /// </summary>
    public sealed class Rng
    {
        readonly uint[] mt;
        int at = 624;
        ulong light;                         // the state of a light generator, which has no mt

        Rng() { }

        /// <summary>Another, much lighter generator, for the thousands of copies a look-ahead makes.</summary>
        public static Rng Light(ulong seed) => new Rng { light = seed };
        /// <summary>The same in an old light one, when there is one.</summary>
        internal static Rng Light(ulong seed, Rng old) { if (old == null || old.mt != null) return Light(seed); old.light = seed; return old; }

        /// <summary>One that will draw the same from here on. Light ones only.</summary>
        internal Rng Twin(Rng old = null) => mt == null ? Light(light, old) : throw new InvalidOperationException("only a light generator has a twin");

        public Rng(ulong seed)
        {
            mt = new uint[624];
            uint lo = (uint)seed, hi = (uint)(seed >> 32);
            int keys = hi == 0 ? 1 : 2;
            mt[0] = 19650218u;
            for (int k = 1; k < 624; k++) mt[k] = 1812433253u * (mt[k - 1] ^ (mt[k - 1] >> 30)) + (uint)k;
            int i = 1, j = 0;
            for (int k = 624; k > 0; k--)
            {
                mt[i] = (mt[i] ^ ((mt[i - 1] ^ (mt[i - 1] >> 30)) * 1664525u)) + (j == 0 ? lo : hi) + (uint)j;
                if (++i >= 624) { mt[0] = mt[623]; i = 1; }
                if (++j >= keys) j = 0;
            }
            for (int k = 623; k > 0; k--)
            {
                mt[i] = (mt[i] ^ ((mt[i - 1] ^ (mt[i - 1] >> 30)) * 1566083941u)) - (uint)i;
                if (++i >= 624) { mt[0] = mt[623]; i = 1; }
            }
            mt[0] = 0x80000000u;
        }

        /// <summary>A generator of its own, seeded by one draw of this one.</summary>
        public Rng Split(Rng old = null) => mt == null ? Light(Fraction(), old) : new Rng(Fraction() << 8);

        uint Next()
        {
            if (mt == null)                  // splitmix64
            {
                ulong z = light += 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return (uint)((z ^ (z >> 31)) >> 32);
            }
            if (at >= 624)
            {
                for (int k = 0; k < 624; k++)
                {
                    uint y = (mt[k] & 0x80000000u) | (mt[(k + 1) % 624] & 0x7fffffffu);
                    mt[k] = mt[(k + 397) % 624] ^ (y >> 1) ^ ((y & 1) != 0 ? 0x9908b0dfu : 0u);
                }
                at = 0;
            }
            uint x = mt[at++];
            x ^= x >> 11;
            x ^= (x << 7) & 0x9d2c5680u;
            x ^= (x << 15) & 0xefc60000u;
            return x ^ (x >> 18);
        }

        /// <summary>The seed for another generator.</summary>
        public ulong Bits() => (ulong)Next() << 32 | Next();

        ulong Fraction()
        {
            ulong a = Next() >> 5, b = Next() >> 6;
            return a * 67108864UL + b;
        }

        /// <summary>From 0 (included) to 1 (excluded).</summary>
        public double Random() => Fraction() / 9007199254740992.0;

        /// <summary>From 0 to n - 1.</summary>
        public int Randrange(int n)
        {
            if (n <= 0) throw new ArgumentException("empty range");
            int bits = 0;
            for (int v = n; v > 0; v >>= 1) bits++;
            uint r;
            do r = Next() >> (32 - bits); while (r >= n);
            return (int)r;
        }

        /// <summary>From a to b, both included.</summary>
        public int Randint(int a, int b) => a + Randrange(b - a + 1);

        public T Choice<T>(IReadOnlyList<T> of) => of[Randrange(of.Count)];

        /// <summary>The same for a List, without the slow calls through the interface.</summary>
        public void Shuffle<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Randrange(i + 1);
                T t = list[i]; list[i] = list[j]; list[j] = t;
            }
        }

        public void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Randrange(i + 1);
                T t = list[i]; list[i] = list[j]; list[j] = t;
            }
        }
    }
}
