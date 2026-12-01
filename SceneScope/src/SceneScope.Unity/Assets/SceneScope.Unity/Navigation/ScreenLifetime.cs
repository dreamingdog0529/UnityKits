#nullable enable
using System;
using System.Collections.Generic;

namespace SceneScope.Navigation
{
    /// <summary>
    /// 画面インスタンスが所有するリソースの置き場。生成時に登録しておくと、
    /// インスタンスの解放時に登録と逆の順序でまとめて破棄される
    /// </summary>
    public sealed class ScreenLifetime : IDisposable
    {
        private readonly List<IDisposable> _owned = new();
        private bool _disposed;

        /// <summary>生成したインスタンスを所有対象として登録し、そのまま返す</summary>
        public T CreateOwned<T>(Func<T> factory)
            where T : class, IDisposable
        {
            if (factory == null)
                throw new ArgumentNullException(nameof(factory));

            var instance = factory();
            Register(instance);
            return instance;
        }

        /// <summary>既存のインスタンスを所有対象として登録し、そのまま返す</summary>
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
