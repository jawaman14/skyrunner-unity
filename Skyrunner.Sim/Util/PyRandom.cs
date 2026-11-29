using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Util
{
    /// <summary>
    /// CPython's <c>random.Random</c>, bit for bit: MT19937 with CPython's seeding (init_by_array of abs(n) in 32-bit
    /// words), float generation, _randbelow rejection sampling, gauss pairing, shuffle and choices. A transliteration of
    /// scripts/util/py_random.gd: the Python prototype drew every job board, police decision and simulated night from
    /// these streams, and the Godot game still does, so the C# sim replays them seed for seed.
    /// </summary>
    public sealed class PyRandom
    {
        private const int N = 624;
        private const int M = 397;
        private const uint MatrixA = 0x9908b0df;
        private const uint Upper = 0x80000000;
        private const uint Lower = 0x7fffffff;

        private readonly uint[] _mt = new uint[N];
        private int _mti = N + 1;
        private bool _hasGaussNext;
        private double _gaussNext;

        public PyRandom()
        {
            Seed(0);
        }

        public PyRandom(long seed)
        {
            Seed(seed);
        }

        private void InitGenrand(uint s)
        {
            _mt[0] = s;
            for (int i = 1; i < N; i++)
            {
                uint p = _mt[i - 1];
                _mt[i] = unchecked(1812433253u * (p ^ (p >> 30)) + (uint)i);
            }
            _mti = N;
        }

        private void InitByArray(IReadOnlyList<uint> key)
        {
            InitGenrand(19650218u);
            int i = 1;
            int j = 0;
            for (int k = Math.Max(N, key.Count); k > 0; k--)
            {
                uint p = _mt[i - 1];
                _mt[i] = unchecked((_mt[i] ^ ((p ^ (p >> 30)) * 1664525u)) + key[j] + (uint)j);
                i++;
                j++;
                if (i >= N)
                {
                    _mt[0] = _mt[N - 1];
                    i = 1;
                }
                if (j >= key.Count)
                    j = 0;
            }
            for (int k = N - 1; k > 0; k--)
            {
                uint p = _mt[i - 1];
                _mt[i] = unchecked((_mt[i] ^ ((p ^ (p >> 30)) * 1566083941u)) - (uint)i);
                i++;
                if (i >= N)
                {
                    _mt[0] = _mt[N - 1];
                    i = 1;
                }
            }
            _mt[0] = 0x80000000u;
            _mti = N;
        }

        private void SeedU64(ulong n)
        {
            var key = new List<uint>(2);
            if (n == 0)
                key.Add(0);
            while (n != 0)
            {
                key.Add((uint)n);
                n >>= 32;
            }
            InitByArray(key);
            _hasGaussNext = false;
        }

        /// <summary><c>random.Random(int)</c>: CPython seeds with abs(n). abs(long.MinValue) keeps its bit pattern, 2^63.</summary>
        public void Seed(long n)
        {
            SeedU64(n < 0 ? unchecked((ulong)(-(n + 1)) + 1) : (ulong)n);
        }

        /// <summary>
        /// <c>random.Random(float)</c>: CPython seeds with hash(x) cast to size_t, so a negative hash seeds with its
        /// unsigned bit pattern, not its absolute value.
        /// </summary>
        public void SeedFloat(double x)
        {
            SeedU64(unchecked((ulong)PyHashDouble(x)));
        }

        /// <summary>The next raw 32-bit output of MT19937.</summary>
        public uint Genrand()
        {
            uint y;
            if (_mti >= N)
            {
                int kk;
                for (kk = 0; kk < N - M; kk++)
                {
                    y = (_mt[kk] & Upper) | (_mt[kk + 1] & Lower);
                    _mt[kk] = _mt[kk + M] ^ (y >> 1) ^ ((y & 1) != 0 ? MatrixA : 0u);
                }
                for (; kk < N - 1; kk++)
                {
                    y = (_mt[kk] & Upper) | (_mt[kk + 1] & Lower);
                    _mt[kk] = _mt[kk + (M - N)] ^ (y >> 1) ^ ((y & 1) != 0 ? MatrixA : 0u);
                }
                y = (_mt[N - 1] & Upper) | (_mt[0] & Lower);
                _mt[N - 1] = _mt[M - 1] ^ (y >> 1) ^ ((y & 1) != 0 ? MatrixA : 0u);
                _mti = 0;
            }
            y = _mt[_mti++];
            y ^= y >> 11;
            y ^= (y << 7) & 0x9d2c5680u;
            y ^= (y << 15) & 0xefc60000u;
            y ^= y >> 18;
            return y;
        }

        /// <summary>A float in [0, 1) from 53 random bits, as CPython builds it.</summary>
        public double Random()
        {
            uint a = Genrand() >> 5;
            uint b = Genrand() >> 6;
            return (a * 67108864.0 + b) * (1.0 / 9007199254740992.0);
        }

        public double Uniform(double a, double b)
        {
            return a + (b - a) * Random();
        }

        /// <summary>
        /// <c>getrandbits(k)</c> for k up to 64, as the unsigned bit pattern in a long (k = 64 can come out negative,
        /// as it does in GDScript).
        /// </summary>
        public long GetRandBits(int k)
        {
            if (k <= 0)
                return 0;
            if (k <= 32)
                return Genrand() >> (32 - k);
            // little-endian 32-bit words, the last one truncated
            ulong output = 0;
            int shift = 0;
            while (k > 0)
            {
                ulong r = Genrand();
                if (k < 32)
                    r >>= 32 - k;
                output |= r << shift;
                shift += 32;
                k -= 32;
            }
            return unchecked((long)output);
        }

        private static int BitLength(long v)
        {
            int n = 0;
            ulong u = unchecked((ulong)v);
            while (u != 0)
            {
                n++;
                u >>= 1;
            }
            return n;
        }

        /// <summary>CPython's _randbelow: a uniform integer in [0, n) by rejection; 0 for n &lt;= 0.</summary>
        public long RandBelow(long n)
        {
            if (n <= 0)
                return 0;
            int k = BitLength(n);
            long r = GetRandBits(k);
            while (r >= n)
                r = GetRandBits(k);
            return r;
        }

        /// <summary><c>randint(a, b)</c>, both ends included.</summary>
        public long RandInt(long a, long b)
        {
            return a + RandBelow(b - a + 1);
        }

        public double Gauss(double mu, double sigma)
        {
            double z;
            if (_hasGaussNext)
            {
                z = _gaussNext;
                _hasGaussNext = false;
            }
            else
            {
                double x2pi = Random() * 2.0 * Math.PI;
                double g2rad = Math.Sqrt(-2.0 * Math.Log(1.0 - Random()));
                z = Math.Cos(x2pi) * g2rad;
                _gaussNext = Math.Sin(x2pi) * g2rad;
                _hasGaussNext = true;
            }
            return mu + z * sigma;
        }

        /// <summary>Shuffles in place and returns the same list.</summary>
        public IList<T> Shuffle<T>(IList<T> items)
        {
            for (int i = items.Count - 1; i > 0; i--)
            {
                int j = (int)RandBelow(i + 1);
                T t = items[i];
                items[i] = items[j];
                items[j] = t;
            }
            return items;
        }

        /// <summary><c>choice(seq)</c>; the default value (GDScript's null) for an empty list.</summary>
        public T Choice<T>(IReadOnlyList<T> items)
        {
            if (items.Count == 0)
                return default!;
            return items[(int)RandBelow(items.Count)];
        }

        /// <summary><c>random.choices(range(n), weights, k)</c>.</summary>
        public int[] ChoicesIndex(IReadOnlyList<double> weights, int k)
        {
            int n = weights.Count;
            if (n == 0)
                return Array.Empty<int>();
            var cum = new double[n];
            double acc = 0.0;
            for (int i = 0; i < n; i++)
            {
                acc += weights[i];
                cum[i] = acc;
            }
            double total = cum[n - 1];
            var output = new int[Math.Max(k, 0)];
            for (int t = 0; t < k; t++)
            {
                double x = Random() * total;
                int lo = 0;
                int hi = n - 1;
                while (lo < hi) // bisect.bisect(cum_weights, x, 0, n - 1)
                {
                    int mid = (lo + hi) / 2;
                    if (x < cum[mid])
                        hi = mid;
                    else
                        lo = mid + 1;
                }
                output[t] = lo;
            }
            return output;
        }

        /// <summary><c>random.choices(seq, k)</c> without weights.</summary>
        public int[] ChoicesUniformIndex(int n, int k)
        {
            var output = new int[Math.Max(k, 0)];
            for (int t = 0; t < k; t++)
                output[t] = (int)Math.Floor(Random() * n);
            return output;
        }

        /// <summary>
        /// The generator's state in the save's shape (py_random.gd get_state): the 624 words as longs, then the index,
        /// whether a gauss value is waiting, and that value.
        /// </summary>
        public object[] GetState()
        {
            var s = new object[N + 3];
            for (int i = 0; i < N; i++)
                s[i] = (long)_mt[i];
            s[N] = (long)_mti;
            s[N + 1] = _hasGaussNext;
            s[N + 2] = _gaussNext;
            return s;
        }

        /// <summary>Restores a <see cref="GetState"/> array; one of the wrong length is ignored, as in GDScript.</summary>
        public void SetState(IReadOnlyList<object> s)
        {
            if (s.Count != N + 3)
                return;
            for (int i = 0; i < N; i++)
                _mt[i] = unchecked((uint)Convert.ToInt64(s[i], System.Globalization.CultureInfo.InvariantCulture));
            _mti = (int)Convert.ToInt64(s[N], System.Globalization.CultureInfo.InvariantCulture);
            _hasGaussNext = Convert.ToBoolean(s[N + 1], System.Globalization.CultureInfo.InvariantCulture);
            _gaussNext = Convert.ToDouble(s[N + 2], System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>CPython's _Py_HashDouble (Python/pyhash.c), 64-bit build.</summary>
        public static long PyHashDouble(double v)
        {
            const int Bits = 61;
            const ulong Mod = (1UL << 61) - 1;
            if (double.IsNaN(v))
                return 0;
            if (double.IsInfinity(v))
                return v > 0 ? 314159 : -314159;
            if (v == 0.0)
                return 0;
            // frexp: v = m * 2^e with 0.5 <= |m| < 1, taken from the bits (exact, as frexp is)
            Frexp(v, out double m, out int e);
            int sign = 1;
            if (m < 0)
            {
                sign = -1;
                m = -m;
            }
            ulong x = 0;
            while (m != 0.0)
            {
                x = ((x << 28) & Mod) | (x >> (Bits - 28));
                m *= 268435456.0;
                e -= 28;
                ulong y = (ulong)m;
                m -= y;
                x += y;
                if (x >= Mod)
                    x -= Mod;
            }
            e = e >= 0 ? e % Bits : Bits - 1 - ((-1 - e) % Bits);
            x = ((x << e) & Mod) | (x >> (Bits - e));
            long h = (long)x * sign;
            return h == -1 ? -2 : h;
        }

        private static void Frexp(double v, out double m, out int e)
        {
            long bits = BitConverter.DoubleToInt64Bits(v);
            int exp = (int)((bits >> 52) & 0x7FF);
            if (exp == 0)
            {
                // subnormal: scale into the normal range first
                Frexp(v * 18014398509481984.0, out m, out e); // 2^54
                e -= 54;
                return;
            }
            e = exp - 1022;
            m = BitConverter.Int64BitsToDouble((bits & ~(0x7FFL << 52)) | (1022L << 52));
        }
    }
}
