using System;
using System.Collections.Generic;

namespace Skyrunner.Sim
{
    /// <summary>
    /// Godot's <c>SortArray</c> (core/templates/sort_array.h), transliterated: the introsort behind
    /// <c>Array.sort_custom</c>, <c>Array.sort()</c> and the engine's list sorts. It is not stable, and which of two
    /// tied elements ends first is the algorithm's own: many of the sim's comparators tie on one key (a.skill &gt;
    /// b.skill), so the port must sort with this, never List.Sort or LINQ. Proved on tie-heavy inputs from 0 to 257
    /// elements (tests/fixtures/gd_semantics.json, "sort_custom", "sort").
    ///
    /// A comparator that isn't a strict weak order makes the engine print "bad comparison function" and stop the scan
    /// that ran off the end; the port stops it in the same place, silently, so a bad comparator gives the same result.
    /// </summary>
    public static class GdSort
    {
        private const int IntrosortThreshold = 16;

        /// <summary><c>array.sort_custom(less)</c>: sorts in place by <paramref name="less"/>.</summary>
        public static void Sort<T>(IList<T> a, Func<T, T, bool> less)
        {
            int n = a.Count;
            if (n != 0)
            {
                var s = new Sorter<T>(a, less);
                s.Introsort(0, n, Bitlog(n) * 2);
                s.FinalInsertionSort(0, n);
            }
        }

        /// <summary><c>array.sort()</c>: by Variant's &lt; (<see cref="GdVariant.Less"/>).</summary>
        public static void Sort(List<object?> a) => Sort(a, GdVariant.Less);

        private static int Bitlog(int n)
        {
            int k = 0;
            for (; n != 1; n >>= 1)
                k++;
            return k;
        }

        private sealed class Sorter<T>
        {
            private readonly IList<T> _a;
            private readonly Func<T, T, bool> _less;

            public Sorter(IList<T> a, Func<T, T, bool> less)
            {
                _a = a;
                _less = less;
            }

            private T MedianOf3(T a, T b, T c)
            {
                if (_less(a, b))
                {
                    if (_less(b, c))
                        return b;
                    if (_less(a, c))
                        return c;
                    return a;
                }
                if (_less(a, c))
                    return a;
                if (_less(b, c))
                    return c;
                return b;
            }

            private void PushHeap(int first, int holeIdx, int topIndex, T value)
            {
                int parent = (holeIdx - 1) / 2;
                while (holeIdx > topIndex && _less(_a[first + parent], value))
                {
                    _a[first + holeIdx] = _a[first + parent];
                    holeIdx = parent;
                    parent = (holeIdx - 1) / 2;
                }
                _a[first + holeIdx] = value;
            }

            private void PopHeap(int first, int last, int result, T value)
            {
                _a[result] = _a[first];
                AdjustHeap(first, 0, last - first, value);
            }

            private void PopHeap(int first, int last) => PopHeap(first, last - 1, last - 1, _a[last - 1]);

            private void AdjustHeap(int first, int holeIdx, int len, T value)
            {
                int topIndex = holeIdx;
                int secondChild = 2 * holeIdx + 2;
                while (secondChild < len)
                {
                    if (_less(_a[first + secondChild], _a[first + (secondChild - 1)]))
                        secondChild--;
                    _a[first + holeIdx] = _a[first + secondChild];
                    holeIdx = secondChild;
                    secondChild = 2 * (secondChild + 1);
                }
                if (secondChild == len)
                {
                    _a[first + holeIdx] = _a[first + (secondChild - 1)];
                    holeIdx = secondChild - 1;
                }
                PushHeap(first, holeIdx, topIndex, value);
            }

            private void SortHeap(int first, int last)
            {
                while (last - first > 1)
                    PopHeap(first, last--);
            }

            private void MakeHeap(int first, int last)
            {
                if (last - first < 2)
                    return;
                int len = last - first;
                int parent = (len - 2) / 2;
                while (true)
                {
                    T value = _a[first + parent];
                    AdjustHeap(first, parent, len, value);
                    if (parent == 0)
                        return;
                    parent--;
                }
            }

            private void PartialSort(int first, int last, int middle)
            {
                MakeHeap(first, middle);
                for (int i = middle; i < last; i++)
                {
                    if (_less(_a[i], _a[first]))
                        PopHeap(first, middle, i, _a[i]);
                }
                SortHeap(first, middle);
            }

            private int Partitioner(int first, int last, T pivot)
            {
                int unmodifiedFirst = first;
                int unmodifiedLast = last;
                while (true)
                {
                    while (_less(_a[first], pivot))
                    {
                        if (first == unmodifiedLast - 1)
                            break; // the engine: "bad comparison function"
                        first++;
                    }
                    last--;
                    while (_less(pivot, _a[last]))
                    {
                        if (last == unmodifiedFirst)
                            break; // the engine: "bad comparison function"
                        last--;
                    }
                    if (!(first < last))
                        return first;
                    T t = _a[first];
                    _a[first] = _a[last];
                    _a[last] = t;
                    first++;
                }
            }

            public void Introsort(int first, int last, int maxDepth)
            {
                while (last - first > IntrosortThreshold)
                {
                    if (maxDepth == 0)
                    {
                        PartialSort(first, last, last);
                        return;
                    }
                    maxDepth--;
                    // the pivot is a copy: the partition moves the element it came from
                    T pivot = MedianOf3(_a[first], _a[first + (last - first) / 2], _a[last - 1]);
                    int cut = Partitioner(first, last, pivot);
                    Introsort(cut, last, maxDepth);
                    last = cut;
                }
            }

            private void UnguardedLinearInsert(int last, T value)
            {
                int next = last - 1;
                while (_less(value, _a[next]))
                {
                    if (next == 0)
                        break; // the engine: "bad comparison function"
                    _a[last] = _a[next];
                    last = next;
                    next--;
                }
                _a[last] = value;
            }

            private void LinearInsert(int first, int last)
            {
                T val = _a[last];
                if (_less(val, _a[first]))
                {
                    for (int i = last; i > first; i--)
                        _a[i] = _a[i - 1];
                    _a[first] = val;
                }
                else
                {
                    UnguardedLinearInsert(last, val);
                }
            }

            private void InsertionSort(int first, int last)
            {
                if (first == last)
                    return;
                for (int i = first + 1; i != last; i++)
                    LinearInsert(first, i);
            }

            private void UnguardedInsertionSort(int first, int last)
            {
                for (int i = first; i != last; i++)
                    UnguardedLinearInsert(i, _a[i]);
            }

            public void FinalInsertionSort(int first, int last)
            {
                if (last - first > IntrosortThreshold)
                {
                    InsertionSort(first, first + IntrosortThreshold);
                    UnguardedInsertionSort(first + IntrosortThreshold, last);
                }
                else
                {
                    InsertionSort(first, last);
                }
            }
        }
    }
}
