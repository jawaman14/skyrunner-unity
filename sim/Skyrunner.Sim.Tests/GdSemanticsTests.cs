using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;

namespace Skyrunner.Sim.Tests
{
    /// <summary>
    /// The Gd helpers against the engine's own answers: tests/fixtures/gd_semantics.json, printed by Godot through
    /// tools/export_gd_semantics.gd (and kept honest by tests/test_gd_semantics.gd on the Godot side). Exact: floats are
    /// compared bit for bit.
    /// </summary>
    public partial class GdSemanticsTests
    {
        private static List<JsonElement> Cases(params string[] ops)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Repo.Fixture("gd_semantics.json")));
            return doc.RootElement.GetProperty("cases").EnumerateArray()
                .Where(c => ops.Contains(c[0].GetString()))
                .Select(c => c.Clone())
                .ToList();
        }

        private static double F(JsonElement e) =>
            BitConverter.Int64BitsToDouble(unchecked((long)ulong.Parse(e.GetString()!, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));

        private static string Bits(double x) => unchecked((ulong)BitConverter.DoubleToInt64Bits(x)).ToString("x16", CultureInfo.InvariantCulture);

        private static string Show(double x) => x.ToString("R", CultureInfo.InvariantCulture) + " (" + Bits(x) + ")";

        private static object? Typed(JsonElement a)
        {
            switch (a[0].GetString())
            {
                case "f": return F(a[1]);
                case "i": return a[1].GetInt64();
                case "s": return a[1].GetString();
                case "b": return a[1].GetBoolean();
                default: return null;
            }
        }

        /// <summary>Runs every case of the given operations and fails once, listing what differs.</summary>
        private static void Check(Func<JsonElement, string, (string got, string want)> run, params string[] ops)
        {
            var cases = Cases(ops);
            Assert.That(cases, Is.Not.Empty, "no cases for " + string.Join(", ", ops));
            var wrong = new List<string>();
            foreach (var c in cases)
            {
                string op = c[0].GetString()!;
                string got;
                string want;
                try
                {
                    (got, want) = run(c, op);
                }
                catch (Exception ex)
                {
                    (got, want) = (ex.GetType().Name + ": " + ex.Message, c[2].ToString());
                }
                if (got != want)
                    wrong.Add(op + " " + c[1].GetRawText() + ": got " + got + ", Godot " + want);
            }
            Assert.That(wrong, Is.Empty, wrong.Count + " of " + cases.Count + " differ:\n" + string.Join("\n", wrong.Take(40)));
        }

        private static (string, string) Float(double got, JsonElement want) => (Show(got), Show(F(want)));

        [Test]
        public void Rounding_and_snapping_match_the_engine()
        {
            Check((c, op) =>
            {
                var a = c[1];
                switch (op)
                {
                    case "round": return Float(Gd.Round(F(a[0])), c[2]);
                    case "snappedf": return Float(Gd.Snappedf(F(a[0]), F(a[1])), c[2]);
                    case "snappedi": return (Gd.Snappedi(F(a[0]), a[1].GetInt64()).ToString(CultureInfo.InvariantCulture), c[2].GetRawText());
                    default: return (Gd.Int(F(a[0])).ToString(CultureInfo.InvariantCulture), c[2].GetRawText()); // int
                }
            }, "round", "snappedf", "snappedi", "int");
        }

        [Test]
        public void Modulo_and_wrapping_match_the_engine()
        {
            Check((c, op) =>
            {
                var a = c[1];
                switch (op)
                {
                    case "posmod": return (Gd.Posmod(a[0].GetInt64(), a[1].GetInt64()).ToString(CultureInfo.InvariantCulture), c[2].GetRawText());
                    case "fposmod": return Float(Gd.Fposmod(F(a[0]), F(a[1])), c[2]);
                    case "fmod": return Float(Gd.Fmod(F(a[0]), F(a[1])), c[2]);
                    case "wrapf": return Float(Gd.Wrapf(F(a[0]), F(a[1]), F(a[2])), c[2]);
                    default: return (Gd.Wrapi(a[0].GetInt64(), a[1].GetInt64(), a[2].GetInt64()).ToString(CultureInfo.InvariantCulture), c[2].GetRawText()); // wrapi
                }
            }, "posmod", "fposmod", "fmod", "wrapf", "wrapi");
        }

        [Test]
        public void Interpolation_clamping_and_comparison_match_the_engine()
        {
            Check((c, op) =>
            {
                var a = c[1];
                switch (op)
                {
                    case "lerpf": return Float(Gd.Lerpf(F(a[0]), F(a[1]), F(a[2])), c[2]);
                    case "clampf": return Float(Gd.Clampf(F(a[0]), F(a[1]), F(a[2])), c[2]);
                    case "is_equal_approx": return (Gd.IsEqualApprox(F(a[0]), F(a[1])) ? "true" : "false", c[2].GetRawText());
                    default: return (Gd.IsZeroApprox(F(a[0])) ? "true" : "false", c[2].GetRawText()); // is_zero_approx
                }
            }, "lerpf", "clampf", "is_equal_approx", "is_zero_approx");
        }

        [Test]
        public void Str_of_a_float_matches_the_engine()
        {
            Check((c, _) => (Gd.Str(F(c[1][0])), c[2].GetString()!), "str");
        }

        [Test]
        public void Format_of_a_float_matches_the_engine()
        {
            Check((c, _) => (Gd.Format(c[1][0].GetString()!, F(c[1][1])), c[2].GetString()!), "format");
        }

        [Test]
        public void Format_of_ints_strings_and_mixed_arguments_matches_the_engine()
        {
            Check((c, op) =>
            {
                string fmt = c[1][0].GetString()!;
                switch (op)
                {
                    case "format_int": return (Gd.Format(fmt, c[1][1].GetInt64()), c[2].GetString()!);
                    case "format_str": return (Gd.Format(fmt, c[1][1].GetString()), c[2].GetString()!);
                    default: return (Gd.Format(fmt, c[1][1].EnumerateArray().Select(Typed).ToArray()), c[2].GetString()!); // format_multi
                }
            }, "format_int", "format_str", "format_multi");
        }

        [Test]
        public void To_float_and_json_numbers_parse_as_the_engine_does()
        {
            Check((c, _) => Float(Gd.ToFloat(c[1][0].GetString()!), c[2]), "to_float", "json_float");
        }

        [Test]
        public void String_hash_matches_the_engine()
        {
            Check((c, _) => (Gd.Hash(c[1][0].GetString()!).ToString(CultureInfo.InvariantCulture), c[2].GetRawText()), "string_hash", "hash");
        }

        private static string ShowAll(params float[] xs) => string.Join(", ", xs.Select(x => Show(x)));

        private static string ShowWant(JsonElement want) =>
            want.ValueKind == JsonValueKind.Array ? string.Join(", ", want.EnumerateArray().Select(w => Show(F(w)))) : Show(F(want));

        private static GVec2 V2(JsonElement a, int i) => new GVec2(F(a[i]), F(a[i + 1]));

        private static GVec3 V3(JsonElement a, int i) => new GVec3(F(a[i]), F(a[i + 1]), F(a[i + 2]));

        private static string Of(GVec2 v) => ShowAll(v.X, v.Y);

        private static string Of(GVec3 v) => ShowAll(v.X, v.Y, v.Z);

        [Test]
        public void Vector2_matches_the_engine_in_float32()
        {
            string[] ops = { "v2_xy", "v2_length", "v2_length_squared", "v2_normalized", "v2_abs", "v2_orthogonal", "v2_mul_s",
                "v2_div_s", "v2_limit_length", "v2_clamp", "v2_add", "v2_sub", "v2_mul", "v2_dot", "v2_cross", "v2_distance_to",
                "v2_distance_squared_to", "v2_lerp", "v2_move_toward", "v2_min", "v2_max" };
            Check((c, op) =>
            {
                var a = c[1];
                GVec2 p = V2(a, 0);
                string got = op switch
                {
                    "v2_xy" => Of(p),
                    "v2_length" => ShowAll(p.Length()),
                    "v2_length_squared" => ShowAll(p.LengthSquared()),
                    "v2_normalized" => Of(p.Normalized()),
                    "v2_abs" => Of(p.Abs()),
                    "v2_orthogonal" => Of(p.Orthogonal()),
                    "v2_mul_s" => Of(p * F(a[2])),
                    "v2_div_s" => Of(p / F(a[2])),
                    "v2_limit_length" => Of(p.LimitLength(F(a[2]))),
                    "v2_clamp" => Of(p.Clamp(V2(a, 2), V2(a, 4))),
                    "v2_add" => Of(p + V2(a, 2)),
                    "v2_sub" => Of(p - V2(a, 2)),
                    "v2_mul" => Of(p * V2(a, 2)),
                    "v2_dot" => ShowAll(p.Dot(V2(a, 2))),
                    "v2_cross" => ShowAll(p.Cross(V2(a, 2))),
                    "v2_distance_to" => ShowAll(p.DistanceTo(V2(a, 2))),
                    "v2_distance_squared_to" => ShowAll(p.DistanceSquaredTo(V2(a, 2))),
                    "v2_lerp" => Of(p.Lerp(V2(a, 2), F(a[4]))),
                    "v2_min" => Of(p.Min(V2(a, 2))),
                    "v2_max" => Of(p.Max(V2(a, 2))),
                    _ => Of(p.MoveToward(V2(a, 2), F(a[4]))), // v2_move_toward
                };
                return (got, ShowWant(c[2]));
            }, ops);
        }

        [Test]
        public void Vector3_matches_the_engine_in_float32()
        {
            string[] ops = { "v3_xyz", "v3_length", "v3_length_squared", "v3_normalized", "v3_mul_s", "v3_div_s", "v3_add", "v3_sub",
                "v3_dot", "v3_cross", "v3_distance_to", "v3_lerp" };
            Check((c, op) =>
            {
                var a = c[1];
                GVec3 p = V3(a, 0);
                string got = op switch
                {
                    "v3_xyz" => Of(p),
                    "v3_length" => ShowAll(p.Length()),
                    "v3_length_squared" => ShowAll(p.LengthSquared()),
                    "v3_normalized" => Of(p.Normalized()),
                    "v3_mul_s" => Of(p * F(a[3])),
                    "v3_div_s" => Of(p / F(a[3])),
                    "v3_add" => Of(p + V3(a, 3)),
                    "v3_sub" => Of(p - V3(a, 3)),
                    "v3_dot" => ShowAll(p.Dot(V3(a, 3))),
                    "v3_cross" => Of(p.Cross(V3(a, 3))),
                    "v3_distance_to" => ShowAll(p.DistanceTo(V3(a, 3))),
                    _ => Of(p.Lerp(V3(a, 3), F(a[6]))), // v3_lerp
                };
                return (got, ShowWant(c[2]));
            }, ops);
        }

        [Test]
        public void RandomNumberGenerator_draws_what_the_engine_draws()
        {
            Check((c, _) =>
            {
                var rng = new GdRng();
                rng.Seed(c[1][0].GetInt64());
                var got = new List<string>();
                for (int i = 0; i < 4; i++)
                    got.Add(Show(rng.Randf()));
                foreach (var (from, to) in new[] { (20.0, 24.0), (14.0, 20.0), (0.7, 1.0), (-3.5, 3.5) })
                    got.Add(Show(rng.RandfRange(from, to)));
                got.Add(rng.Randi().ToString(CultureInfo.InvariantCulture));
                got.Add(rng.Randi().ToString(CultureInfo.InvariantCulture));
                foreach (var (from, to) in new long[][] { new long[] { 0, 9 }, new long[] { 0, 9 }, new long[] { -5, 5 }, new long[] { 3, 3 },
                    new long[] { 10, 1 }, new long[] { -2147483648, 2147483647 }, new long[] { 0, 1 } }.Select(r => (r[0], r[1])))
                    got.Add(rng.RandiRange(from, to).ToString(CultureInfo.InvariantCulture));
                got.Add(Show(rng.Randf()));
                var want = c[2].EnumerateArray().Select(t => t[0].GetString() == "f" ? Show(F(t[1])) : t[1].GetInt64().ToString(CultureInfo.InvariantCulture));
                return (string.Join(" ", got), string.Join(" ", want));
            }, "rng_seq");
        }

        [Test]
        public void Bad_formats_throw_with_the_engine_message()
        {
            Assert.That(() => Gd.Format("%d", "x"), Throws.TypeOf<FormatException>().With.Message.EqualTo("a number is required"));
            Assert.That(() => Gd.Format("%s %s", "x"), Throws.TypeOf<FormatException>().With.Message.EqualTo("not enough arguments for format string"));
            Assert.That(() => Gd.Format("%s", "x", "y"), Throws.TypeOf<FormatException>().With.Message.EqualTo("not all arguments converted during string formatting"));
            Assert.That(() => Gd.Format("%", 1), Throws.TypeOf<FormatException>().With.Message.EqualTo("incomplete format"));
            Assert.That(() => Gd.Format("%q", 1), Throws.TypeOf<FormatException>().With.Message.EqualTo("unsupported format character"));
        }
    }
}
