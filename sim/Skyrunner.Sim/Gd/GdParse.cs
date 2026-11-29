namespace Skyrunner.Sim
{
    public static partial class Gd
    {
        // Largest base-10 exponent worth computing; anything larger has already under- or overflowed.
        private const int MaxExponent = 511;

        // 10^(2^i): decimal exponents are built from these one bit at a time.
        private static readonly double[] PowersOf10 = { 10.0, 100.0, 1.0e4, 1.0e8, 1.0e16, 1.0e32, 1.0e64, 1.0e128, 1.0e256 };

        /// <summary>
        /// <c>String.to_float()</c>, and the number parser of Godot's JSON and of GDScript's own float literals: the
        /// engine's built-in strtod (after Tcl's), which is not correctly rounded. It keeps at most 18 mantissa digits in
        /// two 9-digit integers and scales by a product of powers of ten, so it can be an ulp off and turns
        /// 2.2250738585072014e-308 into 0. Every number the game reads from its JSON and XML data goes through it, so
        /// the port must parse with this, never double.Parse. Leading spaces, tabs and newlines are skipped and the
        /// parse stops at the first character that doesn't fit ("12.5abc" is 12.5); no number at all is 0. Only the
        /// first 18 digits count, leading zeros included, so "0.000000000000000000001234" is 0.
        /// </summary>
        public static double ToFloat(string s)
        {
            return ToFloat(s, 0, out _);
        }

        /// <summary>
        /// The same parser from <paramref name="start"/>, with where it stopped (the engine's end pointer): just past the
        /// number, or <paramref name="start"/> itself when there was none. The JSON reader reads its numbers this way.
        /// </summary>
        internal static double ToFloat(string s, int start, out int end)
        {
            int p = start;
            int n = s.Length;
            while (p < n && (s[p] == ' ' || s[p] == '\t' || s[p] == '\n'))
                p++;
            bool sign = false;
            if (p < n && s[p] == '-')
            {
                sign = true;
                p++;
            }
            else if (p < n && s[p] == '+')
            {
                p++;
            }

            // Count the mantissa's characters (the point included) and find the point.
            int decPt = -1;
            int mantSize;
            for (mantSize = 0; ; mantSize++)
            {
                char c = p < n ? s[p] : '\0';
                if (c < '0' || c > '9')
                {
                    if (c != '.' || decPt >= 0)
                        break;
                    decPt = mantSize;
                }
                p++;
            }

            int pExp = p;
            p -= mantSize;
            if (decPt < 0)
                decPt = mantSize;
            else
                mantSize -= 1; // one of them was the point
            int fracExp;
            if (mantSize > 18)
            {
                fracExp = decPt - 18;
                mantSize = 18;
            }
            else
            {
                fracExp = decPt - mantSize;
            }
            if (mantSize == 0)
            {
                end = start;
                return sign ? -0.0 : 0.0;
            }

            int frac1 = 0;
            for (; mantSize > 9; mantSize--)
            {
                char c = s[p++];
                if (c == '.')
                    c = s[p++];
                frac1 = 10 * frac1 + (c - '0');
            }
            int frac2 = 0;
            for (; mantSize > 0; mantSize--)
            {
                char c = s[p++];
                if (c == '.')
                    c = s[p++];
                frac2 = 10 * frac2 + (c - '0');
            }
            double fraction = 1.0e9 * frac1 + frac2;

            // The exponent field, if there is a valid one.
            p = pExp;
            end = pExp;
            int exp = 0;
            bool expSign = false;
            if (p < n && (s[p] == 'E' || s[p] == 'e'))
            {
                int q = p + 1;
                if (q < n && s[q] == '-')
                {
                    expSign = true;
                    q++;
                }
                else if (q < n && s[q] == '+')
                {
                    q++;
                }
                if (q < n && s[q] >= '0' && s[q] <= '9')
                {
                    while (q < n && s[q] >= '0' && s[q] <= '9')
                    {
                        exp = exp * 10 + (s[q] - '0');
                        if (exp > 1000000)
                            exp = 1000000; // far past MaxExponent; keeps the int from overflowing
                        q++;
                    }
                    end = q;
                }
                else
                {
                    // An "e" with no digits after it: the engine jumps straight to the end, so the mantissa is
                    // returned unscaled, point and all ignored ("1.5e" is 15.0), and the "e" is not consumed.
                    return sign ? -fraction : fraction;
                }
            }
            exp = expSign ? fracExp - exp : fracExp + exp;

            if (exp < 0)
            {
                expSign = true;
                exp = -exp;
            }
            else
            {
                expSign = false;
            }
            if (exp > MaxExponent)
                exp = MaxExponent;
            double dblExp = 1.0;
            for (int d = 0; exp != 0; exp >>= 1, d++)
            {
                if ((exp & 1) != 0)
                    dblExp *= PowersOf10[d];
            }
            fraction = expSign ? fraction / dblExp : fraction * dblExp;
            return sign ? -fraction : fraction;
        }
    }
}
