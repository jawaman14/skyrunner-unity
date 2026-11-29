using System;

namespace Skyrunner.Sim
{
    /// <summary>
    /// Godot's <c>String::num_scientific(double)</c>: the Grisu2 algorithm as vendored in the engine
    /// (thirdparty/grisu2/grisu2.h, 4.7.2-stable), transliterated. It is what <c>JSON.stringify(x, "", true, true)</c>
    /// writes. Grisu2's digits round-trip but are not always the shortest possible, so the port runs Grisu2 itself
    /// rather than a shortest-digits algorithm. Formatted like printf's %g: fixed notation for 1e-4 &lt;= |x| &lt; 1e15,
    /// otherwise d.ddde±XX with at least two exponent digits. Godot's copy, unlike upstream, adds no ".0" itself.
    ///
    /// The upstream code is adapted from JSON for Modern C++ (nlohmann/json), after Florian Loitsch's reference
    /// implementation: MIT licence, Copyright (c) 2009 Florian Loitsch. See Loitsch, "Printing Floating-Point Numbers
    /// Quickly and Accurately with Integers", PLDI 2010.
    /// </summary>
    internal static class Grisu2
    {
        private struct DiyFp
        {
            public ulong F;
            public int E;

            public DiyFp(ulong f, int e)
            {
                F = f;
                E = e;
            }

            public static DiyFp Sub(DiyFp x, DiyFp y) => new DiyFp(x.F - y.F, x.E);

            // The upper 64 bits of the 128-bit product, rounded (ties up).
            public static DiyFp Mul(DiyFp x, DiyFp y)
            {
                ulong uLo = x.F & 0xFFFFFFFFu;
                ulong uHi = x.F >> 32;
                ulong vLo = y.F & 0xFFFFFFFFu;
                ulong vHi = y.F >> 32;
                ulong p0 = uLo * vLo;
                ulong p1 = uLo * vHi;
                ulong p2 = uHi * vLo;
                ulong p3 = uHi * vHi;
                ulong p0Hi = p0 >> 32;
                ulong p1Lo = p1 & 0xFFFFFFFFu;
                ulong p1Hi = p1 >> 32;
                ulong p2Lo = p2 & 0xFFFFFFFFu;
                ulong p2Hi = p2 >> 32;
                ulong q = p0Hi + p1Lo + p2Lo;
                q += 1UL << (64 - 32 - 1);
                ulong h = p3 + p2Hi + p1Hi + (q >> 32);
                return new DiyFp(h, x.E + y.E + 64);
            }

            public static DiyFp Normalize(DiyFp x)
            {
                while ((x.F >> 63) == 0)
                {
                    x.F <<= 1;
                    x.E--;
                }
                return x;
            }

            public static DiyFp NormalizeTo(DiyFp x, int targetExponent) => new DiyFp(x.F << (x.E - targetExponent), targetExponent);
        }

        private const int Alpha = -60;

        private static void ComputeBoundaries(double value, out DiyFp w, out DiyFp minus, out DiyFp plus)
        {
            const int precision = 53;
            const int bias = 1024 - 1 + (precision - 1);
            const int minExp = 1 - bias;
            const ulong hiddenBit = 1UL << (precision - 1);
            ulong bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
            ulong e = bits >> (precision - 1);
            ulong f = bits & (hiddenBit - 1);
            bool isDenormal = e == 0;
            var v = isDenormal ? new DiyFp(f, minExp) : new DiyFp(f + hiddenBit, (int)e - bias);
            bool lowerBoundaryIsCloser = f == 0 && e > 1;
            var mPlus = new DiyFp(2 * v.F + 1, v.E - 1);
            var mMinus = lowerBoundaryIsCloser ? new DiyFp(4 * v.F - 1, v.E - 2) : new DiyFp(2 * v.F - 1, v.E - 1);
            plus = DiyFp.Normalize(mPlus);
            minus = DiyFp.NormalizeTo(mMinus, plus.E);
            w = DiyFp.Normalize(v);
        }

