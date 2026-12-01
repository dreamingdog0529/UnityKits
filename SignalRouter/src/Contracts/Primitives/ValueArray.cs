using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace SignalRouter.Contracts
{
    [SuppressMessage(
        "Design",
        "CA1000:Do not declare static members on generic types",
        Justification = "Empty / From は ValueArray<T> の中核 API の形であり、意図的に静的メンバーとして公開している"
    )]
    public readonly struct ValueArray<T> : IReadOnlyList<T>, IEquatable<ValueArray<T>>
    {
        private readonly T[]? _items; // null ⇔ empty ⇔ default

        private ValueArray(T[] items)
        {
            this._items = items;
        }

        public static ValueArray<T> Empty => default;

        public int Count => _items == null ? 0 : _items.Length;

        public T this[int index]
        {
            get
            {
                var array = _items;
                if (array == null || (uint)index >= (uint)array.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return array[index];
            }
        }

        public ReadOnlySpan<T> AsSpan() => _items;

        public static ValueArray<T> From(IEnumerable<T> source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            T[] copy;
            if (source is ICollection<T> collection)
            {
                if (collection.Count == 0)
                {
                    return default;
                }

                copy = new T[collection.Count];
                collection.CopyTo(copy, 0);
            }
            else
            {
                var buffer = new List<T>();
                foreach (var item in source)
                {
                    buffer.Add(item);
                }

                if (buffer.Count == 0)
                {
                    return default;
                }

                copy = buffer.ToArray();
            }

            foreach (var item in copy)
            {
                if (item == null)
                {
                    throw new ArgumentException(
                        "ValueArray elements must not be null.",
                        nameof(source)
                    );
                }
            }

            return new ValueArray<T>(copy);
        }

        public Enumerator GetEnumerator() => new Enumerator(_items);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() =>
            ((IEnumerable<T>)(_items ?? Array.Empty<T>())).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => (_items ?? Array.Empty<T>()).GetEnumerator();

        public bool Equals(ValueArray<T> other)
        {
            var left = _items;
            var right = other._items;
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            var count = left == null ? 0 : left.Length;
            if (count != (right == null ? 0 : right.Length))
            {
                return false;
            }

            var comparer = EqualityComparer<T>.Default;
            for (var i = 0; i < count; i++)
            {
                if (!comparer.Equals(left![i], right![i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is ValueArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            var comparer = EqualityComparer<T>.Default;
            var hash = 17;
            var array = _items;
            if (array != null)
            {
                foreach (var item in array)
                {
                    hash = ContractGrammar.CombineHashes(
                        hash,
                        item == null ? 0 : comparer.GetHashCode(item)
                    );
                }
            }

            return hash;
        }

        public static bool operator ==(ValueArray<T> left, ValueArray<T> right) =>
            left.Equals(right);

        public static bool operator !=(ValueArray<T> left, ValueArray<T> right) =>
            !left.Equals(right);

        public struct Enumerator
        {
            private readonly T[]? _items;
            private int _index;

            internal Enumerator(T[]? items)
            {
                this._items = items;
                _index = -1;
            }

            public T Current => _items![_index];

            public bool MoveNext()
            {
                var array = _items;
                if (array == null)
                {
                    return false;
                }

                var next = _index + 1;
                if (next >= array.Length)
                {
                    return false;
                }

                _index = next;
                return true;
            }
        }
    }
}
