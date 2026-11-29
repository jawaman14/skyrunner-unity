using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Skyrunner.Sim
{
    /// <summary>
    /// Godot's <c>JSON.parse_string</c> and <c>JSON.stringify</c>, transliterated from core/io/json.cpp (4.7.2-stable),
    /// which is how the game writes and reads saves and how <c>save_vars.through_json</c> copies data. Values are the
    /// port's untyped ones: null, bool, long, double, string, <c>List&lt;object?&gt;</c> and <see cref="GdDict"/>.
    ///
    /// What matters for parity (tests/fixtures/gd_semantics.json, "json_*"):
    /// <list type="bullet">
    /// <item>Every number parses as a double, through the engine's own strtod (<see cref="Gd.ToFloat(string)"/>), so
    /// "1" is 1.0 and "-0" is -0.0.</item>
    /// <item>A float is written with String::num and max(1, 14 - floor(log10 |x|)) decimals, through printf, so 15
    /// significant digits survive: a round trip rounds (1/3 comes back as 0.333333333333333). The digits are Linux's
    /// (glibc: the exact value, ties to even), like <see cref="Gd.Format"/>. With full_precision it is Grisu2's
    /// shortest digits instead, the same on every platform.</item>
    /// <item>Keys are sorted by default (code point order); only \ " \b \f \n \r \t and \v are escaped.</item>
    /// </list>
    /// </summary>
    public static class GdJson
    {
        private const int MaxRecursionDepth = 1024;

        // ---------------------------------------------------------------- writing

        /// <summary><c>JSON.stringify(data, indent, sort_keys, full_precision)</c>.</summary>
        public static string Stringify(object? data, string indent = "", bool sortKeys = true, bool fullPrecision = false)
        {
            var sb = new StringBuilder();
            Write(sb, data, indent, 0, sortKeys, fullPrecision);
            return sb.ToString();
        }

        private static void AddIndent(StringBuilder sb, string indent, int size)
        {
            for (int i = 0; i < size; i++)
                sb.Append(indent);
        }

        private static bool IsInteger(object v) =>
            v is long || v is int || v is short || v is sbyte || v is byte || v is ushort || v is uint;

        private static void Write(StringBuilder sb, object? v, string indent, int cur, bool sortKeys, bool full)
        {
            if (cur > MaxRecursionDepth)
                throw new InvalidOperationException("JSON structure is too deep. Bailing.");
            string colon = indent.Length == 0 ? ":" : ": ";
            string endStatement = indent.Length == 0 ? "" : "\n";
            switch (v)
            {
                case null:
                    sb.Append("null");
                    return;
                case bool b:
                    sb.Append(b ? "true" : "false");
                    return;
                case double d:
                    sb.Append(FormatFloat(d, full));
                    return;
                case float f:
                    sb.Append(FormatFloat(f, full));
                    return;
                case List<object?> a:
                {
                    if (a.Count == 0)
                    {
                        sb.Append("[]");
                        return;
                    }
                    sb.Append('[').Append(endStatement);
                    bool first = true;
                    foreach (var item in a)
                    {
                        if (first)
                            first = false;
                        else
                            sb.Append(',').Append(endStatement);
                        AddIndent(sb, indent, cur + 1);
                        Write(sb, item, indent, cur + 1, sortKeys, full);
                    }
                    sb.Append(endStatement);
                    AddIndent(sb, indent, cur);
                    sb.Append(']');
                    return;
                }
                case GdDict dict:
                {
                    if (dict.IsEmpty())
                    {
                        sb.Append("{}");
                        return;
                    }
                    sb.Append('{').Append(endStatement);
                    List<object?> keys = dict.Keys();
                    if (sortKeys)
                        GdSort.Sort(keys, StringLikeVariantOrder);
                    bool firstKey = true;
                    foreach (var key in keys)
                    {
                        if (firstKey)
                            firstKey = false;
                        else
                            sb.Append(',').Append(endStatement);
                        AddIndent(sb, indent, cur + 1);
                        Write(sb, Gd.Str(key), indent, cur + 1, sortKeys, full);
                        sb.Append(colon);
                        Write(sb, dict[key], indent, cur + 1, sortKeys, full);
                    }
                    sb.Append(endStatement);
                    AddIndent(sb, indent, cur);
                    sb.Append('}');
                    return;
                }
                default:
                    if (IsInteger(v))
                    {
                        sb.Append(Convert.ToInt64(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                        return;
                    }
                    // strings, and anything else as its str() text
                    sb.Append('"').Append(Escape(Gd.Str(v))).Append('"');
                    return;
            }
        }

        // StringLikeVariantOrder: strings by code point, anything else by Variant's operator<.
        private static bool StringLikeVariantOrder(object? a, object? b)
        {
            if (a is string sa && b is string sb)
                return GdVariant.StringLess(sa, sb);
            return GdVariant.TypeThenLess(a, b);
        }

        /// <summary><c>String.json_escape()</c>: \ first, then \b \f \n \r \t \v and ". Nothing else, not even the other
        /// control characters.</summary>
        public static string Escape(string s) =>
            s.Replace("\\", "\\\\").Replace("\b", "\\b").Replace("\f", "\\f").Replace("\n", "\\n").Replace("\r", "\\r")
                .Replace("\t", "\\t").Replace("\v", "\\v").Replace("\"", "\\\"");

        /// <summary>A float as <c>JSON.stringify</c> writes it.</summary>
        public static string FormatFloat(double num, bool fullPrecision)
        {
            // JSON has no NaN or infinity: the engine writes these instead (and warns about NaN)
            if (double.IsNaN(num))
                return "null";
            if (double.IsPositiveInfinity(num))
                return "1e99999";
            if (double.IsNegativeInfinity(num))
                return "-1e99999";
            if (num == 0.0)
                return "0.0";
            if (fullPrecision)
            {
                string sci = Grisu2.ToChars(num);
                return sci.IndexOf('.') >= 0 || sci.IndexOf('e') >= 0 ? sci : sci + ".0";
            }
            double magnitude = Math.Log10(Math.Abs(num));
            int precision = Math.Max(1, 14 - (int)Math.Floor(magnitude));
            return Num(num, precision);
        }

        private const int MaxDecimals = 32;

        /// <summary>
        /// <c>String::num(x, decimals)</c>: printf("%.Nlf"), Linux's digits, then trailing zeros dropped down to one
        /// after the point. A negative count asks for the engine's default (14, less one per power of ten above 10); at
        /// most 32; and if that still leaves it negative, printf's own default of 6.
        /// </summary>
        internal static string Num(double x, int decimals)
        {
            if (double.IsNaN(x))
                return "nan";
            if (double.IsInfinity(x))
                return x > 0 ? "inf" : "-inf";
            if (decimals < 0)
            {
                decimals = 14;
                double abs = Math.Abs(x);
                if (abs > 10)
                    decimals -= (int)Math.Floor(Math.Log10(abs));
            }
            if (decimals > MaxDecimals)
                decimals = MaxDecimals;
            if (decimals < 0)
                decimals = 6;
            bool negative = x < 0 || (x == 0 && double.IsNegativeInfinity(1 / x));
            string s = Gd.Fixed(Math.Abs(x), decimals);
            int dot = s.IndexOf('.');
            if (dot >= 0)
            {
                int end = s.Length;
                while (end > dot + 2 && s[end - 1] == '0')
                    end--;
                s = s.Substring(0, end);
            }
            return negative ? "-" + s : s;
        }

        // ---------------------------------------------------------------- reading

        /// <summary><c>JSON.parse_string(text)</c>: the value, or null when the text isn't valid (as the engine).</summary>
        public static object? Parse(string text)
        {
            return TryParse(text, out object? value, out _) ? value : null;
        }

        /// <summary><c>JSON.parse(text)</c>: false with the engine's error message when the text isn't valid.</summary>
        public static bool TryParse(string text, out object? value, out string error)
        {
            var p = new Parser(text);
            value = null;
            error = "";
            if (!p.GetToken(out Token token))
            {
                error = p.Error;
                return false;
            }
            if (!p.ParseValue(out value, token, 0))
            {
                value = null;
                error = p.Error;
                return false;
            }
            if (p.Index < text.Length)
            {
                if (!p.GetToken(out token) || token.Type != TokenType.Eof)
                {
                    value = null;
                    error = "Expected 'EOF'";
                    return false;
                }
            }
            return true;
        }

        private enum TokenType
        {
            CurlyOpen,
            CurlyClose,
            BracketOpen,
            BracketClose,
            Identifier,
            String,
            Number,
            Colon,
            Comma,
            Eof,
        }

        private struct Token
        {
            public TokenType Type;
            public object? Value;
        }

        private static readonly string[] TokenNames = { "'{'", "'}'", "'['", "']'", "identifier", "string", "number", "':'", "','", "EOF" };

        private sealed class Parser
        {
            private readonly string _s;
            public int Index;
            public string Error = "";

            public Parser(string s)
            {
                _s = s;
            }

            // The engine's strings end in a NUL, which it reads as the end.
            private char At(int i) => i < _s.Length ? _s[i] : '\0';

            private static bool IsHex(char c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

            private static int HexValue(char c) => c <= '9' ? c - '0' : c >= 'a' ? c - 'a' + 10 : c - 'A' + 10;

            private static bool IsAsciiAlpha(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

            private bool Fail(string message)
            {
                Error = message;
                return false;
            }

            private bool ReadHex4(int from, out int value)
            {
                value = 0;
                for (int j = 0; j < 4; j++)
                {
                    char c = At(from + j);
                    if (c == '\0')
                        return Fail("Unterminated string");
                    if (!IsHex(c))
                        return Fail("Malformed hex constant in string");
                    value = (value << 4) | HexValue(c);
                }
                return true;
            }

            public bool GetToken(out Token token)
            {
                token = default;
                int len = _s.Length;
                while (len > 0)
                {
                    char ch = At(Index);
                    switch (ch)
                    {
                        case '\n':
                            Index++;
                            break;
                        case '\0':
                            token.Type = TokenType.Eof;
                            return true;
                        case '{':
                            token.Type = TokenType.CurlyOpen;
                            Index++;
                            return true;
                        case '}':
                            token.Type = TokenType.CurlyClose;
                            Index++;
                            return true;
                        case '[':
                            token.Type = TokenType.BracketOpen;
                            Index++;
                            return true;
                        case ']':
                            token.Type = TokenType.BracketClose;
                            Index++;
                            return true;
                        case ':':
                            token.Type = TokenType.Colon;
                            Index++;
                            return true;
                        case ',':
                            token.Type = TokenType.Comma;
                            Index++;
                            return true;
                        case '"':
                        {
                            Index++;
                            var str = new StringBuilder();
                            while (true)
                            {
                                char c = At(Index);
                                if (c == '\0')
                                    return Fail("Unterminated string");
                                if (c == '"')
                                {
                                    Index++;
                                    break;
                                }
                                if (c == '\\')
                                {
                                    Index++;
                                    char next = At(Index);
                                    if (next == '\0')
                                        return Fail("Unterminated string");
                                    int res;
                                    switch (next)
                                    {
                                        case 'b': res = 8; break;
                                        case 't': res = 9; break;
                                        case 'n': res = 10; break;
                                        case 'f': res = 12; break;
                                        case 'r': res = 13; break;
                                        case 'u':
                                        {
                                            if (!ReadHex4(Index + 1, out res))
                                                return false;
                                            Index += 4;
                                            if ((res & 0xfffffc00) == 0xd800)
                                            {
                                                if (At(Index + 1) != '\\' || At(Index + 2) != 'u')
                                                    return Fail("Invalid UTF-16 sequence in string, unpaired lead surrogate");
                                                Index += 2;
                                                if (!ReadHex4(Index + 1, out int trail))
                                                    return false;
                                                if ((trail & 0xfffffc00) != 0xdc00)
                                                    return Fail("Invalid UTF-16 sequence in string, unpaired lead surrogate");
                                                res = (res << 10) + trail - ((0xd800 << 10) + 0xdc00 - 0x10000);
                                                Index += 4;
                                            }
                                            else if ((res & 0xfffffc00) == 0xdc00)
                                            {
                                                return Fail("Invalid UTF-16 sequence in string, unpaired trail surrogate");
                                            }
                                            break;
                                        }
                                        case '"':
                                        case '\\':
                                        case '/':
                                            res = next;
                                            break;
                                        default:
                                            return Fail("Invalid escape sequence");
                                    }
                                    str.Append(char.ConvertFromUtf32(res));
                                }
                                else
                                {
                                    str.Append(c);
                                }
                                Index++;
                            }
                            token.Type = TokenType.String;
                            token.Value = str.ToString();
                            return true;
                        }
                        default:
                            if (ch <= 32)
                            {
                                Index++;
                                break;
                            }
                            if (ch == '-' || (ch >= '0' && ch <= '9'))
                            {
                                double number = Gd.ToFloat(_s, Index, out int end);
                                Index = end;
                                token.Type = TokenType.Number;
                                token.Value = number;
                                return true;
                            }
                            if (IsAsciiAlpha(ch))
                            {
                                var id = new StringBuilder();
                                while (IsAsciiAlpha(At(Index)))
                                {
                                    id.Append(At(Index));
                                    Index++;
                                }
                                token.Type = TokenType.Identifier;
                                token.Value = id.ToString();
                                return true;
                            }
                            return Fail("Unexpected character");
                    }
                }
                return Fail("Unknown error getting token");
            }

            public bool ParseValue(out object? value, Token token, int depth)
            {
                value = null;
                if (depth > MaxRecursionDepth)
                    return Fail("JSON structure is too deep");
                switch (token.Type)
                {
                    case TokenType.CurlyOpen:
                    {
                        var d = new GdDict();
                        if (!ParseObject(d, depth + 1))
                            return false;
                        value = d;
                        return true;
                    }
                    case TokenType.BracketOpen:
                    {
                        var a = new List<object?>();
                        if (!ParseArray(a, depth + 1))
                            return false;
                        value = a;
                        return true;
                    }
                    case TokenType.Identifier:
                    {
                        string id = (string)token.Value!;
                        if (id == "true")
                            value = true;
                        else if (id == "false")
                            value = false;
                        else if (id == "null")
                            value = null;
                        else
                            return Fail("Expected 'true', 'false', or 'null', got '" + id + "'");
                        return true;
                    }
                    case TokenType.Number:
                    case TokenType.String:
                        value = token.Value;
                        return true;
                    default:
                        return Fail("Expected value, got '" + TokenNames[(int)token.Type] + "'");
                }
            }

            private bool ParseArray(List<object?> array, int depth)
            {
                bool needComma = false;
                while (Index < _s.Length)
                {
                    if (!GetToken(out Token token))
                        return false;
                    if (token.Type == TokenType.BracketClose)
                        return true;
                    if (needComma)
                    {
                        if (token.Type != TokenType.Comma)
                            return Fail("Expected ','");
                        needComma = false;
                        continue;
                    }
                    if (!ParseValue(out object? v, token, depth))
                        return false;
                    array.Add(v);
                    needComma = true;
                }
                return Fail("Expected ']'");
            }

            private bool ParseObject(GdDict obj, int depth)
            {
                bool atKey = true;
                string key = "";
                bool needComma = false;
                while (Index < _s.Length)
                {
                    if (atKey)
                    {
                        if (!GetToken(out Token token))
                            return false;
                        if (token.Type == TokenType.CurlyClose)
                            return true;
                        if (needComma)
                        {
                            if (token.Type != TokenType.Comma)
                                return Fail("Expected '}' or ','");
                            needComma = false;
                            continue;
                        }
                        if (token.Type != TokenType.String)
                            return Fail("Expected key");
                        key = (string)token.Value!;
                        if (!GetToken(out token))
                            return false;
                        if (token.Type != TokenType.Colon)
                            return Fail("Expected ':'");
                        atKey = false;
                    }
                    else
                    {
                        if (!GetToken(out Token token))
                            return false;
                        if (!ParseValue(out object? v, token, depth))
                            return false;
                        obj[key] = v;
                        needComma = true;
                        atKey = true;
                    }
                }
                return Fail("Expected '}'");
            }
        }
    }
}
