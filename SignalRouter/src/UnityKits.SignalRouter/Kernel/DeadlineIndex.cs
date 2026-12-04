using System;
using System.Collections.Generic;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    internal sealed class DeadlineIndex<TKey>
        where TKey : notnull, IEquatable<TKey>
    {
        private readonly Dictionary<TKey, int> _positions = new Dictionary<TKey, int>();
        private TKey[] _keys;
        private long[] _deadlines;
        private long[] _sequences;
        private int _count;
        private long _nextSequence;

        internal DeadlineIndex(int initialCapacity = 16)
        {
            _keys = new TKey[initialCapacity];
            _deadlines = new long[initialCapacity];
            _sequences = new long[initialCapacity];
        }

        internal int Count => _count;

        internal void Add(TKey key, long deadline)
        {
            if (_count == _keys.Length)
            {
                Array.Resize(ref _keys, _count * 2);
                Array.Resize(ref _deadlines, _count * 2);
                Array.Resize(ref _sequences, _count * 2);
            }

            _keys[_count] = key;
            _deadlines[_count] = deadline;
            _sequences[_count] = _nextSequence++;
            _positions.Add(key, _count);
            SiftUp(_count);
            _count++;
        }

        internal bool Remove(TKey key)
        {
            if (!_positions.TryGetValue(key, out var index))
            {
                return false;
            }

            RemoveAt(index);
            return true;
        }

        internal bool TryPopExpired(long now, out TKey key)
        {
            if (_count == 0 || _deadlines[0] > now)
            {
                key = default!;
                return false;
            }

            key = _keys[0];
            RemoveAt(0);
            return true;
        }

        private void RemoveAt(int index)
        {
            _positions.Remove(_keys[index]);
            _count--;
            if (index == _count)
            {
                _keys[_count] = default!;
                return;
            }

            _keys[index] = _keys[_count];
            _deadlines[index] = _deadlines[_count];
            _sequences[index] = _sequences[_count];
            _keys[_count] = default!;
            _positions[_keys[index]] = index;

            if (!SiftUp(index))
            {
                SiftDown(index);
            }
        }

        private bool SiftUp(int index)
        {
            var moved = false;
            while (index > 0)
            {
                var parent = (index - 1) / 2;
                if (!Precedes(index, parent))
                {
                    break;
                }

                Swap(index, parent);
                index = parent;
                moved = true;
            }

            return moved;
        }

        private void SiftDown(int index)
        {
            while (true)
            {
                var left = index * 2 + 1;
                if (left >= _count)
                {
                    return;
                }

                var right = left + 1;
                var smallest = right < _count && Precedes(right, left) ? right : left;
                if (!Precedes(smallest, index))
                {
                    return;
                }

                Swap(smallest, index);
                index = smallest;
            }
        }

        private bool Precedes(int left, int right) => _deadlines[left] < _deadlines[right] || (_deadlines[left] == _deadlines[right] && _sequences[left] < _sequences[right]);

        private void Swap(int left, int right)
        {
            (_keys[left], _keys[right]) = (_keys[right], _keys[left]);
            (_deadlines[left], _deadlines[right]) = (_deadlines[right], _deadlines[left]);
            (_sequences[left], _sequences[right]) = (_sequences[right], _sequences[left]);
            _positions[_keys[left]] = left;
            _positions[_keys[right]] = right;
        }
    }
}
