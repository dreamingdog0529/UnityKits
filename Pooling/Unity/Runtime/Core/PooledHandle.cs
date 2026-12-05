using System;

namespace UnityKits.Pooling
{
    public readonly struct PooledHandle<T> : IDisposable
        where T : class
    {
        private readonly PoolSlot<T>? _slot;
        private readonly uint _generation;

        internal PooledHandle(PoolSlot<T> slot, uint generation)
        {
            _slot = slot;
            _generation = generation;
        }

        public bool IsValid => _slot != null && _slot.Generation == _generation;

        public T Value
        {
            get
            {
                if (_slot == null || _slot.Generation != _generation)
                    throw new ObjectDisposedException(nameof(PooledHandle<T>));

                return _slot.Item;
            }
        }

        public bool TryGetValue(out T? value)
        {
            if (_slot != null && _slot.Generation == _generation)
            {
                value = _slot.Item;
                return true;
            }

            value = null;
            return false;
        }

        public void Dispose()
        {
            if (_slot != null)
                _slot.Owner.Return(_slot, _generation);
        }
    }
}
