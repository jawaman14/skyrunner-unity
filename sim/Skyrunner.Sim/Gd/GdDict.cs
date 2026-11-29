using System.Collections;
using System.Collections.Generic;

namespace Skyrunner.Sim
{
    /// <summary>
    /// Godot's <c>Dictionary</c> for the port's untyped records: insertion-ordered, with the engine's key equality
    /// (<see cref="GdVariant.KeyEquals"/>). Measured (tests/fixtures/gd_semantics.json, "dict_ops"): writing an existing
    /// key keeps its place and its first key (0.0 then -0.0 leaves the key 0.0); an erased key written again goes to
    /// the end; <c>merge</c> walks the other dictionary in its order, appending what is new and, with overwrite,
    /// replacing values in place. Iteration, <see cref="Keys"/> and <see cref="Values"/> follow that order, which is
    /// what saves and the sim's loops depend on.
    /// </summary>
    public sealed class GdDict : IEnumerable<KeyValuePair<object?, object?>>
    {
        private readonly struct Key : System.IEquatable<Key>
        {
            public readonly object? Value;

            public Key(object? value)
            {
                Value = value;
            }

            public bool Equals(Key other) => GdVariant.KeyEquals(Value, other.Value);

            public override bool Equals(object? obj) => obj is Key k && Equals(k);

            public override int GetHashCode() => GdVariant.KeyHash(Value);
        }

        private sealed class Entry
        {
            public readonly object? Key;
            public object? Value;

            public Entry(object? key, object? value)
            {
                Key = key;
                Value = value;
            }
        }

        private readonly Dictionary<Key, LinkedListNode<Entry>> _index = new Dictionary<Key, LinkedListNode<Entry>>();
        private readonly LinkedList<Entry> _order = new LinkedList<Entry>();

        public int Count => _order.Count;

        public bool IsEmpty() => _order.Count == 0;

        /// <summary><c>d[key]</c>. Reading a missing key is an error in GDScript; here it throws.</summary>
        public object? this[object? key]
        {
            get
            {
                if (_index.TryGetValue(new Key(key), out var node))
                    return node.Value.Value;
                throw new KeyNotFoundException("GdDict: no key " + GdVariant.KindOf(key) + " " + key);
            }
            set
            {
                if (_index.TryGetValue(new Key(key), out var node))
                {
                    node.Value.Value = value;
                    return;
                }
                _index[new Key(key)] = _order.AddLast(new Entry(key, value));
            }
        }

        /// <summary><c>d.has(key)</c>.</summary>
        public bool Has(object? key) => _index.ContainsKey(new Key(key));

        /// <summary><c>d.get(key, default)</c>.</summary>
        public object? Get(object? key, object? fallback = null) =>
            _index.TryGetValue(new Key(key), out var node) ? node.Value.Value : fallback;

        /// <summary><c>d.erase(key)</c>: whether it was there.</summary>
        public bool Erase(object? key)
        {
            var k = new Key(key);
            if (!_index.TryGetValue(k, out var node))
                return false;
            _order.Remove(node);
            _index.Remove(k);
            return true;
        }

        /// <summary><c>d.merge(other, overwrite)</c>.</summary>
        public void Merge(GdDict other, bool overwrite = false)
        {
            foreach (var e in other._order)
            {
                if (overwrite || !Has(e.Key))
                    this[e.Key] = e.Value;
            }
        }

        /// <summary><c>d.clear()</c>.</summary>
        public void Clear()
        {
            _index.Clear();
            _order.Clear();
        }

        /// <summary><c>d.keys()</c>, in order.</summary>
        public List<object?> Keys()
        {
            var keys = new List<object?>(_order.Count);
            foreach (var e in _order)
                keys.Add(e.Key);
            return keys;
        }

        /// <summary><c>d.values()</c>, in order.</summary>
        public List<object?> Values()
        {
            var values = new List<object?>(_order.Count);
            foreach (var e in _order)
                values.Add(e.Value);
            return values;
        }

        /// <summary><c>d.duplicate(deep)</c>: deep copies nested arrays and dictionaries too.</summary>
        public GdDict Duplicate(bool deep = false)
        {
            var copy = new GdDict();
            foreach (var e in _order)
                copy[e.Key] = deep ? DeepCopy(e.Value) : e.Value;
            return copy;
        }

        private static object? DeepCopy(object? v)
        {
            switch (v)
            {
                case GdDict d:
                    return d.Duplicate(true);
                case List<object?> a:
                    var list = new List<object?>(a.Count);
                    foreach (var x in a)
                        list.Add(DeepCopy(x));
                    return list;
                default:
                    return v;
            }
        }

        public IEnumerator<KeyValuePair<object?, object?>> GetEnumerator()
        {
            foreach (var e in _order)
                yield return new KeyValuePair<object?, object?>(e.Key, e.Value);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
