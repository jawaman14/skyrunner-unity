using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Skyrunner.Sim.Util
{
    /// <summary>
    /// scripts/util/py_math.gd, line for line: Python's float maths and formatting as the GDScript port wrote them.
    /// <list type="bullet">
    /// <item><c>Hypot</c>, <c>Hypot3</c>: CPython 3.11's vector_norm (exact products by Veltkamp splitting)</item>
    /// <item><c>RoundN</c>: Python round(x, n), correctly rounded decimal, half to even; <c>RoundInt</c>: round(x)</item>
    /// <item><c>Fmt</c>: "%.nf" as C's printf writes it, exactly</item>
    /// <item><c>Repr</c>: the shortest %g spelling that parses back to the same double</item>
    /// <item><c>Parse</c>: correctly rounded decimal to double</item>
    /// <item><c>Log1p</c>: fdlibm's s_log1p.c</item>
    /// </list>
    /// The GDScript is the reference, not CPython: where it differs from Python, this does too. Measured against
    /// tests/fixtures/gd_semantics.json (the "pymath_*" and "py_*" rows), which show where it differs:
    /// <c>Repr</c> spells 10.0 "1e+01" and 1e14 "1e+14" (Python: "10.0", "100000000000000.0"), prints a subnormal with
    /// 17 digits, and <c>Hypot</c> of subnormals is NaN (that NaN's sign bit is the compiler's choice, in Godot as here,
    /// so only its NaN-ness is part of parity). Two departures, neither changing an answer the GDScript gives:
    /// <see cref="Frexp"/> reads the exponent from the bits (the GDScript never returns for finite values of 2^1023 and
    /// above), and powers of two and ten are built exactly (glibc's pow is exact for these; the GDScript calls it).
    /// Float literals go through <see cref="Gd.ToFloat(string)"/>, because GDScript reads them with that parser, which is not
    /// correctly rounded.
    /// </summary>
    public static class PyMath
    {
        private static readonly double TWO52 = Gd.ToFloat("4503599627370496.0");
        private static readonly double SPLIT = Gd.ToFloat("134217729.0"); // 2^27 + 1
        private static readonly double TWO53 = Gd.ToFloat("9007199254740992.0");
        private static readonly double FastMargin = Gd.ToFloat("3e-16");
        private static readonly double FastFloor = Gd.ToFloat("1e-300");
        private static readonly double Log2Of10 = Gd.ToFloat("3.321928094887362");

        // ------------------------------------------------------------------ powers

        /// <summary>pow(2.0, e) for an integer e, exactly as a correctly rounded pow gives it (0 below 2^-1074, inf above 2^1023).</summary>
        internal static double Pow2(int e)
        {
            if (e > 1023)
                return double.PositiveInfinity;
            if (e >= -1022)
                return BitConverter.Int64BitsToDouble((long)(e + 1023) << 52);
            if (e >= -1074)
                return BitConverter.Int64BitsToDouble(1L << (e + 1074));
            return 0.0; // 2^-1075 is a tie, which goes to the even 0
        }

        private static readonly double[] Pow10Exact =
        {
            1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19,
            1e20, 1e21, 1e22,
        };

        /// <summary>pow(10.0, n): exact for 0 &lt;= n &lt;= 22; beyond that the platform's pow, as in the GDScript.</summary>
        internal static double Pow10(int n) => n >= 0 && n <= 22 ? Pow10Exact[n] : Math.Pow(10.0, n);

        private static double MaxF(double a, double b) => a > b ? a : b; // Godot's maxf: NaN in a loses, in b wins

        // ------------------------------------------------------------------ hypot
        private static (double p, double e) TwoProd(double a, double b)
        {
            double p = a * b;
            double t = SPLIT * a;
            double ah = t - (t - a);
            double al = a - ah;
            t = SPLIT * b;
            double bh = t - (t - b);
            double bl = b - bh;
            return (p, ((ah * bh - p) + ah * bl + al * bh) + al * bl);
        }

        /// <summary>(m, e) with x = m * 2^e and 0.5 &lt;= |m| &lt; 1 (frexp); x finite and non-zero.</summary>
        public static (double m, int e) Frexp(double x)
        {
            if (x == 0.0 || double.IsNaN(x) || double.IsInfinity(x))
                return (x, 0); // outside its domain: C's frexp answers so
            long bits = BitConverter.DoubleToInt64Bits(x);
            int exp = (int)((bits >> 52) & 0x7ff);
            if (exp == 0)
            {
                // subnormal: scale into the normal range first (exact)
                var (m0, e0) = Frexp(x * Pow2(64));
                return (m0, e0 - 64);
            }
            long mbits = (bits & unchecked((long)0x800fffffffffffffUL)) | (1022L << 52);
            return (BitConverter.Int64BitsToDouble(mbits), exp - 1022);
        }

        private static double VectorNorm(double[] vec, double mx, bool foundNan)
        {
            if (double.IsInfinity(mx))
                return mx;
            if (foundNan)
                return Gd.Nan;
            if (mx == 0.0 || vec.Length <= 1)
                return mx;
            int maxE = Frexp(mx).e;
            double scale = Pow2(-maxE);
            double csum = 1.0;
            double frac1 = 0.0;
            double frac2 = 0.0;
            foreach (double v in vec)
            {
                double x = v * scale;
                var pr = TwoProd(x, x);
                double hi = csum + pr.p;
                frac2 += (csum - hi) + pr.p;
                csum = hi;
                frac1 += pr.e;
            }
            double h = Math.Sqrt(csum - 1.0 + (frac1 + frac2));
            var pr2 = TwoProd(-h, h);
            double hi2 = csum + pr2.p;
            frac2 += (csum - hi2) + pr2.p;
            csum = hi2;
            frac1 += pr2.e;
            double x2 = csum - 1.0 + (frac1 + frac2);
            h += x2 / (2.0 * h);
            return h / scale;
        }

        public static double Hypot(double x, double y)
        {
            x = Math.Abs(x);
            y = Math.Abs(y);
            return VectorNorm(new[] { x, y }, MaxF(x, y), double.IsNaN(x) || double.IsNaN(y));
        }

        public static double Hypot3(double x, double y, double z)
        {
            x = Math.Abs(x);
            y = Math.Abs(y);
            z = Math.Abs(z);
            return VectorNorm(new[] { x, y, z }, MaxF(x, MaxF(y, z)), double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(z));
        }

        // ------------------------------------------------------------------ log1p
        private static readonly double LN2_HI = Gd.ToFloat("6.93147180369123816490e-01");
        private static readonly double LN2_LO = Gd.ToFloat("1.90821492927058770002e-10");
        private static readonly double TWO54 = Gd.ToFloat("1.80143985094819840000e+16");
        private static readonly double LP1 = Gd.ToFloat("6.666666666666735130e-01");
        private static readonly double LP2 = Gd.ToFloat("3.999999999940941908e-01");
        private static readonly double LP3 = Gd.ToFloat("2.857142874366239149e-01");
        private static readonly double LP4 = Gd.ToFloat("2.222219843214978396e-01");
        private static readonly double LP5 = Gd.ToFloat("1.818357216161805012e-01");
        private static readonly double LP6 = Gd.ToFloat("1.531383769920937332e-01");
        private static readonly double LP7 = Gd.ToFloat("1.479819860511658591e-01");
        private static readonly double TwoThirds = Gd.ToFloat("0.66666666666666666");

        /// <summary>fdlibm's s_log1p.c (what glibc's log1p is), line for line.</summary>
        public static double Log1p(double x)
        {
            long hx = Hi(x);
            long ax = hx & 0x7fffffff;
            long k = 1;
            double f = 0.0;
            double c = 0.0;
            long hu = 0;
            if (hx < 0x3FDA827A) // x < 0.41422
            {
                if (ax >= 0x3ff00000) // x <= -1
                    return x == -1.0 ? double.NegativeInfinity : Gd.Nan;
                if (ax < 0x3e200000) // |x| < 2^-29
                {
                    if (TWO54 + x > 0.0 && ax < 0x3c900000)
                        return x;
                    return x - x * x * 0.5;
                }
                if (hx > 0 || hx <= S32(0xbfd2bec3)) // -0.2929 < x < 0.41422
                {
                    k = 0;
                    f = x;
                    hu = 1;
                }
            }
            if (hx >= 0x7ff00000)
                return x + x;
            if (k != 0)
            {
                double u;
                if (hx < 0x43400000)
                {
                    u = 1.0 + x;
                    hu = Hi(u);
                    k = (hu >> 20) - 1023;
                    c = k > 0 ? (1.0 - (u - x)) : (x - (u - 1.0)); // correction term
                    c /= u;
                }
                else
                {
                    u = x;
                    hu = Hi(u);
                    k = (hu >> 20) - 1023;
                    c = 0.0;
                }
                hu &= 0x000fffff;
                if (hu < 0x6a09e)
                {
                    u = WithHi(u, hu | 0x3ff00000); // normalise u
                }
                else
                {
                    k += 1;
                    u = WithHi(u, hu | 0x3fe00000); // normalise u/2
                    hu = (0x00100000 - hu) >> 2;
                }
                f = u - 1.0;
            }
            double hfsq = 0.5 * f * f;
            if (hu == 0) // |f| < 2^-20
            {
                if (f == 0.0)
                {
                    if (k == 0)
                        return 0.0;
                    c += k * LN2_LO;
                    return k * LN2_HI + c;
                }
                double r0 = hfsq * (1.0 - TwoThirds * f);
                if (k == 0)
                    return f - r0;
                return k * LN2_HI - ((r0 - (k * LN2_LO + c)) - f);
            }
            double s = f / (2.0 + f);
            double z = s * s;
            double r = z * (LP1 + z * (LP2 + z * (LP3 + z * (LP4 + z * (LP5 + z * (LP6 + z * LP7))))));
            if (k == 0)
                return f - (hfsq - s * (hfsq + r));
            return k * LN2_HI - ((hfsq - (s * (hfsq + r) + (k * LN2_LO + c))) - f);
        }

        /// <summary>The signed high 32-bit word of a double (GET_HIGH_WORD).</summary>
        private static long Hi(double x) => S32((BitConverter.DoubleToInt64Bits(x) >> 32) & 0xFFFFFFFF);

        /// <summary>x with its high word replaced (SET_HIGH_WORD).</summary>
        private static double WithHi(double x, long hi)
        {
            long bits = BitConverter.DoubleToInt64Bits(x);
            return BitConverter.Int64BitsToDouble(((hi & 0xFFFFFFFF) << 32) | (bits & 0xFFFFFFFF));
        }

        private static long S32(long v)
        {
            v &= 0xFFFFFFFF;
            return v >= 0x80000000 ? v - 0x100000000 : v;
        }

        // ------------------------------------------------------------------ exact decimals

        /// <summary>(mantissa, exponent) with |x| = mantissa * 2^exponent exactly (x finite, non-zero).</summary>
        private static (long m, int e) Decompose(double x)
        {
            var fe = Frexp(Math.Abs(x));
            return (Gd.Int(fe.m * TWO53), fe.e - 53);
        }

        /// <summary>
        /// round-half-even(n / (2^a * 10^b)); n is consumed. floor(2n / d) carries the half bit, and whether anything was
        /// left over tells a tie from above.
        /// </summary>
        private static BigNat Round2_10(BigNat n, int a, int b)
        {
            n.Shl(1);
            bool sticky = n.DivPow10Sticky(b);
            sticky = n.ShrSticky(a) || sticky;
            bool half = !n.IsZero() && (n.Limbs[0] & 1) == 1;
            n.ShrSticky(1);
            if (half && (sticky || (!n.IsZero() && (n.Limbs[0] & 1) == 1)))
                n.AddSmall(1);
            return n;
        }

        /// <summary>round-half-even(|x| * 10^k), exactly.</summary>
        private static BigNat ScaledRoundExact(double x, int k)
        {
            var md = Decompose(x);
            var n = BigNat.Of(md.m);
            int a = 0;
            if (md.e >= 0)
                n.Shl(md.e);
            else
                a = -md.e;
            if (k >= 0)
            {
                n.MulPow10(k);
                return Round2_10(n, a, 0);
            }
            return Round2_10(n, a, -k);
        }

        /// <summary>round-half-even(|x| * 10^n) for 0 &lt;= n &lt;= 22: by doubles when they decide, else exact.</summary>
        private static BigNat ScaledRound(double x, int n)
        {
            double y = Math.Abs(x) * Pow10(n);
            if (y < TWO52)
            {
                double fl = Math.Floor(y);
                double f = y - fl;
                if (Math.Abs(f - 0.5) > y * FastMargin + FastFloor)
                    return BigNat.Of((long)fl + (f > 0.5 ? 1 : 0));
            }
            return ScaledRoundExact(x, n);
        }

        /// <summary>The double nearest n / 10^b (n &gt; 0), ties to even: strtod's answer, short of the subnormals.</summary>
        private static double ToDouble(BigNat n, int b)
        {
            if (n.IsZero())
                return 0.0;
            // scale by 2^s so the quotient has 55-57 bits: 10^b has about b*log2(10) bits
            int s = 56 - (n.BitLength() - (int)Math.Ceiling(b * Log2Of10));
            var nn = n.Copy();
            bool sticky;
            if (s > 0)
                nn.Shl(s);
            sticky = nn.DivPow10Sticky(b);
            if (s < 0)
                sticky = nn.ShrSticky(-s) || sticky;
            long q = nn.ToInt();
            int qb = nn.BitLength();
            int extra = qb - 53;
            long mant = q >> extra;
            long dropped = q & ((1L << extra) - 1);
            long half = 1L << (extra - 1);
            if (dropped > half || (dropped == half && (sticky || (mant & 1) == 1)))
                mant += 1;
            return mant * Pow2(extra - s);
        }

        private static double NearbyInt(double v)
        {
            double r = Math.Floor(v);
            double d = v - r;
            if (d > 0.5 || (d == 0.5 && r % 2.0 != 0.0))
                r += 1.0;
            if (r == 0.0 && (v < 0.0 || (v == 0.0 && 1.0 / v < 0.0)))
                return v * 0.0; // nearbyint keeps the sign of zero
            return r;
        }

        public static double RoundN(double x, int ndigits)
        {
            if (!IsFinite(x) || ndigits > 22 || x == 0.0)
                return x;
            if (ndigits < 0)
            {
                double p = Pow10(-ndigits);
                return NearbyInt(x / p) * p;
            }
            var q = ScaledRound(x, ndigits);
            double v;
            if (q.BitLength() <= 53)
                v = q.ToInt() / Pow10(ndigits); // both exact: IEEE division rounds correctly
            else
                v = ToDouble(q, ndigits);
            return x < 0.0 ? -v : v;
        }

        public static long RoundInt(double x) => Gd.Int(NearbyInt(x));

        private static bool IsFinite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        private static bool Neg(double x) => x < 0.0 || (x == 0.0 && 1.0 / x < 0.0);

        /// <summary>"%.nf".</summary>
        public static string Fmt(double x, int decimals)
        {
            if (double.IsNaN(x))
                return Neg(x) ? "-nan" : "nan";
            if (double.IsInfinity(x))
                return x < 0 ? "-inf" : "inf";
            string digits = "0";
            if (x != 0.0)
                digits = (decimals <= 22 ? ScaledRound(x, decimals) : ScaledRoundExact(x, decimals)).ToDecimal();
            if (decimals > 0)
            {
                if (digits.Length <= decimals)
                    digits = new string('0', decimals - digits.Length + 1) + digits;
                digits = digits.Substring(0, digits.Length - decimals) + "." + digits.Substring(digits.Length - decimals);
            }
            return (Neg(x) ? "-" : "") + digits;
        }

        /// <summary>f"{x:,.{n}f}".</summary>
        public static string FmtThousands(double x, int decimals)
        {
            string s = Fmt(x, decimals);
            int start = s.StartsWith("-", StringComparison.Ordinal) ? 1 : 0;
            int dot = s.IndexOf('.');
            int intEnd = dot < 0 ? s.Length : dot;
            string d = s.Substring(start, intEnd - start);
            var grouped = new StringBuilder();
            int cnt = 0;
            for (int i = d.Length - 1; i >= 0; i--)
            {
                grouped.Insert(0, d[i]);
                cnt += 1;
                if (cnt % 3 == 0 && i > 0)
                    grouped.Insert(0, ',');
            }
            return s.Substring(0, start) + grouped + s.Substring(intEnd);
        }

        /// <summary>(digits, E): prec significant digits with |x| ~ 0.d1d2.. * 10^(E+1), %.{prec}e rounding.</summary>
        private static (BigNat q, int e10) SigDigits(double x, int prec)
        {
            int e10 = (int)Gd.Int(Math.Floor(Math.Log(Math.Abs(x)) / Math.Log(10.0)));
            for (int i = 0; i < 4; i++)
            {
                var q = ScaledRoundExact(x, prec - 1 - e10);
                var lo = BigNat.Of(1).MulPow10(prec - 1);
                var hi = BigNat.Of(1).MulPow10(prec);
                if (BigNat.Cmp(q, hi) >= 0)
                    e10 += 1;
                else if (BigNat.Cmp(q, lo) < 0)
                    e10 -= 1;
                else
                    return (q, e10);
            }
            return (ScaledRoundExact(x, prec - 1 - e10), e10);
        }

        /// <summary>The shortest "%.{p}g" (p = 1..17) that reads back as x, with ".0" added to integers (Python's 1.0).</summary>
        public static string Repr(double x)
        {
            if (double.IsNaN(x))
                return "nan";
            if (double.IsInfinity(x))
                return x > 0 ? "inf" : "-inf";
            if (x == 0.0)
                return Neg(x) ? "-0.0" : "0.0";
            BigNat bestQ = BigNat.Of(0);
            int bestE = 0;
            int bestPrec = 0;
            for (int prec = 1; prec < 18; prec++)
            {
                var sd = SigDigits(x, prec);
                int k = prec - 1 - sd.e10;
                double back = k >= 0 ? ToDouble(sd.q, k) : ToDouble(sd.q.Copy().MulPow10(-k), 0);
                bestQ = sd.q;
                bestE = sd.e10;
                bestPrec = prec;
                if (back == Math.Abs(x))
                    break;
            }
            string s = FormatG(bestQ.ToDecimal(), bestE, bestPrec);
            if (!(s.Contains(".") || s.Contains("e")))
                s += ".0";
            return (x < 0 ? "-" : "") + s;
        }

        /// <summary>C's %g layout of <paramref name="prec"/> significant digits with decimal exponent e10.</summary>
        private static string FormatG(string digits, int e10, int prec)
        {
            if (e10 < -4 || e10 >= prec)
            {
                string mant = digits.Substring(0, 1);
                string rest = digits.Substring(1).TrimEnd('0');
                if (rest != "")
                    mant += "." + rest;
                int ae = Math.Abs(e10);
                return mant + "e" + (e10 < 0 ? "-" : "+") + ae.ToString(CultureInfo.InvariantCulture).PadLeft(2, '0');
            }
            string s;
            if (e10 >= 0)
                s = digits.Substring(0, e10 + 1) + "." + digits.Substring(e10 + 1);
            else
                s = "0." + new string('0', -e10 - 1) + digits;
            if (s.Contains("."))
                s = s.TrimEnd('0').TrimEnd('.');
            return s;
        }

        /// <summary>
        /// Decimal text to double, correctly rounded short of the subnormals (where the GDScript's power of two
        /// underflows). For ASCII text: the GDScript counts code points, this UTF-16 units. Nothing in the sim calls it.
        /// </summary>
        public static double Parse(string text)
        {
            string s = StripEdges(text).ToLowerInvariant();
            if (s == "nan" || s == "-nan")
                return Gd.Nan;
            if (s == "inf" || s == "infinity" || s == "+inf")
                return double.PositiveInfinity;
            if (s == "-inf" || s == "-infinity")
                return double.NegativeInfinity;
            bool neg = s.StartsWith("-", StringComparison.Ordinal);
            if (s.StartsWith("-", StringComparison.Ordinal) || s.StartsWith("+", StringComparison.Ordinal))
                s = s.Substring(1);
            int exp10 = 0;
            int epos = s.IndexOf('e');
            if (epos >= 0)
            {
                exp10 = (int)ToInt(s.Substring(epos + 1));
                s = s.Substring(0, epos);
            }
            int dot = s.IndexOf('.');
            if (dot >= 0)
            {
                exp10 -= s.Length - dot - 1;
                s = s.Replace(".", "");
            }
            var n = new BigNat();
            foreach (char ch in s)
                n.MulSmall(10).AddSmall(ch - 48);
            double v = exp10 >= 0 ? ToDouble(n.MulPow10(exp10), 0) : ToDouble(n, -exp10);
            return neg ? -v : v;
        }

        /// <summary>String.strip_edges(): drops every character up to U+0020 from both ends.</summary>
        private static string StripEdges(string s)
        {
            int a = 0;
            int b = s.Length;
            while (a < b && s[a] <= 32)
                a++;
            while (b > a && s[b - 1] <= 32)
                b--;
            return s.Substring(a, b - a);
        }

        /// <summary>
        /// String.to_int(): the digits before the first '.', skipping anything else; a '-' before the first non-zero
        /// digit flips the sign. Overflow (an engine error) is not ported.
        /// </summary>
        private static long ToInt(string s)
        {
            int to = s.IndexOf('.');
            if (to < 0)
                to = s.Length;
            long integer = 0;
            long sign = 1;
            for (int i = 0; i < to; i++)
            {
                char c = s[i];
                if (c >= '0' && c <= '9')
                {
                    integer = integer * 10 + (c - '0');
                }
                else if (integer == 0 && c == '-')
                {
                    sign = -sign;
                }
            }
            return integer * sign;
        }
    }
}
