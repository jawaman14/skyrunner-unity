using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;

namespace Skyrunner.Sim.Util
{
    /// <summary>
    /// scripts/util/py.gd: the Python semantics the ported game logic relies on, in one place. Stable sorts, first-wins
    /// min/max, floor division and modulo, CPython's hypot and round, and f-string number formatting. Proved against
    /// tests/fixtures/gd_semantics.json (the "py_*" rows).
    /// <para>
    /// Keys compare as GDScript's &lt; does: doubles and longs natively, strings by code point, anything else through
    /// <see cref="GdVariant.Less"/> (an int against a float as doubles). Keys GDScript can't compare (a string against
    /// an int) are a script error there and compare as false here.
    /// </para>
    /// </summary>
    public static class Py
    {
        private static class Lt<K>
        {
            public static readonly Func<K, K, bool> Less = Make();

            private static Func<K, K, bool> Make()
            {
                object f;
                if (typeof(K) == typeof(double))
                    f = (Func<double, double, bool>)((a, b) => a < b);
                else if (typeof(K) == typeof(long))
                    f = (Func<long, long, bool>)((a, b) => a < b);
                else if (typeof(K) == typeof(int))
                    f = (Func<int, int, bool>)((a, b) => a < b);
                else if (typeof(K) == typeof(string))
                    f = (Func<string, string, bool>)GdVariant.StringLess;
                else
                    f = (Func<K, K, bool>)((a, b) => GdVariant.Less(a, b));
                return (Func<K, K, bool>)f;
            }
        }

        /// <summary>sorted(items, key=key, reverse=reverse): stable (merge sort).</summary>
        public static List<T> SortedBy<T, K>(IReadOnlyList<T> items, Func<T, K> key, bool reverse = false)
        {
            var keyed = new List<(K k, T item)>(items.Count);
            for (int i = 0; i < items.Count; i++)
                keyed.Add((key(items[i]), items[i]));
            keyed = MergeSort(keyed, reverse);
            var outList = new List<T>(keyed.Count);
            foreach (var k in keyed)
                outList.Add(k.item);
            return outList;
        }

        private static List<(K k, T item)> MergeSort<T, K>(List<(K k, T item)> a, bool reverse)
        {
            if (a.Count <= 1)
                return a;
            int mid = a.Count / 2;
            var left = MergeSort(a.GetRange(0, mid), reverse);
            var right = MergeSort(a.GetRange(mid, a.Count - mid), reverse);
            var less = Lt<K>.Less;
            var outList = new List<(K k, T item)>(a.Count);
            int i = 0;
            int j = 0;
            while (i < left.Count && j < right.Count)
            {
                // stable: take from the left unless the right is strictly first
                bool takeRight = reverse ? less(left[i].k, right[j].k) : less(right[j].k, left[i].k);
                if (takeRight)
                {
                    outList.Add(right[j]);
                    j += 1;
                }
                else
                {
                    outList.Add(left[i]);
                    i += 1;
                }
            }
            while (i < left.Count)
                outList.Add(left[i++]);
            while (j < right.Count)
                outList.Add(right[j++]);
            return outList;
        }

        /// <summary>min(items, key=key, default=default): the first minimal item.</summary>
        public static T MinBy<T, K>(IEnumerable<T> items, Func<T, K> key, T dflt = default!)
        {
            T best = dflt;
            K bk = default!;
            bool first = true;
            var less = Lt<K>.Less;
            foreach (var it in items)
            {
                K k = key(it);
                if (first || less(k, bk))
                {
                    best = it;
                    bk = k;
                    first = false;
                }
            }
            return best;
        }

        /// <summary>max(items, key=key, default=default): the first maximal item.</summary>
        public static T MaxBy<T, K>(IEnumerable<T> items, Func<T, K> key, T dflt = default!)
        {
            T best = dflt;
            K bk = default!;
            bool first = true;
            var less = Lt<K>.Less;
            foreach (var it in items)
            {
                K k = key(it);
                if (first || less(bk, k))
                {
                    best = it;
                    bk = k;
                    first = false;
                }
            }
            return best;
        }

        public static bool Any<T>(IEnumerable<T> items, Func<T, bool> pred)
        {
            foreach (var it in items)
            {
                if (pred(it))
                    return true;
            }
            return false;
        }

        public static bool All<T>(IEnumerable<T> items, Func<T, bool> pred)
        {
            foreach (var it in items)
            {
                if (!pred(it))
                    return false;
            }
            return true;
        }

        public static long Count<T>(IEnumerable<T> items, Func<T, bool> pred)
        {
            long n = 0;
            foreach (var it in items)
            {
                if (pred(it))
                    n += 1;
            }
            return n;
        }

