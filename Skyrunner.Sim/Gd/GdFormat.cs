using System;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Skyrunner.Sim
{
    public static partial class Gd
    {
        // How the engine prints a float, as measured (tests/fixtures/gd_semantics.json): the value is first rounded to
        // 17 significant digits, exact ties to even, then to the decimals asked for with halves rounded up (away from
        // zero), so "%.1f" % 0.25 is "0.3" where C's printf says "0.2", and 1e300 prints as 17 digits and zeros. The
        // digits are generated here with BigInteger, not by .NET's formatting, which differs between .NET, Mono and
        // IL2CPP; this way the message log and the saves read the same in every runtime.

        private static readonly ulong[] Pow10U64 =
        {
            1UL, 10UL, 100UL, 1000UL, 10000UL, 100000UL, 1000000UL, 10000000UL, 100000000UL, 1000000000UL,
            10000000000UL, 100000000000UL, 1000000000000UL, 10000000000000UL, 100000000000000UL,
            1000000000000000UL, 10000000000000000UL, 100000000000000000UL, 1000000000000000000UL,
        };

        /// <summary>
        /// A positive finite a as q * 10^(k - 16), q a 17-digit integer, rounded from a's exact binary value with ties
        /// to even; k is the decimal exponent of q's first digit.
        /// </summary>
        private static void Digits17(double a, out ulong q, out int k)
        {
            long bits = BitConverter.DoubleToInt64Bits(a);
            int exp = (int)((bits >> 52) & 0x7FF);
            long mant = bits & 0xFFFFFFFFFFFFFL;
            int e2;
            if (exp == 0)
            {
                e2 = -1074;
            }
            else
            {
                mant |= 1L << 52;
                e2 = exp - 1075;
            }
            BigInteger num = mant;
            BigInteger den = BigInteger.One;
            if (e2 >= 0)
                num <<= e2;
            else
                den <<= -e2;
            k = (int)Math.Floor(Math.Log10(a));
            BigInteger low = BigInteger.Pow(10, 16);
            BigInteger high = low * 10;
            while (true)
            {
                int s = 16 - k;
                BigInteger n = s >= 0 ? num * BigInteger.Pow(10, s) : num;
                BigInteger d = s >= 0 ? den : den * BigInteger.Pow(10, -s);
                BigInteger qq = BigInteger.DivRem(n, d, out BigInteger r);
                if (qq < low)
                {
                    k--;
                    continue;
                }
                if (qq >= high)
                {
                    k++;
                    continue;
                }
                BigInteger twice = r * 2;
                if (twice > d || (twice == d && !qq.IsEven))
                    qq += 1;
                if (qq == high)
                {
                    qq = low;
                    k++;
                }
                q = (ulong)qq;
                return;
            }
        }

        /// <summary>
        /// A non-negative finite a in fixed notation with exactly <paramref name="decimals"/> digits after the point
        /// (none, and no point, for 0), from its 17 significant digits, halves rounded up.
        /// </summary>
        private static string Fixed(double a, int decimals)
        {
            string digits;
            if (a == 0)
            {
                digits = "0";
            }
            else
            {
                Digits17(a, out ulong q, out int k);
                int s = k - 16 + decimals;
                if (s >= 0)
                {
                    digits = (new BigInteger(q) * BigInteger.Pow(10, s)).ToString(CultureInfo.InvariantCulture);
                }
                else if (-s > 17)
                {
                    digits = "0";
                }
                else
                {
                    ulong p = Pow10U64[-s];
                    ulong r = q / p;
                    if ((q % p) * 2 >= p)
                        r++;
                    digits = r.ToString(CultureInfo.InvariantCulture);
                }
            }
            if (decimals <= 0)
                return digits;
            if (digits.Length < decimals + 1)
                digits = new string('0', decimals + 1 - digits.Length) + digits;
            return digits.Substring(0, digits.Length - decimals) + "." + digits.Substring(digits.Length - decimals);
        }

        /// <summary>
        /// <c>str(x)</c> for a float, and the "%s" of one. A value that is an integer (as int64) prints with ".0"; any
        /// other with 14 decimals less one per power of ten above 10, trailing zeros dropped but one kept after the
        /// point. Where that leaves exactly 0 decimals the value is rounded to a whole number with no ".0"; where it goes
        /// negative all 17 significant digits print. -0.0 prints as "0.0", a tiny negative as "-0.0".
        /// </summary>
        public static string Str(double x)
        {
            if (double.IsNaN(x))
                return "nan";
            if (double.IsInfinity(x))
                return x > 0 ? "inf" : "-inf";
            long li = Int(x);
            if (x == li)
                return li.ToString(CultureInfo.InvariantCulture) + ".0";
            double a = Math.Abs(x);
            int decimals = 14;
            if (a > 10)
                decimals -= (int)Math.Floor(Math.Log10(a));
            string sign = x < 0 ? "-" : "";
            if (decimals == 0)
                return sign + Fixed(a, 0); // 10^14 to 10^15: rounded to a whole number, and no ".0"
            if (decimals < 0)
            {
                // past 10^15 the engine prints all 17 significant digits ("1000000000000000.2", "1e19" in full)
                Digits17(a, out _, out int k);
                decimals = Math.Max(0, 16 - k);
            }
            string s = Fixed(a, decimals);
            int dot = s.IndexOf('.');
            if (dot < 0)
            {
                s += ".0";
            }
            else
            {
                int end = s.Length;
                while (end > dot + 2 && s[end - 1] == '0')
                    end--;
                s = s.Substring(0, end);
            }
            return sign + s;
        }

        /// <summary>
        /// <c>str(v)</c> for the value types the port has so far: null, bool, integers, floats and strings. Anything
        /// else (arrays, dictionaries, vectors, objects) throws until its Godot form is ported and measured.
        /// </summary>
        public static string Str(object? v)
        {
            switch (v)
            {
                case null:
                    return "<null>";
                case string s:
                    return s;
                case bool b:
                    return b ? "true" : "false";
                case double d:
                    return Str(d);
                case float f:
                    return Str((double)f);
                case long l:
                    return l.ToString(CultureInfo.InvariantCulture);
                case int i:
                    return i.ToString(CultureInfo.InvariantCulture);
                case uint u:
                    return u.ToString(CultureInfo.InvariantCulture);
                case short sh:
                    return sh.ToString(CultureInfo.InvariantCulture);
                case ushort us:
                    return us.ToString(CultureInfo.InvariantCulture);
                case byte by:
                    return by.ToString(CultureInfo.InvariantCulture);
                case sbyte sb:
                    return sb.ToString(CultureInfo.InvariantCulture);
                default:
                    throw new NotSupportedException("Gd.Str: no Godot form ported yet for " + v.GetType().Name);
            }
        }

        private static bool IsNum(object? v) => v is long || v is int || v is short || v is sbyte || v is byte
            || v is ushort || v is uint || v is double || v is float;

        private static long ToInt64(object v) => v is double d ? Int(d) : v is float f ? Int(f) : Convert.ToInt64(v, CultureInfo.InvariantCulture);

        private static double ToDouble(object v) => v is double d ? d : Convert.ToDouble(v, CultureInfo.InvariantCulture);

        private static int CodePoints(string s)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                    i++;
                n++;
            }
            return n;
        }

        private static string Pad(string s, int width, char c, bool right)
        {
            int n = width - CodePoints(s);
            if (n <= 0)
                return s;
            return right ? s + new string(c, n) : new string(c, n) + s;
        }

        private static string Digits(ulong v, int radix, bool upper)
        {
            if (radix == 10)
                return v.ToString(CultureInfo.InvariantCulture);
            const string Lower = "0123456789abcdefghijklmnopqrstuvwxyz";
            const string UpperDigits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            string table = upper ? UpperDigits : Lower;
            if (v == 0)
                return "0";
            var sb = new StringBuilder();
            while (v != 0)
            {
                sb.Insert(0, table[(int)(v % (ulong)radix)]);
                v /= (ulong)radix;
            }
            return sb.ToString();
        }

        /// <summary>
        /// GDScript's <c>fmt % values</c> (String::sprintf): %s %d %o %x %X %f %c %%, with the flags - + 0 u, a width,
        /// a precision and *. %v (vectors) is not ported yet. A bad format throws FormatException with the engine's
        /// message (in GDScript it is a script error).
        /// </summary>
        public static string Format(string fmt, params object?[] values)
        {
            var output = new StringBuilder(fmt.Length + 16);
            bool inFormat = false;
            int valueIndex = 0;
            int minChars = 0;
            int minDecimals = 0;
            bool inDecimals = false;
            bool padWithZeros = false;
            bool leftJustified = false;
            bool showSign = false;
            bool asUnsigned = false;

            for (int ci = 0; ci < fmt.Length; ci++)
            {
                char c = fmt[ci];
                if (!inFormat)
                {
                    if (c == '%')
                    {
                        inFormat = true;
                        minChars = 0;
                        minDecimals = 6;
                        padWithZeros = false;
                        leftJustified = false;
                        showSign = false;
                        inDecimals = false;
                    }
                    else
                    {
                        output.Append(c);
                    }
                    continue;
                }
                switch (c)
                {
                    case '%':
                        output.Append('%');
                        inFormat = false;
                        break;
                    case 'd':
                    case 'o':
                    case 'x':
                    case 'X':
                    {
                        object? v = Arg(values, valueIndex);
                        if (!IsNum(v))
                            throw new FormatException("a number is required");
                        long value = ToInt64(v!);
                        int radix = c == 'd' ? 10 : c == 'o' ? 8 : 16;
                        string str;
                        bool negative = value < 0 && !asUnsigned;
                        if (!asUnsigned)
                        {
                            ulong mag = value < 0 ? unchecked((ulong)(-(value + 1)) + 1) : (ulong)value;
                            str = Digits(mag, radix, c == 'X');
                        }
                        else
                        {
                            ulong u = unchecked((ulong)value);
                            // in unsigned hex, a value that fits in 32 bits is trimmed to them
                            if (radix == 16 && value < 0 && value >= int.MinValue)
                                u &= 0xffffffffUL;
                            str = Digits(u, radix, c == 'X');
                        }
                        int numberLen = str.Length;
                        int padCount = (negative || showSign) ? minChars - 1 : minChars;
                        str = Pad(str, padCount, padWithZeros ? '0' : ' ', leftJustified);
                        if (showSign || negative)
                        {
                            string sign = negative ? "-" : "+";
                            str = leftJustified ? sign + str : str.Insert(padWithZeros ? 0 : str.Length - numberLen, sign);
                        }
                        output.Append(str);
                        valueIndex++;
                        inFormat = false;
                        break;
                    }
                    case 'f':
                    {
                        object? v = Arg(values, valueIndex);
                        if (!IsNum(v))
                            throw new FormatException("a number is required");
                        double value = ToDouble(v!);
                        bool isNegative = BitConverter.DoubleToInt64Bits(value) < 0;
                        bool isFinite = !double.IsNaN(value) && !double.IsInfinity(value);
                        string str = isFinite ? Fixed(Math.Abs(value), minDecimals) : double.IsNaN(value) ? "nan" : "inf";
                        int initialLen = str.Length;
                        int padCount = (isNegative || showSign) ? minChars - 1 : minChars;
                        str = Pad(str, padCount, padWithZeros && isFinite ? '0' : ' ', leftJustified);
                        if (showSign || isNegative)
                        {
                            string sign = isNegative ? "-" : "+";
                            str = leftJustified ? sign + str : str.Insert(padWithZeros ? 0 : str.Length - initialLen, sign);
                        }
                        output.Append(str);
                        valueIndex++;
                        inFormat = false;
                        break;
                    }
                    case 's':
                    {
                        string str = Str(Arg(values, valueIndex));
                        output.Append(Pad(str, minChars, ' ', leftJustified));
                        valueIndex++;
                        inFormat = false;
                        break;
                    }
                    case 'c':
                    {
                        object? v = Arg(values, valueIndex);
                        string str;
                        if (IsNum(v))
                        {
                            long cp = ToInt64(v!);
                            if (cp < 0)
                                throw new FormatException("unsigned integer is lower than minimum");
                            if (cp >= 0xd800 && cp <= 0xdfff)
                                throw new FormatException("unsigned integer is invalid Unicode character");
                            if (cp > 0x10ffff)
                                throw new FormatException("unsigned integer is greater than maximum");
                            str = char.ConvertFromUtf32((int)cp);
                        }
                        else if (v is string s && CodePoints(s) == 1)
                        {
                            str = s;
                        }
                        else
                        {
                            throw new FormatException("%c requires number or single-character string");
                        }
                        output.Append(Pad(str, minChars, ' ', leftJustified));
                        valueIndex++;
                        inFormat = false;
                        break;
                    }
                    case '-':
                        leftJustified = true;
                        break;
                    case '+':
                        showSign = true;
                        break;
                    case 'u':
                        asUnsigned = true;
                        break;
                    case '.':
                        if (inDecimals)
                            throw new FormatException("too many decimal points in format");
                        inDecimals = true;
                        minDecimals = 0;
                        break;
                    case '*':
                    {
                        object? v = Arg(values, valueIndex);
                        if (!IsNum(v))
                            throw new FormatException("* wants number or vector");
                        int size = (int)ToInt64(v!);
                        if (inDecimals)
                            minDecimals = size;
                        else
                            minChars = size;
                        valueIndex++;
                        break;
                    }
                    case 'v':
                        throw new NotSupportedException("Gd.Format: %v (vectors) is not ported yet");
                    default:
                        if (c >= '0' && c <= '9')
                        {
                            int n = c - '0';
                            if (inDecimals)
                            {
                                minDecimals = minDecimals * 10 + n;
                            }
                            else if (c == '0' && minChars == 0)
                            {
                                if (!leftJustified)
                                    padWithZeros = true;
                            }
                            else
                            {
                                minChars = minChars * 10 + n;
                            }
                            break;
                        }
                        throw new FormatException("unsupported format character");
                }
            }
            if (inFormat)
                throw new FormatException("incomplete format");
            if (valueIndex != values.Length)
                throw new FormatException("not all arguments converted during string formatting");
            return output.ToString();
        }

        private static object? Arg(object?[] values, int index)
        {
            if (index >= values.Length)
                throw new FormatException("not enough arguments for format string");
            return values[index];
        }
    }
}
