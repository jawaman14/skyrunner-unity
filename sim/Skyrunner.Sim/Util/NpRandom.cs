using System.Collections.Generic;

namespace Skyrunner.Sim.Util
{
    /// <summary>
    /// <c>numpy.random.default_rng(seed)</c>, bit for bit: SeedSequence, then PCG64 (XSL-RR), with numpy's
    /// random()/uniform() double conversion. A transliteration of scripts/util/np_random.gd; it grows the terrain and
    /// the tree scatter, so seed 7 is the island the balance numbers were measured on. The 128-bit state is two ulongs.
    /// </summary>
    public sealed class NpRandom
    {
        private const uint InitA = 0x43b0d7e5;
        private const uint MultA = 0x931e8875;
        private const uint InitB = 0x8b51f9dd;
        private const uint MultB = 0x58f38ded;
        private const uint MixMultL = 0xca01f9dd;
        private const uint MixMultR = 0x4973f715;
        private const int XShift = 16;
        private const int Pool = 4;
        // PCG64's multiplier 0x2360ED051FC65DA4_4385DF649FCCF645
        private const ulong MultHi = 0x2360ED051FC65DA4UL;
        private const ulong MultLo = 0x4385DF649FCCF645UL;

        private ulong _stateHi;
        private ulong _stateLo;
        private ulong _incHi;
        private ulong _incLo;

        public NpRandom()
        {
            Seed(0);
        }

        public NpRandom(long seed)
        {
            Seed(seed);
        }

        private static uint HashMix(uint value, ref uint hc)
        {
            value ^= hc;
            hc = unchecked(hc * MultA);
            value = unchecked(value * hc);
            value ^= value >> XShift;
            return value;
        }

        private static uint Mix(uint x, uint y)
        {
            uint r = unchecked(MixMultL * x - MixMultR * y);
            r ^= r >> XShift;
            return r;
        }

        /// <summary>The high 64 bits of a 64 x 64-bit product (.NET Standard 2.1 has no Math.BigMul for ulong).</summary>
        private static ulong MulHi64(ulong a, ulong b)
        {
            ulong aLo = (uint)a, aHi = a >> 32, bLo = (uint)b, bHi = b >> 32;
            ulong lolo = aLo * bLo;
            ulong hilo = aHi * bLo;
            ulong lohi = aLo * bHi;
            ulong hihi = aHi * bHi;
            ulong cross = (lolo >> 32) + (uint)hilo + (uint)lohi;
            return hihi + (hilo >> 32) + (lohi >> 32) + (cross >> 32);
        }

        /// <summary>state = state * MULT + inc (mod 2^128).</summary>
        private void Step()
        {
            unchecked
            {
                ulong lo = _stateLo * MultLo;
                ulong hi = MulHi64(_stateLo, MultLo) + _stateLo * MultHi + _stateHi * MultLo;
                ulong newLo = lo + _incLo;
                ulong carry = newLo < lo ? 1UL : 0UL;
                _stateLo = newLo;
                _stateHi = hi + _incHi + carry;
            }
        }

        /// <summary>SeedSequence(n).generate_state(4, uint64), then PCG64's seeding. A negative n seeds with abs(n).</summary>
        public void Seed(long n)
        {
            var entropy = new List<uint>(2);
            ulong u = n < 0 ? unchecked((ulong)(-(n + 1)) + 1) : (ulong)n;
            if (u == 0)
                entropy.Add(0);
            while (u != 0)
            {
                entropy.Add((uint)u);
                u >>= 32;
            }
            var pool = new uint[Pool];
            uint hc = InitA;
            for (int i = 0; i < Pool; i++)
                pool[i] = HashMix(i < entropy.Count ? entropy[i] : 0u, ref hc);
            for (int s = 0; s < Pool; s++)
            {
                for (int d = 0; d < Pool; d++)
                {
                    if (s != d)
                        pool[d] = Mix(pool[d], HashMix(pool[s], ref hc));
                }
            }
            for (int s = Pool; s < entropy.Count; s++)
            {
                for (int d = 0; d < Pool; d++)
                    pool[d] = Mix(pool[d], HashMix(entropy[s], ref hc));
            }
            var words = new uint[8];
            uint hb = InitB;
            for (int i = 0; i < 8; i++)
            {
                uint v = pool[i % Pool];
                v ^= hb;
                hb = unchecked(hb * MultB);
                v = unchecked(v * hb);
                v ^= v >> XShift;
                words[i] = v;
            }
            var val = new ulong[4];
            for (int i = 0; i < 4; i++)
                val[i] = words[2 * i] | ((ulong)words[2 * i + 1] << 32);
            ulong initStateHi = val[0], initStateLo = val[1];
            ulong initSeqHi = val[2], initSeqLo = val[3];
            // inc = (initseq << 1) | 1
            _incHi = (initSeqHi << 1) | (initSeqLo >> 63);
            _incLo = (initSeqLo << 1) | 1UL;
            _stateHi = 0;
            _stateLo = 0;
            Step();
            unchecked
            {
                ulong lo = _stateLo + initStateLo;
                ulong carry = lo < _stateLo ? 1UL : 0UL;
                _stateLo = lo;
                _stateHi = _stateHi + initStateHi + carry;
            }
            Step();
        }

        /// <summary>The next raw 64 bits.</summary>
        public ulong NextU64()
        {
            Step();
            int rot = (int)(_stateHi >> 58); // state >> 122
            ulong x = _stateHi ^ _stateLo;
            return rot == 0 ? x : (x >> rot) | (x << (64 - rot));
        }

        public double Random()
        {
            return (NextU64() >> 11) * (1.0 / 9007199254740992.0);
        }

        public double Uniform(double lo, double hi)
        {
            return lo + (hi - lo) * Random();
        }

        public double[] RandomArray(int n)
        {
            var output = new double[n];
            for (int i = 0; i < n; i++)
                output[i] = Random();
            return output;
        }

        public double[] UniformArray(int n, double lo, double hi)
        {
            var output = new double[n];
            for (int i = 0; i < n; i++)
                output[i] = Uniform(lo, hi);
            return output;
        }
    }
}
