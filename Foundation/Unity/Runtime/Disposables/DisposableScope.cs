using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace UnityKits.Foundation.Disposables
{
    /// <summary>
    /// 複数の <see cref="IDisposable"/> をまとめて管理し、登録順とは逆順（LIFO）で破棄するスコープ。
    /// </summary>
    public sealed class DisposableScope : IDisposable
    {
        private readonly object _lock = new object();
        private List<IDisposable>? _items;
        private bool _disposed;

        /// <summary>
        /// 破棄時に何もしない空の <see cref="IDisposable"/> インスタンスを取得します。
        /// </summary>
        public static IDisposable Empty => EmptyDisposable.Instance;

        /// <summary>
        /// 現在このスコープに登録されている <see cref="IDisposable"/> の数を取得します。
        /// </summary>
        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _items?.Count ?? 0;
                }
            }
        }

        /// <summary>
        /// このスコープが破棄済みかどうかを示す値を取得します。
        /// </summary>
        public bool IsDisposed => Volatile.Read(ref _disposed);

        /// <summary>
        /// 破棄時に指定したアクションを 1 回だけ実行する <see cref="IDisposable"/> を生成します。
        /// </summary>
        /// <param name="onDispose">破棄時に実行するアクション。</param>
        /// <returns>生成された <see cref="IDisposable"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="onDispose"/> が <see langword="null"/> の場合。</exception>
        public static IDisposable Create(Action onDispose)
        {
            Throw.IfArgumentNull(onDispose);
            return new ActionDisposable(onDispose);
        }

        /// <summary>
        /// 破棄時に指定した状態を受け取ってアクションを 1 回だけ実行する <see cref="IDisposable"/> を生成します。
        /// </summary>
        /// <typeparam name="TState">アクションへ渡す状態の型。</typeparam>
        /// <param name="state">アクションへ渡す状態。</param>
        /// <param name="onDispose">破棄時に実行するアクション。</param>
        /// <returns>生成された <see cref="IDisposable"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="onDispose"/> が <see langword="null"/> の場合。</exception>
        public static IDisposable Create<TState>(TState state, Action<TState> onDispose)
        {
            Throw.IfArgumentNull(onDispose);
            return new StateActionDisposable<TState>(state, onDispose);
        }

        /// <summary>
        /// 2 つの <see cref="IDisposable"/> を 1 つにまとめ、破棄時に <paramref name="second"/>、<paramref name="first"/> の順（LIFO）で破棄する <see cref="IDisposable"/> を返します。
        /// </summary>
        /// <param name="first">1 つ目の <see cref="IDisposable"/>。<see langword="null"/> の場合は無視されます。</param>
        /// <param name="second">2 つ目の <see cref="IDisposable"/>。<see langword="null"/> の場合は無視されます。</param>
        /// <returns>
        /// 両方が <see langword="null"/> の場合は <see cref="Empty"/>、片方のみ非 <see langword="null"/> の場合はそのインスタンス、両方非 <see langword="null"/> の場合はまとめた <see cref="IDisposable"/>。
        /// </returns>
        public static IDisposable Combine(IDisposable? first, IDisposable? second)
        {
            if (first is null)
            {
                return second ?? Empty;
            }

            if (second is null)
            {
                return first;
            }

            return new CombinedDisposable2(first, second);
        }

        /// <summary>
        /// 複数の <see cref="IDisposable"/> を 1 つにまとめ、破棄時に逆順（LIFO）で破棄する <see cref="IDisposable"/> を返します。
        /// </summary>
        /// <param name="disposables">まとめる <see cref="IDisposable"/> の配列。<see langword="null"/> 要素は無視されます。</param>
        /// <returns>
        /// 非 <see langword="null"/> 要素が 0 個の場合は <see cref="Empty"/>、1 個の場合はその要素、2 個以上の場合はまとめた <see cref="IDisposable"/>。
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="disposables"/> が <see langword="null"/> の場合。</exception>
        public static IDisposable Combine(params IDisposable?[] disposables)
        {
            Throw.IfArgumentNull(disposables);

            IDisposable? first = null;
            IDisposable? second = null;
            List<IDisposable>? list = null;

            for (var i = 0; i < disposables.Length; i++)
            {
                var item = disposables[i];
                if (item is null)
                {
                    continue;
                }

                if (first is null)
                {
                    first = item;
                }
                else if (second is null)
                {
                    second = item;
                }
                else
                {
                    if (list is null)
                    {
                        list = new List<IDisposable>(disposables.Length - i + 2);
                        list.Add(first);
                        list.Add(second);
                    }

                    list.Add(item);
                }
            }

            if (first is null)
            {
                return Empty;
            }

            if (second is null)
            {
                return first;
            }

            if (list is null)
            {
                return new CombinedDisposable2(first, second);
            }

            return new CombinedDisposable(list.ToArray());
        }

        /// <summary>
        /// 指定した <see cref="IDisposable"/> をこのスコープへ登録します。スコープが既に破棄済みの場合は即座に破棄します。
        /// </summary>
        /// <param name="disposable">登録する <see cref="IDisposable"/>。</param>
        /// <returns>メソッドチェーン用のこの <see cref="DisposableScope"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="disposable"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="disposable"/> がこのスコープ自身である場合。</exception>
        public DisposableScope Add(IDisposable disposable)
        {
            Throw.IfArgumentNull(disposable);

            if (ReferenceEquals(disposable, this))
            {
                throw new ArgumentException("A DisposableScope cannot be added to itself.", nameof(disposable));
            }

            var shouldDisposeNow = false;
            lock (_lock)
            {
                if (_disposed)
                {
                    shouldDisposeNow = true;
                }
                else
                {
                    _items ??= new List<IDisposable>();
                    _items.Add(disposable);
                }
            }

            if (shouldDisposeNow)
            {
                disposable.Dispose();
            }

            return this;
        }

        /// <summary>
        /// 破棄時に実行するアクションをこのスコープへ登録します。スコープが既に破棄済みの場合は即座に実行します。
        /// </summary>
        /// <param name="onDispose">破棄時に実行するアクション。</param>
        /// <returns>メソッドチェーン用のこの <see cref="DisposableScope"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="onDispose"/> が <see langword="null"/> の場合。</exception>
        public DisposableScope Add(Action onDispose)
        {
            Throw.IfArgumentNull(onDispose);

            var shouldInvokeNow = false;
            lock (_lock)
            {
                if (_disposed)
                {
                    shouldInvokeNow = true;
                }
                else
                {
                    _items ??= new List<IDisposable>();
                    _items.Add(new ActionDisposable(onDispose));
                }
            }

            if (shouldInvokeNow)
            {
                onDispose();
            }

            return this;
        }

        /// <summary>
        /// 破棄時に状態を受け取って実行するアクションをこのスコープへ登録します。スコープが既に破棄済みの場合は即座に実行します。
        /// </summary>
        /// <typeparam name="TState">アクションへ渡す状態の型。</typeparam>
        /// <param name="state">アクションへ渡す状態。</param>
        /// <param name="onDispose">破棄時に実行するアクション。</param>
        /// <returns>メソッドチェーン用のこの <see cref="DisposableScope"/> インスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="onDispose"/> が <see langword="null"/> の場合。</exception>
        public DisposableScope Add<TState>(TState state, Action<TState> onDispose)
        {
            Throw.IfArgumentNull(onDispose);

            var shouldInvokeNow = false;
            lock (_lock)
            {
                if (_disposed)
                {
                    shouldInvokeNow = true;
                }
                else
                {
                    _items ??= new List<IDisposable>();
                    _items.Add(new StateActionDisposable<TState>(state, onDispose));
                }
            }

            if (shouldInvokeNow)
            {
                onDispose(state);
            }

            return this;
        }

        /// <summary>
        /// 登録済みのすべての <see cref="IDisposable"/> を逆順（LIFO）で破棄し、スコープを空にします。スコープ自体は破棄済みになりません。
        /// </summary>
        public void Clear()
        {
            List<IDisposable>? items;
            lock (_lock)
            {
                items = _items;
                _items = null;
            }

            if (items is not null && items.Count > 0)
            {
                DisposeAllLifo(items);
            }
        }

        /// <summary>
        /// このスコープを破棄済みにし、登録済みのすべての <see cref="IDisposable"/> を逆順（LIFO）で破棄します。
        /// </summary>
        public void Dispose()
        {
            List<IDisposable>? items;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                Volatile.Write(ref _disposed, true);
                items = _items;
                _items = null;
            }

            if (items is not null && items.Count > 0)
            {
                DisposeAllLifo(items);
            }
        }

        private static void DisposeAllLifo(List<IDisposable> items)
        {
            List<Exception>? exceptions = null;

            for (var i = items.Count - 1; i >= 0; i--)
            {
                try
                {
                    items[i].Dispose();
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }

            ThrowIfAny(exceptions);
        }

        private static void DisposeAllLifo(IDisposable[] items)
        {
            List<Exception>? exceptions = null;

            for (var i = items.Length - 1; i >= 0; i--)
            {
                try
                {
                    items[i].Dispose();
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }

            ThrowIfAny(exceptions);
        }

        private static void ThrowIfAny(List<Exception>? exceptions)
        {
            if (exceptions is null)
            {
                return;
            }

            if (exceptions.Count == 1)
            {
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }

            throw new AggregateException(exceptions);
        }

        private sealed class EmptyDisposable : IDisposable
        {
            public static readonly EmptyDisposable Instance = new EmptyDisposable();

            private EmptyDisposable() { }

            public void Dispose() { }
        }

        private sealed class ActionDisposable : IDisposable
        {
            private Action? _onDispose;

            public ActionDisposable(Action onDispose)
            {
                _onDispose = onDispose;
            }

            public void Dispose()
            {
                var action = Interlocked.Exchange(ref _onDispose, null);
                action?.Invoke();
            }
        }

        private sealed class StateActionDisposable<TState> : IDisposable
        {
            private TState _state;
            private Action<TState>? _onDispose;

            public StateActionDisposable(TState state, Action<TState> onDispose)
            {
                _state = state;
                _onDispose = onDispose;
            }

            public void Dispose()
            {
                var action = Interlocked.Exchange(ref _onDispose, null);
                if (action is null)
                {
                    return;
                }

                var state = _state;
                _state = default!;
                action(state);
            }
        }

        private sealed class CombinedDisposable2 : IDisposable
        {
            private IDisposable? _first;
            private IDisposable? _second;
            private int _disposed;

            public CombinedDisposable2(IDisposable first, IDisposable second)
            {
                _first = first;
                _second = second;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                var second = _second;
                var first = _first;
                _second = null;
                _first = null;

                Exception? secondException = null;
                if (second is not null)
                {
                    try
                    {
                        second.Dispose();
                    }
                    catch (Exception ex)
                    {
                        secondException = ex;
                    }
                }

                Exception? firstException = null;
                if (first is not null)
                {
                    try
                    {
                        first.Dispose();
                    }
                    catch (Exception ex)
                    {
                        firstException = ex;
                    }
                }

                if (secondException is not null && firstException is not null)
                {
                    throw new AggregateException(secondException, firstException);
                }

                if (secondException is not null)
                {
                    ExceptionDispatchInfo.Capture(secondException).Throw();
                }

                if (firstException is not null)
                {
                    ExceptionDispatchInfo.Capture(firstException).Throw();
                }
            }
        }

        private sealed class CombinedDisposable : IDisposable
        {
            private IDisposable[]? _disposables;

            public CombinedDisposable(IDisposable[] disposables)
            {
                _disposables = disposables;
            }

            public void Dispose()
            {
                var items = Interlocked.Exchange(ref _disposables, null);
                if (items is null)
                {
                    return;
                }

                DisposeAllLifo(items);
            }
        }
    }

    /// <summary>
    /// <see cref="DisposableScope"/> に対する拡張メソッドを提供します。
    /// </summary>
    public static class DisposableScopeExtensions
    {
        /// <summary>
        /// 指定した <see cref="IDisposable"/> を <paramref name="scope"/> へ登録し、同じインスタンスを返します。
        /// </summary>
        /// <typeparam name="T">登録する <see cref="IDisposable"/> の型。</typeparam>
        /// <param name="disposable">登録する <see cref="IDisposable"/>。</param>
        /// <param name="scope">登録先の <see cref="DisposableScope"/>。</param>
        /// <returns>登録した <paramref name="disposable"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="disposable"/> または <paramref name="scope"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="disposable"/> が <paramref name="scope"/> 自身である場合。</exception>
        public static T AddTo<T>(this T disposable, DisposableScope scope)
            where T : notnull, IDisposable
        {
            Throw.IfArgumentNull(disposable);
            Throw.IfArgumentNull(scope);

            scope.Add(disposable);
            return disposable;
        }
    }
}