        // c = f * 2^e ~= 10^k, every 8th power of ten from 10^-300 to 10^324.
        private static readonly (ulong f, int e, int k)[] CachedPowers =
        {
            (0xAB70FE17C79AC6CA, -1060, -300), (0xFF77B1FCBEBCDC4F, -1034, -292), (0xBE5691EF416BD60C, -1007, -284),
            (0x8DD01FAD907FFC3C, -980, -276), (0xD3515C2831559A83, -954, -268), (0x9D71AC8FADA6C9B5, -927, -260),
            (0xEA9C227723EE8BCB, -901, -252), (0xAECC49914078536D, -874, -244), (0x823C12795DB6CE57, -847, -236),
            (0xC21094364DFB5637, -821, -228), (0x9096EA6F3848984F, -794, -220), (0xD77485CB25823AC7, -768, -212),
            (0xA086CFCD97BF97F4, -741, -204), (0xEF340A98172AACE5, -715, -196), (0xB23867FB2A35B28E, -688, -188),
            (0x84C8D4DFD2C63F3B, -661, -180), (0xC5DD44271AD3CDBA, -635, -172), (0x936B9FCEBB25C996, -608, -164),
            (0xDBAC6C247D62A584, -582, -156), (0xA3AB66580D5FDAF6, -555, -148), (0xF3E2F893DEC3F126, -529, -140),
            (0xB5B5ADA8AAFF80B8, -502, -132), (0x87625F056C7C4A8B, -475, -124), (0xC9BCFF6034C13053, -449, -116),
            (0x964E858C91BA2655, -422, -108), (0xDFF9772470297EBD, -396, -100), (0xA6DFBD9FB8E5B88F, -369, -92),
            (0xF8A95FCF88747D94, -343, -84), (0xB94470938FA89BCF, -316, -76), (0x8A08F0F8BF0F156B, -289, -68),
            (0xCDB02555653131B6, -263, -60), (0x993FE2C6D07B7FAC, -236, -52), (0xE45C10C42A2B3B06, -210, -44),
            (0xAA242499697392D3, -183, -36), (0xFD87B5F28300CA0E, -157, -28), (0xBCE5086492111AEB, -130, -20),
            (0x8CBCCC096F5088CC, -103, -12), (0xD1B71758E219652C, -77, -4), (0x9C40000000000000, -50, 4),
            (0xE8D4A51000000000, -24, 12), (0xAD78EBC5AC620000, 3, 20), (0x813F3978F8940984, 30, 28),
            (0xC097CE7BC90715B3, 56, 36), (0x8F7E32CE7BEA5C70, 83, 44), (0xD5D238A4ABE98068, 109, 52),
            (0x9F4F2726179A2245, 136, 60), (0xED63A231D4C4FB27, 162, 68), (0xB0DE65388CC8ADA8, 189, 76),
            (0x83C7088E1AAB65DB, 216, 84), (0xC45D1DF942711D9A, 242, 92), (0x924D692CA61BE758, 269, 100),
            (0xDA01EE641A708DEA, 295, 108), (0xA26DA3999AEF774A, 322, 116), (0xF209787BB47D6B85, 348, 124),
            (0xB454E4A179DD1877, 375, 132), (0x865B86925B9BC5C2, 402, 140), (0xC83553C5C8965D3D, 428, 148),
            (0x952AB45CFA97A0B3, 455, 156), (0xDE469FBD99A05FE3, 481, 164), (0xA59BC234DB398C25, 508, 172),
            (0xF6C69A72A3989F5C, 534, 180), (0xB7DCBF5354E9BECE, 561, 188), (0x88FCF317F22241E2, 588, 196),
            (0xCC20CE9BD35C78A5, 614, 204), (0x98165AF37B2153DF, 641, 212), (0xE2A0B5DC971F303A, 667, 220),
            (0xA8D9D1535CE3B396, 694, 228), (0xFB9B7CD9A4A7443C, 720, 236), (0xBB764C4CA7A44410, 747, 244),
            (0x8BAB8EEFB6409C1A, 774, 252), (0xD01FEF10A657842C, 800, 260), (0x9B10A4E5E9913129, 827, 268),
            (0xE7109BFBA19C0C9D, 853, 276), (0xAC2820D9623BF429, 880, 284), (0x80444B5E7AA7CF85, 907, 292),
            (0xBF21E44003ACDD2D, 933, 300), (0x8E679C2F5E44FF8F, 960, 308), (0xD433179D9C8CB841, 986, 316),
            (0x9E19DB92B4E31BA9, 1013, 324),
        };

        private static (ulong f, int e, int k) GetCachedPowerForBinaryExponent(int e)
        {
            const int cachedPowersMinDecExp = -300;
            const int cachedPowersDecStep = 8;
            int f = Alpha - e - 1;
            int k = f * 78913 / (1 << 18) + (f > 0 ? 1 : 0);
            int index = (-cachedPowersMinDecExp + k + (cachedPowersDecStep - 1)) / cachedPowersDecStep;
            return CachedPowers[index];
        }

        private static int FindLargestPow10(uint n, out uint pow10)
        {
            if (n >= 1000000000) { pow10 = 1000000000; return 10; }
            if (n >= 100000000) { pow10 = 100000000; return 9; }
            if (n >= 10000000) { pow10 = 10000000; return 8; }
            if (n >= 1000000) { pow10 = 1000000; return 7; }
            if (n >= 100000) { pow10 = 100000; return 6; }
            if (n >= 10000) { pow10 = 10000; return 5; }
            if (n >= 1000) { pow10 = 1000; return 4; }
            if (n >= 100) { pow10 = 100; return 3; }
            if (n >= 10) { pow10 = 10; return 2; }
            pow10 = 1;
            return 1;
        }

