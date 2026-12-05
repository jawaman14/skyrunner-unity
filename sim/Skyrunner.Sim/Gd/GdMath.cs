using System;

namespace Skyrunner.Sim
{
    /// <summary>
    /// Godot's own semantics for the GDScript built-ins the simulation calls, where C# differs (docs/UNITY_PORT.md
    /// section 5). Each helper is tested against values printed by the engine (tests/fixtures/gd_semantics.json, written
    /// by tools/export_gd_semantics.gd). The rule for the port: a GDScript built-in becomes its Gd helper, never the
    /// nearest .NET call.
    /// </summary>
    public static partial class Gd
    {
        /// <summary>Godot's CMP_EPSILON, the tolerance of is_equal_approx and is_zero_approx.</summary>
        public const double CmpEpsilon = 0.00001;

        /// <summary>
        /// Godot's NAN: the positive quiet NaN (0x7ff8000000000000). .NET's double.NaN has the sign bit set, which a
        /// bit-for-bit comparison tells apart.
        /// </summary>
        public static readonly double Nan = BitConverter.Int64BitsToDouble(0x7ff8000000000000);

        /// <summary>
        /// <c>round(x)</c>: halves away from zero, like C's round (Math.Round's default is banker's rounding).
        /// Written out rather than Math.Round(x, AwayFromZero) so it doesn't depend on the runtime's implementation.
        /// </summary>
        public static double Round(double x)
        {
            double t = Math.Truncate(x);
            double frac = x - t; // exact: t is x with its fraction bits cleared
            if (Math.Abs(frac) >= 0.5)
                t += frac > 0 ? 1.0 : -1.0;
            return t;
        }

        /// <summary><c>roundi(x)</c>.</summary>
        public static long Roundi(double x) => Int(Round(x));

        /// <summary><c>floori(x)</c>.</summary>
        public static long Floori(double x) => Int(Math.Floor(x));

        /// <summary><c>ceili(x)</c>.</summary>
        public static long Ceili(double x) => Int(Math.Ceiling(x));

        /// <summary>
        /// <c>int(x)</c> for a float: truncation toward zero. Out of range or NaN gives long.MinValue, as x86-64 does in
        /// the Godot build CI runs (.NET 9 and later saturate instead, so a plain cast would differ).
        /// </summary>
        public static long Int(double x)
        {
            if (double.IsNaN(x) || x >= 9223372036854775808.0 || x < -9223372036854775808.0)
                return long.MinValue;
            return (long)x;
        }

        /// <summary><c>snappedf(x, step)</c>: floor(x / step + 0.5) * step, so halves go up, not away from zero.</summary>
        public static double Snappedf(double x, double step)
        {
            if (step != 0)
                x = Math.Floor(x / step + 0.5) * step;
            return x;
        }

        /// <summary><c>snappedi(x, step)</c>.</summary>
        public static long Snappedi(double x, long step) => Int(Snappedf(x, step));

        /// <summary><c>posmod(a, b)</c>: the remainder with b's sign. Godot returns 0 (with an error) for b == 0.</summary>
        public static long Posmod(long a, long b)
        {
            if (b == 0)
                return 0;
            long c = a % b;
            if ((c < 0 && b > 0) || (c > 0 && b < 0))
                c += b;
            return c;
        }

        /// <summary><c>fmod(x, y)</c>: C's fmod, which is C#'s % on doubles.</summary>
        public static double Fmod(double x, double y) => x % y;

        /// <summary><c>fposmod(x, y)</c>. Note fposmod(-1e-20, 360) is 360.0, not less than 360: the addition rounds.</summary>
        public static double Fposmod(double x, double y)
        {
            double value = x % y;
            if ((value < 0 && y > 0) || (value > 0 && y < 0))
                value += y;
            value += 0.0; // -0.0 becomes 0.0
            return value;
        }

        /// <summary><c>wrapf(value, min, max)</c>.</summary>
        public static double Wrapf(double value, double min, double max)
        {
            double range = max - min;
            if (IsZeroApprox(range))
                return min;
            double result = value - range * Math.Floor((value - min) / range);
            if (IsEqualApprox(result, max))
                return min;
            return result;
        }

        /// <summary><c>wrapi(value, min, max)</c>.</summary>
        public static long Wrapi(long value, long min, long max)
        {
            long range = max - min;
            return range == 0 ? min : min + ((value - min) % range + range) % range;
        }

        /// <summary><c>lerpf(from, to, weight)</c> = from + (to - from) * weight.</summary>
        public static double Lerpf(double from, double to, double weight) => from + (to - from) * weight;

        /// <summary>
        /// <c>clampf(v, lo, hi)</c>: lo when v &lt; lo, else hi when v &gt; hi, else v. Unlike Math.Clamp it never throws
        /// when lo &gt; hi.
        /// </summary>
        public static double Clampf(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary><c>clampi(v, lo, hi)</c>, the same order of tests as <see cref="Clampf"/>.</summary>
        public static long Clampi(long v, long lo, long hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary><c>is_equal_approx(a, b)</c>: exact, or within CMP_EPSILON scaled by |a| (at least CMP_EPSILON).</summary>
        public static bool IsEqualApprox(double a, double b)
        {
            if (a == b)
                return true;
            double tolerance = CmpEpsilon * Math.Abs(a);
            if (tolerance < CmpEpsilon)
                tolerance = CmpEpsilon;
            return Math.Abs(a - b) < tolerance;
        }

        /// <summary><c>is_zero_approx(x)</c>.</summary>
        public static bool IsZeroApprox(double x) => Math.Abs(x) < CmpEpsilon;

        /// <summary>
        /// <c>String.hash()</c> (and <c>hash()</c> of a String): djb2 over the string's Unicode code points, as unsigned
        /// 32 bits. Like the engine's, it stops at the first NUL. The map layout seeds its parcels with it.
        /// </summary>
        public static uint Hash(string s)
        {
            uint h = 5381;
            for (int i = 0; i < s.Length; i++)
            {
                int c = s[i];
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    c = char.ConvertToUtf32(s[i], s[i + 1]);
                    i++;
                }
                if (c == 0)
                    break;
                h = unchecked((h << 5) + h + (uint)c);
            }
            return h;
        }
    }
}
