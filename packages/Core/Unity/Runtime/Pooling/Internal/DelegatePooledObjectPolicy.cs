using System;

namespace UnityKits.Pooling
{
    internal sealed class DelegatePooledObjectPolicy<T> : IPooledObjectPolicy<T>
        where T : class
    {
        private static readonly bool _canSkipPoolableCheck =
            typeof(T).IsSealed && !typeof(IPoolable).IsAssignableFrom(typeof(T));

        private readonly Func<T> _factory;
        private readonly Action<T>? _onRent;
        private readonly Action<T>? _onReturn;
        private readonly Action<T>? _onDestroy;

        public DelegatePooledObjectPolicy(Func<T> factory, Action<T>? onRent, Action<T>? onReturn, Action<T>? onDestroy)
        {
            _factory = factory;
            _onRent = onRent;
            _onReturn = onReturn;
            _onDestroy = onDestroy;
        }

        public T Create()
        {
            return _factory();
        }

        public void OnRent(T item)
        {
            if (!_canSkipPoolableCheck && item is IPoolable poolable)
            {
                poolable.OnRent();
            }

            _onRent?.Invoke(item);
        }

        public void OnReturn(T item)
        {
            if (!_canSkipPoolableCheck && item is IPoolable poolable)
            {
                poolable.OnReturn();
            }

            _onReturn?.Invoke(item);
        }

        public void OnDestroy(T item)
        {
            _onDestroy?.Invoke(item);
        }
    }

    internal sealed class CallbackWrappingPolicy<T> : IPooledObjectPolicy<T>, IDisposable
        where T : class
    {
        private readonly IPooledObjectPolicy<T> _inner;
        private readonly Action<T>? _onRent;
        private readonly Action<T>? _onReturn;
        private readonly Action<T>? _onDestroy;

        public CallbackWrappingPolicy(
            IPooledObjectPolicy<T> inner,
            Action<T>? onRent,
            Action<T>? onReturn,
            Action<T>? onDestroy
        )
        {
            _inner = inner;
            _onRent = onRent;
            _onReturn = onReturn;
            _onDestroy = onDestroy;
        }

        public T Create()
        {
            return _inner.Create();
        }

        public void OnRent(T item)
        {
            _inner.OnRent(item);
            _onRent?.Invoke(item);
        }

        public void OnReturn(T item)
        {
            _onReturn?.Invoke(item);
            _inner.OnReturn(item);
        }

        public void OnDestroy(T item)
        {
            try
            {
                _onDestroy?.Invoke(item);
            }
            finally
            {
                _inner.OnDestroy(item);
            }
        }

        public void Dispose()
        {
            if (_inner is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
