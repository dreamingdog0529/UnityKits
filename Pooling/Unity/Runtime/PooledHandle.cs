using System;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.Pooling
{
    public readonly struct PooledHandle<T> : IDisposable, IEquatable<PooledHandle<T>>
        where T : class
    {
        private readonly PoolSlot<T>? _slot;
        private readonly uint _generation;

        internal PooledHandle(PoolSlot<T> slot, uint generation)
        {
            _slot = slot;
            _generation = generation;
        }

        public bool IsValid => _slot is not null && _slot.Generation == _generation;

        public T Value
        {
            get
            {
                if (_slot is null || _slot.Generation != _generation)
                {
                    throw new ObjectDisposedException(nameof(PooledHandle<T>));
                }

                return _slot.Item;
            }
        }

        public bool TryGetValue([NotNullWhen(true)] out T? value)
        {
            if (_slot is not null && _slot.Generation == _generation)
            {
                value = _slot.Item;
                return true;
            }

            value = null;
            return false;
        }

        public void Return()
        {
            Dispose();
        }

        public void Dispose()
        {
            if (_slot is not null)
            {
                _slot.Owner.Return(_slot, _generation);
            }
        }

        public bool Equals(PooledHandle<T> other)
        {
            return ReferenceEquals(_slot, other._slot) && _generation == other._generation;
        }

        public override bool Equals(object? obj)
        {
            return obj is PooledHandle<T> other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = _slot is not null ? _slot.GetHashCode() : 0;
                return (hash * 397) ^ (int)_generation;
            }
        }

        public static bool operator ==(PooledHandle<T> left, PooledHandle<T> right) => left.Equals(right);

        public static bool operator !=(PooledHandle<T> left, PooledHandle<T> right) => !left.Equals(right);
    }
}