        /// <summary>A float sum, added in order.</summary>
        public static double SumBy<T>(IEnumerable<T> items, Func<T, double> f)
        {
            double s = 0.0;
            foreach (var it in items)
                s += f(it);
            return s;
        }

        public static T First<T>(IEnumerable<T> items, Func<T, bool> pred, T dflt = default!)
        {
            foreach (var it in items)
            {
                if (pred(it))
                    return it;
            }
            return dflt;
        }

        public static List<T> Filter<T>(IEnumerable<T> items, Func<T, bool> pred)
        {
            var outList = new List<T>();
            foreach (var it in items)
            {
                if (pred(it))
                    outList.Add(it);
            }
            return outList;
        }

        /// <summary>Python float a % b (the sign of the divisor).</summary>
        public static double Fmod(double a, double b) => Gd.Fposmod(a, b);

        /// <summary>Python int a % b.</summary>
        public static long Imod(long a, long b) => Gd.Posmod(a, b);

        /// <summary>Python int a // b (floor division).</summary>
        public static long Idiv(long a, long b)
        {
            long q = a / b;
            if (a % b != 0 && ((a < 0) != (b < 0)))
                q -= 1;
            return q;
        }

        public static double Wrap180(double a) => Gd.Fposmod(a + 180.0, 360.0) - 180.0;

        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        public static double Hypot(double x, double y) => PyMath.Hypot(x, y);

        public static double Dist2(IReadOnlyList<double> a, IReadOnlyList<double> b) => PyMath.Hypot(a[0] - b[0], a[1] - b[1]);

        public static double RoundN(double x, int n) => PyMath.RoundN(x, n);

        /// <summary>round(x) -> int, half to even.</summary>
        public static long RoundInt(double x) => PyMath.RoundInt(x);

        /// <summary>f"{x:.{n}f}".</summary>
        public static string F(double x, int n = 0) => PyMath.Fmt(x, n);

        /// <summary>f"{x:,}" for ints, f"{x:,.{n}f}" for floats.</summary>
        public static string Money(double x, int n = 0) => PyMath.FmtThousands(x, n);

        /// <summary>f"{x:0{w}.0f}" style zero padding for headings: "007".</summary>
        public static string F0(double x, int width)
        {
            string s = PyMath.Fmt(x, 0);
            while (s.Length < width)
                s = "0" + s;
            return s;
        }

        public static double Degrees(double r) => r * (180.0 / Math.PI);

        public static double Radians(double d) => d * (Math.PI / 180.0);

        /// <summary>del lst[:-n]: keep the last n entries in place.</summary>
        public static void KeepLast<T>(List<T> lst, int n)
        {
            if (lst.Count > n)
                lst.RemoveRange(0, lst.Count - n);
        }

        /// <summary>Python truthiness: None, 0, "", [] and {} are false; anything else (vectors and objects too) true.</summary>
        public static bool Truthy(object? x)
        {
            switch (x)
            {
                case null: return false;
                case bool b: return b;
                case double d: return d != 0;
                case float f: return f != 0;
                case long l: return l != 0;
                case int i: return i != 0;
                case string s: return s.Length != 0;
                case GdDict dict: return dict.Count != 0;
                case ICollection c: return c.Count != 0;
                default: return true;
            }
        }

        /// <summary>The shortest decimal that parses back to the same double, with JSON's names for the non-finite ones.</summary>
        public static string FloatRepr(double v)
        {
            if (double.IsNaN(v))
                return "NaN";
            if (double.IsInfinity(v))
                return v > 0 ? "Infinity" : "-Infinity";
            return PyMath.Repr(v);
        }

        /// <summary>json.dumps with lossless floats. Keys keep insertion order and are written as str(key).</summary>
        public static string Json(object? v)
        {
            switch (v)
            {
                case null: return "null";
                case bool b: return b ? "true" : "false";
                case long _:
                case int _:
                case short _:
                case sbyte _:
                case byte _:
                case ushort _:
                case uint _:
                    return Gd.Str(v);
                case double d: return FloatRepr(d);
                case float f: return FloatRepr(f);
                case string s: return GdJson.Stringify(s);
                case GdDict dict:
                {
                    var sb = new StringBuilder("{");
                    bool first = true;
                    foreach (var e in dict)
                    {
                        if (!first)
                            sb.Append(", ");
                        first = false;
                        sb.Append(GdJson.Stringify(Gd.Str(e.Key))).Append(": ").Append(Json(e.Value));
                    }
                    return sb.Append('}').ToString();
                }
                case IList list:
                {
                    var sb = new StringBuilder("[");
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (i > 0)
                            sb.Append(", ");
                        sb.Append(Json(list[i]));
                    }
                    return sb.Append(']').ToString();
                }
                default: return GdJson.Stringify(v);
            }
        }
    }
}
