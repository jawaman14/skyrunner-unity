using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NUnit.Framework;

namespace Skyrunner.Sim.Tests
{
    /// <summary>
    /// The second batch of the engine's answers (the Unity version's ROADMAP, A1 and A2): sort tie orders, Dictionary
    /// order and key equality, Rect2, Vector2i and JSON, against tests/fixtures/gd_semantics.json.
    /// </summary>
    public partial class GdSemanticsTests
    {
        /// <summary>
        /// A typed value from the table: ["f", bits], ["i", n], ["s", text], ["sn", text], ["b", flag], ["n"], ["v2", [x, y]],
        /// ["v2i", [x, y]], ["a", [items]] or ["d", [[key, value], ...]]. The port has no StringName (the sim holds none),
        /// so a StringName reads as its text, which is also the key Godot treats it as.
        /// </summary>
        private static object? Value(JsonElement t)
        {
            switch (t[0].GetString())
            {
                case "n": return null;
                case "f": return F(t[1]);
                case "i": return t[1].GetInt64();
                case "s":
                case "sn":
                    return t[1].GetString();
                case "b": return t[1].GetBoolean();
                case "v2": return new GVec2(F(t[1][0]), F(t[1][1]));
                case "v2i": return new GVec2i(t[1][0].GetInt64(), t[1][1].GetInt64());
                case "a": return t[1].EnumerateArray().Select(Value).ToList();
                case "d":
                {
                    var d = new GdDict();
                    foreach (var pair in t[1].EnumerateArray())
                        d[Value(pair[0])] = Value(pair[1]);
                    return d;
                }
                default: throw new InvalidDataException("unknown typed value " + t.GetRawText());
            }
        }

        private static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\')
                    sb.Append('\\').Append(c);
                else if (c < 0x20)
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else
                    sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        /// <summary>A value as an exact text with its types: two values print the same only when Godot would see them as identical.</summary>
        private static string Enc(object? v)
        {
            switch (v)
            {
                case null: return "null";
                case bool b: return b ? "true" : "false";
                case long l: return "i" + l.ToString(CultureInfo.InvariantCulture);
                case double d: return "f" + Bits(d);
                case string s: return Quote(s);
                case GVec2 u: return "v2(" + Bits(u.X) + "," + Bits(u.Y) + ")";
                case GVec2i u: return "v2i(" + u.X.ToString(CultureInfo.InvariantCulture) + "," + u.Y.ToString(CultureInfo.InvariantCulture) + ")";
                case List<object?> a: return "[" + string.Join(",", a.Select(Enc)) + "]";
                case GdDict d: return "{" + string.Join(",", d.Select(e => Enc(e.Key) + "=" + Enc(e.Value))) + "}";
                default: throw new InvalidDataException("no encoding for " + v.GetType().Name);
            }
        }

        private static string Longs(IEnumerable<long> xs) => string.Join(",", xs.Select(x => x.ToString(CultureInfo.InvariantCulture)));

        [Test]
        public void Sort_custom_breaks_ties_as_the_engine_does()
        {
            Check((c, _) =>
            {
                string dir = c[1][0].GetString()!;
                long m = c[1][1].GetInt64();
                var a = c[1][2].EnumerateArray().Select(x => x.GetInt64()).ToList();
                if (dir == "lt")
                    GdSort.Sort(a, (x, y) => x % m < y % m);
                else
                    GdSort.Sort(a, (x, y) => x % m > y % m);
                return (Longs(a), Longs(c[2].EnumerateArray().Select(x => x.GetInt64())));
            }, "sort_custom");
        }

        [Test]
        public void Sort_orders_values_as_the_engine_does()
        {
            Check((c, _) =>
            {
                var a = c[1][0].EnumerateArray().Select(Value).ToList();
                GdSort.Sort(a);
                return (Enc(a), Enc(c[2].EnumerateArray().Select(Value).ToList()));
            }, "sort");
        }

        [Test]
        public void Dictionary_keeps_the_engine_order_and_key_equality()
        {
            Check((c, _) =>
            {
                var d = new GdDict();
                foreach (var step in c[1][0].EnumerateArray())
                {
                    object? key = Value(step[1]);
                    object? val = Value(step[2]);
                    switch (step[0].GetString())
                    {
                        case "set":
                            d[key] = val;
                            break;
                        case "erase":
                            d.Erase(key);
                            break;
                        case "merge":
                            d.Merge((GdDict)key!, (bool)val!);
                            break;
                        case "clear":
                            d.Clear();
                            break;
                        default:
                            throw new InvalidDataException("unknown step " + step.GetRawText());
                    }
                }
                return (Enc(d), Enc(Value(c[2])));
            }, "dict_ops");
        }

        private static GRect2 R(JsonElement a, int i) => new GRect2(F(a[i]), F(a[i + 1]), F(a[i + 2]), F(a[i + 3]));

        private static string Of(GRect2 r) => ShowAll(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);

        private static string Flag(bool b) => b ? "true" : "false";