        private static void Round(char[] buf, int len, ulong dist, ulong delta, ulong rest, ulong tenK)
        {
            while (rest < dist && delta - rest >= tenK && (rest + tenK < dist || dist - rest > rest + tenK - dist))
            {
                buf[len - 1]--;
                rest += tenK;
            }
        }

        private static void DigitGen(char[] buffer, ref int length, ref int decimalExponent, DiyFp mMinus, DiyFp w, DiyFp mPlus)
        {
            ulong delta = DiyFp.Sub(mPlus, mMinus).F;
            ulong dist = DiyFp.Sub(mPlus, w).F;
            var one = new DiyFp(1UL << -mPlus.E, mPlus.E);
            uint p1 = (uint)(mPlus.F >> -one.E);
            ulong p2 = mPlus.F & (one.F - 1);

            int k = FindLargestPow10(p1, out uint pow10);
            int n = k;
            while (n > 0)
            {
                uint d = p1 / pow10;
                uint r = p1 % pow10;
                buffer[length++] = (char)('0' + d);
                p1 = r;
                n--;
                ulong rest = ((ulong)p1 << -one.E) + p2;
                if (rest <= delta)
                {
                    decimalExponent += n;
                    ulong tenN = (ulong)pow10 << -one.E;
                    Round(buffer, length, dist, delta, rest, tenN);
                    return;
                }
                pow10 /= 10;
            }

            int m = 0;
            while (true)
            {
                p2 *= 10;
                ulong d = p2 >> -one.E;
                ulong r = p2 & (one.F - 1);
                buffer[length++] = (char)('0' + d);
                p2 = r;
                m++;
                delta *= 10;
                dist *= 10;
                if (p2 <= delta)
                    break;
            }
            decimalExponent -= m;
            ulong tenM = one.F;
            Round(buffer, length, dist, delta, p2, tenM);
        }

        private static void Core(char[] buf, ref int len, ref int decimalExponent, DiyFp mMinus, DiyFp v, DiyFp mPlus)
        {
            var cached = GetCachedPowerForBinaryExponent(mPlus.E);
            var cMinusK = new DiyFp(cached.f, cached.e);
            DiyFp w = DiyFp.Mul(v, cMinusK);
            DiyFp wMinus = DiyFp.Mul(mMinus, cMinusK);
            DiyFp wPlus = DiyFp.Mul(mPlus, cMinusK);
            var bigMMinus = new DiyFp(wMinus.F + 1, wMinus.E);
            var bigMPlus = new DiyFp(wPlus.F - 1, wPlus.E);
            decimalExponent = -cached.k;
            DigitGen(buf, ref len, ref decimalExponent, bigMMinus, w, bigMPlus);
        }

        private static string AppendExponent(int e)
        {
            bool negative = e < 0;
            uint k = (uint)(negative ? -e : e);
            string digits = k < 100 ? ((char)('0' + k / 10)).ToString() + (char)('0' + k % 10)
                : ((char)('0' + k / 100)).ToString() + (char)('0' + k % 100 / 10) + (char)('0' + k % 10);
            return (negative ? "-" : "+") + digits;
        }

        private static string FormatBuffer(char[] buf, int len, int decimalExponent, int minExp, int maxExp)
        {
            int k = len;
            int n = len + decimalExponent;
            string digits = new string(buf, 0, k);
            if (k <= n && n <= maxExp)
                return digits + new string('0', n - k); // digits[000]
            if (0 < n && n <= maxExp)
                return digits.Substring(0, n) + "." + digits.Substring(n); // dig.its
            if (minExp < n && n <= 0)
                return "0." + new string('0', -n) + digits; // 0.[000]digits
            string mantissa = k == 1 ? digits : digits.Substring(0, 1) + "." + digits.Substring(1);
            return mantissa + "e" + AppendExponent(n - 1);
        }

        /// <summary><c>grisu2::to_chars</c> for a finite double.</summary>
        public static string ToChars(double value)
        {
            bool negative = value < 0 || (value == 0 && double.IsNegativeInfinity(1 / value));
            string sign = negative ? "-" : "";
            if (negative)
                value = -value;
            if (value == 0)
                return sign + "0";
            var buf = new char[32];
            int len = 0;
            int decimalExponent = 0;
            ComputeBoundaries(value, out DiyFp w, out DiyFp minus, out DiyFp plus);
            Core(buf, ref len, ref decimalExponent, minus, w, plus);
            return sign + FormatBuffer(buf, len, decimalExponent, -4, 15);
        }
    }
}
