using System;
using System.Collections.Generic;

namespace SceneScope.Navigation
{
    public sealed class ScreenLifetime : IDisposable
    {
        private readonly List<IDisposable> _owned = new();
        private bool _disposed;

        public T CreateOwned<T>(Func<T> factory)
            where T : class, IDisposable
        {
            if (factory == null)
                throw new ArgumentNullException(nameof(factory));

            var instance = factory();
            Register(instance);
            return instance;
        }

        public T Register<T>(T disposable)
            where T : class, IDisposable
        {
            if (disposable == null)
                throw new ArgumentNullException(nameof(disposable));
            if (_disposed)
                throw new ObjectDisposedException(nameof(ScreenLifetime));

            _owned.Add(disposable);
            return disposable;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            for (var i = _owned.Count - 1; i >= 0; i--)
                _owned[i].Dispose();
            _owned.Clear();
        }
    }
}