        [Test]
        public void Rect2_and_Vector2i_match_the_engine()
        {
            string[] ops = { "rect2_xywh", "rect2_end", "rect2_center", "rect2_area", "rect2_has_area", "rect2_abs", "rect2_grow",
                "rect2_has_point", "rect2_intersects", "rect2_encloses", "rect2_merge", "rect2_intersection", "rect2_expand", "v2i_xy" };
            Check((c, op) =>
            {
                var a = c[1];
                if (op == "v2i_xy")
                {
                    var w = new GVec2i(a[0].GetInt64(), a[1].GetInt64());
                    return (Longs(new long[] { w.X, w.Y }), Longs(c[2].EnumerateArray().Select(x => x.GetInt64())));
                }
                GRect2 r = R(a, 0);
                string got = op switch
                {
                    "rect2_xywh" => Of(r),
                    "rect2_end" => Of(r.End),
                    "rect2_center" => Of(r.GetCenter()),
                    "rect2_area" => ShowAll(r.GetArea()),
                    "rect2_has_area" => Flag(r.HasArea()),
                    "rect2_abs" => Of(r.Abs()),
                    "rect2_grow" => Of(r.Grow(F(a[4]))),
                    "rect2_has_point" => Flag(r.HasPoint(V2(a, 4))),
                    "rect2_intersects" => Flag(r.Intersects(R(a, 4), a[8].GetBoolean())),
                    "rect2_encloses" => Flag(r.Encloses(R(a, 4))),
                    "rect2_merge" => Of(r.Merge(R(a, 4))),
                    "rect2_intersection" => Of(r.Intersection(R(a, 4))),
                    _ => Of(r.Expand(V2(a, 4))), // rect2_expand
                };
                string want = c[2].ValueKind == JsonValueKind.True || c[2].ValueKind == JsonValueKind.False ? c[2].GetRawText() : ShowWant(c[2]);
                return (got, want);
            }, ops);
        }

        [Test]
        public void Json_parses_as_the_engine_does()
        {
            Check((c, _) => (Enc(GdJson.Parse(c[1][0].GetString()!)), Enc(Value(c[2]))), "json_parse");
        }

        [Test]
        public void Json_stringify_writes_what_the_engine_writes()
        {
            Check((c, _) => (GdJson.Stringify(Value(c[1][0]), c[1][1].GetString()!, c[1][2].GetBoolean()), c[2].GetString()!), "json_stringify");
        }

        [Test]
        public void Json_floats_print_and_round_trip_as_the_engine_does()
        {
            Check((c, op) =>
            {
                string text = GdJson.Stringify(Value(c[1][0]), "", true, c[1][1].GetBoolean());
                if (op == "json_stringify_f")
                    return (text, c[2].GetString()!);
                return (Enc(GdJson.Parse(text)), Enc(Value(c[2]))); // json_roundtrip
            }, "json_stringify_f", "json_roundtrip");
        }

        /// <summary>Every operation in the table is checked by one of these tests: a new kind of case can't be skipped.</summary>
        private static readonly string[] PortedOps =
        {
            "round", "snappedf", "snappedi", "int", "posmod", "fposmod", "fmod", "wrapf", "wrapi", "lerpf", "clampf",
            "is_equal_approx", "is_zero_approx", "str", "format", "format_int", "format_str", "format_multi", "to_float",
            "json_float", "string_hash", "hash",
            "v2_xy", "v2_length", "v2_length_squared", "v2_normalized", "v2_abs", "v2_orthogonal", "v2_mul_s", "v2_div_s",
            "v2_limit_length", "v2_clamp", "v2_add", "v2_sub", "v2_mul", "v2_dot", "v2_cross", "v2_distance_to",
            "v2_distance_squared_to", "v2_lerp", "v2_move_toward", "v2_min", "v2_max",
            "v3_xyz", "v3_length", "v3_length_squared", "v3_normalized", "v3_mul_s", "v3_div_s", "v3_add", "v3_sub", "v3_dot",
            "v3_cross", "v3_distance_to", "v3_lerp",
            "rng_seq", "sort_custom", "sort", "dict_ops",
            "rect2_xywh", "rect2_end", "rect2_center", "rect2_area", "rect2_has_area", "rect2_abs", "rect2_grow", "rect2_has_point",
            "rect2_intersects", "rect2_encloses", "rect2_merge", "rect2_intersection", "rect2_expand", "v2i_xy",
            "json_parse", "json_stringify", "json_stringify_f", "json_roundtrip",
            "py_sorted_by", "py_min_by", "py_max_by", "py_sum_by", "py_idiv", "py_imod", "py_wrap180", "py_clamp", "py_degrees",
            "py_radians", "py_round_n", "py_round_int", "py_f", "py_money", "py_f0", "pymath_repr", "py_float_repr",
            "pymath_parse", "pymath_hypot", "pymath_hypot3", "pymath_log1p", "pymath_frexp", "py_truthy", "py_json",
            "py_keep_last", "bignat", "bignat_pair",
        };

        [Test]
        public void Every_operation_in_the_table_is_checked()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Repo.Fixture("gd_semantics.json")));
            var inTable = doc.RootElement.GetProperty("cases").EnumerateArray().Select(c => c[0].GetString()!).Distinct().ToList();
            var unchecked_ = inTable.Except(PortedOps).ToList();
            Assert.That(unchecked_, Is.Empty, "operations in gd_semantics.json no test checks: " + string.Join(", ", unchecked_));
        }
    }
}
