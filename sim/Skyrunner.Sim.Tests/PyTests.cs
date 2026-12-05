using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using NUnit.Framework;
using Skyrunner.Sim.Util;

namespace Skyrunner.Sim.Tests
{
    /// <summary>
    /// The prototype's helpers, Py, PyMath and BigNat (the Unity version's ROADMAP, A3), against the rows the engine
    /// printed for scripts/util/py.gd, py_math.gd and big_nat.gd in tests/fixtures/gd_semantics.json. Floats bit for bit.
    /// </summary>
    public partial class GdSemanticsTests
    {
        private static string Num(long n) => n.ToString(CultureInfo.InvariantCulture);

        private static List<object?> Keys(JsonElement typedList) => typedList.EnumerateArray().Select(Value).ToList();

        [Test]
        public void Py_sorted_by_min_by_and_max_by_match_the_engine()
        {
            Check((c, op) =>
            {
                var keys = Keys(c[1][0]);
                var items = Enumerable.Range(0, keys.Count).Select(i => (object?)(long)i).ToList();
                Func<object?, object?> key = i => keys[(int)(long)i!];
                string got;
                switch (op)
                {
                    case "py_sorted_by":
                    {
                        bool rev = c[1][1].GetBoolean();
                        var sorted = Py.SortedBy(items, key, rev).Select(i => (long)i!).ToList();
                        got = "[" + string.Join(",", sorted.Select(Num)) + "]";
                        // the same order through the typed double path, when every key is a number
                        if (keys.All(k => k is long || k is double))
                        {
                            var asDouble = Py.SortedBy(Enumerable.Range(0, keys.Count).ToList(),
                                i => keys[i] is long l ? (double)l : (double)keys[i]!, rev);
                            string viaDouble = "[" + string.Join(",", asDouble) + "]";
                            if (viaDouble != got)
                                got += " (typed double: " + viaDouble + ")";
                        }
                        return (got, c[2].GetRawText());
                    }
                    case "py_min_by":
                        return (Enc(Py.MinBy(items, key)), Enc(Value(c[2])));
                    default:
                        return (Enc(Py.MaxBy(items, key)), Enc(Value(c[2])));
                }
            }, "py_sorted_by", "py_min_by", "py_max_by");
        }

        [Test]
        public void Py_number_helpers_match_the_engine()
        {
            Check((c, op) =>
            {
                var a = c[1];
                switch (op)
                {
                    case "py_sum_by":
                        return Float(Py.SumBy(Keys(a[0]), x => x is long l ? l : (double)x!), c[2]);
                    case "py_idiv": return (Num(Py.Idiv(a[0].GetInt64(), a[1].GetInt64())), c[2].GetRawText());
                    case "py_imod": return (Num(Py.Imod(a[0].GetInt64(), a[1].GetInt64())), c[2].GetRawText());
                    case "py_wrap180": return Float(Py.Wrap180(F(a[0])), c[2]);
                    case "py_clamp": return Float(Py.Clamp(F(a[0]), F(a[1]), F(a[2])), c[2]);
                    case "py_degrees": return Float(Py.Degrees(F(a[0])), c[2]);
                    case "py_radians": return Float(Py.Radians(F(a[0])), c[2]);
                    case "py_round_n": return Float(Py.RoundN(F(a[0]), a[1].GetInt32()), c[2]);
                    default: return (Num(Py.RoundInt(F(a[0]))), c[2].GetRawText());
                }
            }, "py_sum_by", "py_idiv", "py_imod", "py_wrap180", "py_clamp", "py_degrees", "py_radians", "py_round_n",
                "py_round_int");
        }

        [Test]
        public void Py_formatting_matches_the_engine()
        {
            Check((c, op) =>
            {
                var a = c[1];
                string want = c[2].GetString()!;
                switch (op)
                {
                    case "py_f": return (Py.F(F(a[0]), a[1].GetInt32()), want);
                    case "py_money": return (Py.Money(F(a[0]), a[1].GetInt32()), want);
                    case "py_f0": return (Py.F0(F(a[0]), a[1].GetInt32()), want);
                    case "pymath_repr": return (PyMath.Repr(F(a[0])), want);
                    default: return (Py.FloatRepr(F(a[0])), want);
                }
            }, "py_f", "py_money", "py_f0", "pymath_repr", "py_float_repr");
        }

        /// <summary>
        /// Bit for bit, except that a NaN computed from other NaNs (hypot of subnormals goes through -h * h with h NaN)
        /// only has to be a NaN: which operand's sign x86 keeps depends on the order a compiler puts them in, so GCC's
        /// Godot and RyuJIT disagree, and nothing in the game can tell (str() prints "nan" for both). The NaN the
        /// GDScript returns by name (NAN) is still compared bit for bit, through Float.
        /// </summary>
        private static (string, string) FloatArithmeticNan(double got, JsonElement want) =>
            double.IsNaN(got) && double.IsNaN(F(want)) ? ("NaN", "NaN") : Float(got, want);

        [Test]
        public void PyMath_parse_hypot_log1p_and_frexp_match_the_engine()
        {
            Check((c, op) =>
            {
                var a = c[1];
                switch (op)
                {
                    case "pymath_parse": return Float(PyMath.Parse(a[0].GetString()!), c[2]);
                    case "pymath_hypot":
                    {
                        double x = F(a[0]);
                        double y = F(a[1]);
                        double h = PyMath.Hypot(x, y);
                        // only the subnormal inputs reach NaN by arithmetic; a NaN input returns NAN itself
                        return double.IsNaN(x) || double.IsNaN(y) ? Float(h, c[2]) : FloatArithmeticNan(h, c[2]);
                    }
                    case "pymath_hypot3": return Float(PyMath.Hypot3(F(a[0]), F(a[1]), F(a[2])), c[2]);
                    case "pymath_log1p": return Float(PyMath.Log1p(F(a[0])), c[2]);
                    default:
                    {
                        var (m, e) = PyMath.Frexp(F(a[0]));
                        return (Show(m) + " " + e, Show(F(c[2][0])) + " " + c[2][1].GetInt32());
                    }
                }
            }, "pymath_parse", "pymath_hypot", "pymath_hypot3", "pymath_log1p", "pymath_frexp");
        }

