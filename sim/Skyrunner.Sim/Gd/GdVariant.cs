using System;
using System.Collections.Generic;

namespace Skyrunner.Sim
{
    /// <summary>
    /// How a GDScript <c>Variant</c> compares, for the port's untyped values: null, bool, the integer types (all an int),
    /// double and float (a float), string, <see cref="GVec2"/>, <see cref="GVec2i"/>, <see cref="GVec3"/>,
    /// <c>List&lt;object?&gt;</c> (an Array) and <see cref="GdDict"/> (a Dictionary). Measured against the engine in
    /// tests/fixtures/gd_semantics.json ("sort", "dict_ops"). There are no StringNames: the sim holds none (the Godot
    /// repo's tests/test_gd_semantics.gd checks), and their &lt; compares interned pointers, which nothing could match.
    /// </summary>
    public static class GdVariant
    {
        /// <summary>The engine's Variant::Type order, which Variant::operator&lt; sorts mixed types by.</summary>
        public enum Kind
        {
            Nil = 0,
            Bool = 1,
            Int = 2,
            Float = 3,
            String = 4,
            Vector2 = 5,
            Vector2i = 6,
            Vector3 = 9,
            Dictionary = 27,
            Array = 28,
        }

        public static Kind KindOf(object? v)
        {
            switch (v)
            {
                case null: return Kind.Nil;
                case bool _: return Kind.Bool;
                case long _:
                case int _:
                case short _:
                case sbyte _:
                case byte _:
                case ushort _:
                case uint _:
                    return Kind.Int;
                case double _:
                case float _:
                    return Kind.Float;
                case string _: return Kind.String;
                case GVec2 _: return Kind.Vector2;
                case GVec2i _: return Kind.Vector2i;
                case GVec3 _: return Kind.Vector3;
                case GdDict _: return Kind.Dictionary;
                case List<object?> _: return Kind.Array;
                default: throw new NotSupportedException("GdVariant: no Godot type for " + v.GetType().Name);
            }
        }

        private static long AsLong(object v) => v is long l ? l : Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture);

        private static double AsDouble(object v) => v is double d ? d : v is float f ? f : AsLong(v);

        /// <summary>
        /// Strings in code point order, as Godot's String (UTF-32) compares: a surrogate pair sorts above U+E000..U+FFFF,
        /// where plain UTF-16 order would put it below.
        /// </summary>
        public static bool StringLess(string a, string b)
        {
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
            {
                char x = a[i];
                char y = b[i];
                if (x != y)
                    return Fix(x) < Fix(y);
            }
            return a.Length < b.Length;
        }

        // Moves the surrogates above the rest of the BMP, which turns UTF-16 order into code point order.
        private static int Fix(char c) => c >= 0xE000 ? c - 0x800 : c >= 0xD800 ? c + 0x2000 : c;

        /// <summary>
        /// <c>a &lt; b</c> as Variant::evaluate(OP_LESS) answers it, which is what <c>Array.sort()</c> sorts by: numbers
        /// with each other (an int compared with a float as a double), strings by code point, bools, vectors by x then
        /// y. Any other pair is not a valid comparison, which the engine's sort treats as false.
        /// </summary>
        public static bool Less(object? a, object? b)
        {
            Kind ka = KindOf(a);
            Kind kb = KindOf(b);
            if ((ka == Kind.Int || ka == Kind.Float) && (kb == Kind.Int || kb == Kind.Float))
            {
                if (ka == Kind.Int && kb == Kind.Int)
                    return AsLong(a!) < AsLong(b!);
                return AsDouble(a!) < AsDouble(b!);
            }
            if (ka != kb)
                return false;
            switch (ka)
            {
                case Kind.Bool: return !(bool)a! && (bool)b!;
                case Kind.String: return StringLess((string)a!, (string)b!);
                case Kind.Vector2:
                {
                    var u = (GVec2)a!;
                    var v = (GVec2)b!;
                    return u.X == v.X ? u.Y < v.Y : u.X < v.X;
                }
                case Kind.Vector2i:
                {
                    var u = (GVec2i)a!;
                    var v = (GVec2i)b!;
                    return u.X == v.X ? u.Y < v.Y : u.X < v.X;
                }
                default: return false;
            }
        }

