using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Skyrunner.Sim.Util
{
    /// <summary>
    /// scripts/util/big_nat.gd, line for line: a small arbitrary-precision natural number (limbs of 24 bits, least
    /// significant first) for the exact decimal work <see cref="PyMath"/> needs, correctly rounded float formatting and
    /// parsing. Only what PyMath uses; slow but exact. Proved against tests/fixtures/gd_semantics.json ("bignat",
    /// "bignat_pair") and, in the tests, against System.Numerics.BigInteger.
    /// </summary>
    public sealed class BigNat
    {
        public const int Bits = 24;
        public const long Base = 1L << 24;
        public const long LMask = (1L << 24) - 1;

        /// <summary>The limbs, least significant first; never a trailing zero.</summary>
        public List<long> Limbs = new List<long>();

        public static BigNat Of(long v)
        {
            var b = new BigNat();
            while (v > 0)
            {
                b.Limbs.Add(v & LMask);
                v >>= Bits;
            }
            return b;
        }

        public BigNat Copy()
        {
            var b = new BigNat();
            b.Limbs = new List<long>(Limbs);
            return b;
        }

        private void Trim()
        {
            while (Limbs.Count > 0 && Limbs[Limbs.Count - 1] == 0)
                Limbs.RemoveAt(Limbs.Count - 1);
        }

        public bool IsZero() => Limbs.Count == 0;

        public int BitLength()
        {
            if (Limbs.Count == 0)
                return 0;
            long top = Limbs[Limbs.Count - 1];
            int n = 0;
            while (top > 0)
            {
                n += 1;
                top >>= 1;
            }
            return (Limbs.Count - 1) * Bits + n;
        }

        /// <summary>Only when <see cref="BitLength"/> &lt;= 62.</summary>
        public long ToInt()
        {
            long v = 0;
            for (int i = Limbs.Count - 1; i >= 0; i--)
                v = (v << Bits) | Limbs[i];
            return v;
        }

        /// <summary>k &lt; 2^30.</summary>
        public BigNat MulSmall(long k)
        {
            long carry = 0;
            for (int i = 0; i < Limbs.Count; i++)
            {
                long v = Limbs[i] * k + carry;
                Limbs[i] = v & LMask;
                carry = v >> Bits;
            }
            while (carry > 0)
            {
                Limbs.Add(carry & LMask);
                carry >>= Bits;
            }
            return this;
        }

        /// <summary>k &lt; 2^24. A k of 0 or less leaves the number as it is.</summary>
        public BigNat AddSmall(long k)
        {
            long carry = k;
            int i = 0;
            while (carry > 0)
            {
                if (i == Limbs.Count)
                    Limbs.Add(0);
                long v = Limbs[i] + carry;
                Limbs[i] = v & LMask;
                carry = v >> Bits;
                i += 1;
            }
            return this;
        }

        // int(pow(10, k)) for 0 <= k < 6: exact.
        private static readonly long[] SmallPow10 = { 1, 10, 100, 1000, 10000, 100000 };

        public BigNat MulPow10(int k)
        {
            while (k >= 6)
            {
                MulSmall(1000000);
                k -= 6;
            }
            if (k > 0)
                MulSmall(SmallPow10[k]);
            return this;
        }

        public BigNat Shl(int s)
        {
            if (Limbs.Count == 0 || s <= 0)
                return this;
            int whole = s / Bits;
            int part = s % Bits;
            if (part > 0)
            {
                long carry = 0;
                for (int i = 0; i < Limbs.Count; i++)
                {
                    long v = (Limbs[i] << part) | carry;
                    Limbs[i] = v & LMask;
                    carry = v >> Bits;
                }
                if (carry > 0)
                    Limbs.Add(carry);
            }
            if (whole > 0)
                Limbs.InsertRange(0, new long[whole]);
            return this;
        }

        public static int Cmp(BigNat a, BigNat b)
        {
            if (a.Limbs.Count != b.Limbs.Count)
                return a.Limbs.Count > b.Limbs.Count ? 1 : -1;
            for (int i = a.Limbs.Count - 1; i >= 0; i--)
            {
                if (a.Limbs[i] != b.Limbs[i])
                    return a.Limbs[i] > b.Limbs[i] ? 1 : -1;
            }
            return 0;
        }

        /// <summary>this -= b (requires this &gt;= b).</summary>
        public BigNat Sub(BigNat b)
        {
            long borrow = 0;
            for (int i = 0; i < Limbs.Count; i++)
            {
                long v = Limbs[i] - (i < b.Limbs.Count ? b.Limbs[i] : 0) - borrow;
                borrow = v < 0 ? 1 : 0;
                Limbs[i] = v + (v < 0 ? Base : 0);
            }
            Trim();
            return this;
        }

        /// <summary>(quotient, remainder) of a / b (b &gt; 0): shift-and-subtract long division.</summary>
        public static (BigNat q, BigNat r) DivMod(BigNat a, BigNat b)
        {
            var q = new BigNat();
            var r = a.Copy();
            if (Cmp(a, b) < 0)
                return (q, r);
            int shift = a.BitLength() - b.BitLength();
            var d = b.Copy().Shl(shift);
            var qbits = new long[shift / Bits + 1];
            for (int s = shift; s >= 0; s--)
            {
                if (Cmp(r, d) >= 0)
                {
                    r.Sub(d);
                    qbits[s / Bits] |= 1L << (s % Bits);
                }
                d.Shr1();
            }
            q.Limbs = new List<long>(qbits);
            q.Trim();
            return (q, r);
        }

        private void Shr1()
        {
            for (int i = 0; i < Limbs.Count; i++)
            {
                long v = Limbs[i] >> 1;
                if (i + 1 < Limbs.Count)
                    v |= (Limbs[i + 1] & 1) << (Bits - 1);
                Limbs[i] = v;
            }
            Trim();
        }

        /// <summary>this &gt;&gt;= s; true when any 1 bit was shifted out.</summary>
        public bool ShrSticky(int s)
        {
            if (s <= 0 || Limbs.Count == 0)
                return false;
            int whole = s / Bits;
            int part = s % Bits;
            bool sticky = false;
            for (int i = 0; i < System.Math.Min(whole, Limbs.Count); i++)
                sticky = sticky || Limbs[i] != 0;
            if (whole >= Limbs.Count)
            {
                Limbs = new List<long>();
                return sticky;
            }
            Limbs.RemoveRange(0, whole);
            if (part > 0)
            {
                sticky = sticky || (Limbs[0] & ((1L << part) - 1)) != 0;
                for (int i = 0; i < Limbs.Count; i++)
                {
                    long v = Limbs[i] >> part;
                    if (i + 1 < Limbs.Count)
                        v |= (Limbs[i + 1] << (Bits - part)) & LMask;
                    Limbs[i] = v;
                }
                Trim();
            }
            return sticky;
        }

        /// <summary>this = floor(this / 10^k); true when the division wasn't exact.</summary>
        public bool DivPow10Sticky(int k)
        {
            bool sticky = false;
            while (k >= 6)
            {
                sticky = DivSmall(1000000) != 0 || sticky;
                k -= 6;
            }
            if (k > 0)
                sticky = DivSmall(SmallPow10[k]) != 0 || sticky;
            return sticky;
        }

        /// <summary>The remainder after dividing by a small k in place (this becomes the quotient).</summary>
        public long DivSmall(long k)
        {
            long rem = 0;
            for (int i = Limbs.Count - 1; i >= 0; i--)
            {
                long v = (rem << Bits) | Limbs[i];
                Limbs[i] = v / k;
                rem = v % k;
            }
            Trim();
            return rem;
        }

        public string ToDecimal()
        {
            if (Limbs.Count == 0)
                return "0";
            var t = Copy();
            var parts = new List<string>();
            while (!t.IsZero())
                parts.Add(t.DivSmall(1000000).ToString(CultureInfo.InvariantCulture).PadLeft(6, '0'));
            parts.Reverse();
            var sb = new StringBuilder();
            foreach (var p in parts)
                sb.Append(p);
            string s = sb.ToString().TrimStart('0');
            return s != "" ? s : "0";
        }
    }
}