        [Test]
        public void Py_truthy_json_and_keep_last_match_the_engine()
        {
            Check((c, op) =>
            {
                var a = c[1];
                switch (op)
                {
                    case "py_truthy": return (Py.Truthy(Value(a[0])) ? "true" : "false", c[2].GetRawText());
                    case "py_json": return (Py.Json(Value(a[0])), c[2].GetString()!);
                    default:
                    {
                        var list = a[0].EnumerateArray().Select(x => x.GetInt64()).ToList();
                        Py.KeepLast(list, a[1].GetInt32());
                        return ("[" + string.Join(",", list.Select(Num)) + "]", c[2].GetRawText());
                    }
                }
            }, "py_truthy", "py_json", "py_keep_last");
        }

        private static string Q(string s) => "\"" + s + "\"";

        [Test]
        public void BigNat_matches_the_engine()
        {
            Check((c, op) =>
            {
                if (op == "bignat")
                {
                    var n = BigNat.Of(c[1][0].GetInt64());
                    var steps = new List<string>();
                    foreach (var step in c[1][1].EnumerateArray())
                    {
                        int arg = step[1].GetInt32();
                        string ret = "null";
                        switch (step[0].GetString())
                        {
                            case "mul_pow10": n.MulPow10(arg); break;
                            case "shl": n.Shl(arg); break;
                            case "mul_small": n.MulSmall(arg); break;
                            case "add_small": n.AddSmall(arg); break;
                            case "div_pow10_sticky": ret = n.DivPow10Sticky(arg) ? "true" : "false"; break;
                            case "shr_sticky": ret = n.ShrSticky(arg) ? "true" : "false"; break;
                            case "div_small": ret = Num(n.DivSmall(arg)); break;
                            default: throw new InvalidOperationException(step[0].GetString());
                        }
                        steps.Add("[" + Q(n.ToDecimal()) + "," + ret + "," + n.BitLength() + "]");
                    }
                    return ("[" + string.Join(",", steps) + "]", c[2].GetRawText());
                }
                var p = c[1];
                var a = BigNat.Of(p[0][0].GetInt64()).Shl(p[0][1].GetInt32());
                var b = BigNat.Of(p[1][0].GetInt64()).Shl(p[1][1].GetInt32());
                var (q, r) = BigNat.DivMod(a, b);
                int cmp = BigNat.Cmp(a, b);
                string diff = cmp >= 0 ? Q(a.Copy().Sub(b).ToDecimal()) : "null";
                string got = "[" + string.Join(",", Q(a.ToDecimal()), Q(b.ToDecimal()), cmp.ToString(CultureInfo.InvariantCulture),
                    Q(q.ToDecimal()), Q(r.ToDecimal()), diff) + "]";
                return (got, c[2].GetRawText());
            }, "bignat", "bignat_pair");
        }

        private static BigInteger Big(BigNat n)
        {
            var v = BigInteger.Zero;
            for (int i = n.Limbs.Count - 1; i >= 0; i--)
                v = (v << BigNat.Bits) | n.Limbs[i];
            return v;
        }

        /// <summary>Beyond the table: every operation against .NET's BigInteger, over seeded random values.</summary>
        [Test]
        public void BigNat_agrees_with_BigInteger()
        {
            var rng = new PyRandom(20261205);
            for (int round = 0; round < 400; round++)
            {
                var n = BigNat.Of(rng.RandBelow(1L << 40));
                n.Shl((int)rng.RandBelow(300)).AddSmall(rng.RandBelow(1L << 24));
                var want = Big(n);
                Assert.That(n.ToDecimal(), Is.EqualTo(want.ToString(CultureInfo.InvariantCulture)));
                Assert.That(n.BitLength(), Is.EqualTo((int)want.GetBitLength()));
                int k = (int)rng.RandBelow(40);
                var m = n.Copy();
                bool sticky = m.DivPow10Sticky(k);
                var p10 = BigInteger.Pow(10, k);
                Assert.That(Big(m), Is.EqualTo(want / p10), "div_pow10");
                Assert.That(sticky, Is.EqualTo(want % p10 != 0), "div_pow10 sticky");
                int s = (int)rng.RandBelow(200);
                m = n.Copy();
                sticky = m.ShrSticky(s);
                Assert.That(Big(m), Is.EqualTo(want >> s), "shr");
                Assert.That(sticky, Is.EqualTo((want & ((BigInteger.One << s) - 1)) != 0), "shr sticky");
                var d = BigNat.Of(rng.RandBelow(1L << 50) + 1).Shl((int)rng.RandBelow(120));
                var (q, r) = BigNat.DivMod(n, d);
                Assert.That(Big(q), Is.EqualTo(want / Big(d)), "divmod q");
                Assert.That(Big(r), Is.EqualTo(want % Big(d)), "divmod r");
                Assert.That(BigNat.Cmp(n, d), Is.EqualTo(want.CompareTo(Big(d))), "cmp");
                long small = rng.RandBelow(1L << 30);
                Assert.That(Big(n.Copy().MulSmall(small)), Is.EqualTo(want * small), "mul_small");
                Assert.That(Big(n.Copy().MulPow10(k)), Is.EqualTo(want * p10), "mul_pow10");
            }
        }
    }
}
