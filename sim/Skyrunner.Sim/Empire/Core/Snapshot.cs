using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Turns the game's state classes into JSON-shaped values and back: public fields only, in name order, so a save is
    /// stable. Handles strings, numbers, bools, enums, arrays, lists, string-keyed dictionaries, value tuples and nested
    /// state classes. Saves are written with <see cref="GdJson"/>, whose numbers all come back as doubles.
    /// </summary>
    public static class Snapshot
    {
        private static FieldInfo[] Fields(Type t)
        {
            var f = t.GetFields(BindingFlags.Public | BindingFlags.Instance);
            Array.Sort(f, (a, b) => string.CompareOrdinal(a.Name, b.Name));
            return f;
        }

        public static object? ToVar(object? v)
        {
            switch (v)
            {
                case null: return null;
                case string s: return s;
                case bool b: return b;
                case int i: return (long)i;
                case long l: return l;
                case double d: return Bits(d);
                case Enum e: return Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture);
            }
            Type t = v.GetType();
            if (v is IDictionary dict)
            {
                var d = new GdDict();
                var keys = new List<string>();
                foreach (object k in dict.Keys)
                    keys.Add((string)k);
                keys.Sort(string.CompareOrdinal);
                foreach (string k in keys)
                    d[k] = ToVar(dict[k]);
                return d;
            }
            if (v is IEnumerable list && !(v is string))
            {
                var l = new List<object?>();
                foreach (object? o in list)
                    l.Add(ToVar(o));
                return l;
            }
            var obj = new GdDict();
            foreach (FieldInfo f in Fields(t))
                obj[f.Name] = ToVar(f.GetValue(v));
            return obj;
        }

        public static object? FromVar(Type t, object? v)
        {
            if (v == null)
                return t.IsValueType ? Activator.CreateInstance(t) : null;
            if (t == typeof(string))
                return (string)v;
            if (t == typeof(bool))
                return (bool)v;
            if (t == typeof(int))
                return (int)Num(v);
            if (t == typeof(long))
                return (long)Num(v);
            if (t == typeof(double))
                return v is string s ? Unbits(s) : Num(v);
            if (t.IsEnum)
                return Enum.ToObject(t, (long)Num(v));
            if (t.IsArray)
            {
                var src = (List<object?>)v;
                Type et = t.GetElementType()!;
                Array a = Array.CreateInstance(et, src.Count);
                for (int i = 0; i < src.Count; i++)
                    a.SetValue(FromVar(et, src[i]), i);
                return a;
            }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
            {
                var src = (List<object?>)v;
                Type et = t.GetGenericArguments()[0];
                var l = (IList)Activator.CreateInstance(t)!;
                foreach (object? o in src)
                    l.Add(FromVar(et, o));
                return l;
            }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                var src = (GdDict)v;
                Type vt = t.GetGenericArguments()[1];
                var d = (IDictionary)Activator.CreateInstance(t, StringComparer.Ordinal)!;
                foreach (var kv in src)
                    d[(string)kv.Key!] = FromVar(vt, kv.Value);
                return d;
            }
            var obj = Activator.CreateInstance(t)!;
            var dict = (GdDict)v;
            foreach (FieldInfo f in Fields(t))
            {
                if (!dict.Has(f.Name) || f.IsInitOnly)
                    continue;
                f.SetValue(obj, FromVar(f.FieldType, dict[f.Name]));
            }
            return obj;
        }

        public static T From<T>(object? v) => (T)FromVar(typeof(T), v)!;

        /// <summary>
        /// A double as its exact bits, written as a string: JSON numbers go through the engine's parser, which does not
        /// round-trip every last bit, and a save must restore the state exactly.
        /// </summary>
        public static string Bits(double d) => "f" + BitConverter.DoubleToInt64Bits(d).ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static double Unbits(string s) =>
            BitConverter.Int64BitsToDouble(long.Parse(s.Substring(1), System.Globalization.CultureInfo.InvariantCulture));

        public static double Dbl(object? v) => v is string s ? Unbits(s) : Num(v!);

        private static double Num(object v) => v is long l ? l : v is int i ? i : (double)v;
    }
}