        /// <summary>
        /// Variant::operator&lt;: mixed types order by their type, the same type by <see cref="Less"/>. What
        /// <c>JSON.stringify</c>'s sorted keys use (with strings by code point).
        /// </summary>
        public static bool TypeThenLess(object? a, object? b)
        {
            Kind ka = KindOf(a);
            Kind kb = KindOf(b);
            if (ka != kb)
                return ka < kb;
            return Less(a, b);
        }

        private static bool SameFloat(double a, double b) => a == b || (double.IsNaN(a) && double.IsNaN(b));

        /// <summary>
        /// Whether two Dictionary keys are the same key: Variant::hash_compare. Types must match (1 and 1.0 are two
        /// keys, as are 1 and true), but a float equals a float when == says so or both are NaN, so 0.0 and -0.0 are
        /// one key and every NaN another.
        /// </summary>
        public static bool KeyEquals(object? a, object? b)
        {
            Kind ka = KindOf(a);
            if (ka != KindOf(b))
                return false;
            switch (ka)
            {
                case Kind.Nil: return true;
                case Kind.Bool: return (bool)a! == (bool)b!;
                case Kind.Int: return AsLong(a!) == AsLong(b!);
                case Kind.Float: return SameFloat(AsDouble(a!), AsDouble(b!));
                case Kind.String: return string.Equals((string)a!, (string)b!, StringComparison.Ordinal);
                case Kind.Vector2:
                {
                    var u = (GVec2)a!;
                    var v = (GVec2)b!;
                    return SameFloat(u.X, v.X) && SameFloat(u.Y, v.Y);
                }
                case Kind.Vector2i: return (GVec2i)a! == (GVec2i)b!;
                case Kind.Vector3:
                {
                    var u = (GVec3)a!;
                    var v = (GVec3)b!;
                    return SameFloat(u.X, v.X) && SameFloat(u.Y, v.Y) && SameFloat(u.Z, v.Z);
                }
                default: throw new NotSupportedException("GdVariant: an Array or Dictionary as a Dictionary key is not ported");
            }
        }

        private static int FloatHash(double d)
        {
            if (double.IsNaN(d))
                return 0x7ff80000;
            if (d == 0)
                d = 0; // -0.0 and 0.0 are one key
            long bits = BitConverter.DoubleToInt64Bits(d);
            return unchecked((int)bits ^ (int)(bits >> 32));
        }

        /// <summary>A hash that agrees with <see cref="KeyEquals"/>. Only for .NET's own tables, never for game logic.</summary>
        public static int KeyHash(object? v)
        {
            switch (KindOf(v))
            {
                case Kind.Nil: return 0;
                case Kind.Bool: return (bool)v! ? 1 : 2;
                case Kind.Int:
                {
                    long l = AsLong(v!);
                    return unchecked((int)l ^ (int)(l >> 32)) * 3;
                }
                case Kind.Float: return FloatHash(AsDouble(v!)) * 5;
                case Kind.String: return unchecked((int)Gd.Hash((string)v!));
                case Kind.Vector2:
                {
                    var u = (GVec2)v!;
                    return unchecked(FloatHash(u.X) * 31 + FloatHash(u.Y));
                }
                case Kind.Vector2i:
                {
                    var u = (GVec2i)v!;
                    return unchecked(u.X * 31 + u.Y) * 7;
                }
                case Kind.Vector3:
                {
                    var u = (GVec3)v!;
                    return unchecked((FloatHash(u.X) * 31 + FloatHash(u.Y)) * 31 + FloatHash(u.Z));
                }
                default: throw new NotSupportedException("GdVariant: an Array or Dictionary as a Dictionary key is not ported");
            }
        }
    }
}
