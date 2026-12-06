using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    public interface ISceneLoader
    {
        UniTask<SceneHandle> LoadAsync(SceneSource source, SceneLoadOptions options = default, IProgress<float>? progress = null, CancellationToken cancellationToken = default);
    }

    internal sealed class SceneScopeGate
    {
        public static SceneScopeGate Shared { get; } = new();

        private readonly object _sync = new();
        private readonly Queue<Waiter> _waiters = new();
        private bool _isHeld;

        public UniTask WaitAsync(CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return UniTask.FromCanceled(cancellationToken);
            }

            Waiter waiter;
            lock (_sync)
            {
                if (!_isHeld)
                {
                    _isHeld = true;
                    return UniTask.CompletedTask;
                }

                waiter = new Waiter(cancellationToken);
                _waiters.Enqueue(waiter);
            }

            return waiter.Task;
        }

        public void Release()
        {
            Waiter? next = null;
            lock (_sync)
            {
                while (_waiters.Count > 0)
                {
                    var candidate = _waiters.Dequeue();
                    if (candidate.TryClaim())
                    {
                        next = candidate;
                        break;
                    }
                }

                if (next is null)
                {
                    _isHeld = false;
                }
            }

            next?.Complete();
        }

        private sealed class Waiter
        {
            private const int StatePending = 0;
            private const int StateClaimed = 1;
            private const int StateCanceled = 2;

            private readonly UniTaskCompletionSource _source = new();
            private readonly CancellationTokenRegistration _registration;
            private int _state = StatePending;

            public Waiter(CancellationToken cancellationToken)
            {
                if (cancellationToken.CanBeCanceled)
                {
                    _registration = cancellationToken.Register(
                        static state =>
                        {
                            var (self, token) = ((Waiter, CancellationToken))state!;
                            self.Cancel(token);
                        },
                        (this, cancellationToken)
                    );
                }
            }

            public UniTask Task => _source.Task;

            public bool TryClaim()
            {
                if (Interlocked.CompareExchange(ref _state, StateClaimed, StatePending) != StatePending)
                {
                    return false;
                }

                _registration.Dispose();
                return true;
            }

            public void Complete() => _source.TrySetResult();

            private void Cancel(CancellationToken cancellationToken)
            {
                if (Interlocked.CompareExchange(ref _state, StateCanceled, StatePending) != StatePending)
                {
                    return;
                }

                _registration.Dispose();
                _source.TrySetCanceled(cancellationToken);
            }
        }
    }

    public sealed class SceneLoader : ISceneLoader
    {
        public static SceneLoader Shared { get; } = new();

        private readonly SceneScopeGate _scopeGate;

        public SceneLoader()
            : this(SceneScopeGate.Shared) { }

        internal SceneLoader(SceneScopeGate scopeGate)
        {
            _scopeGate = scopeGate ?? throw new ArgumentNullException(nameof(scopeGate));
        }

        public UniTask<SceneHandle> LoadAsync(SceneSource source, SceneLoadOptions options = default, IProgress<float>? progress = null, CancellationToken cancellationToken = default)
        {
            if (source is null)
                throw new ArgumentNullException(nameof(source));

            return options.RequiresScopeGate ? LoadWithScopeGateAsync(source, options, progress, cancellationToken) : LoadWithoutScopeGateAsync(source, options, progress, cancellationToken);
        }

        private async UniTask<SceneHandle> LoadWithScopeGateAsync(SceneSource source, SceneLoadOptions options, IProgress<float>? progress, CancellationToken cancellationToken)
        {
            await _scopeGate.WaitAsync(cancellationToken);

            IDisposable? parentToken = null;
            IDisposable? installerToken = null;
            UniTask<SceneHandle> loadTask;
            try
            {
                if (options.ParentScope != null)
                {
                    parentToken = LifetimeScope.EnqueueParent(options.ParentScope);
                }

                if (options.Installer is not null)
                {
                    installerToken = LifetimeScope.Enqueue(options.Installer);
                }

                loadTask = source.LoadCoreAsync(options.LocalPhysicsMode, options.Priority, progress, CancellationToken.None);
            }
            catch
            {
                installerToken?.Dispose();
                parentToken?.Dispose();
                _scopeGate.Release();
                throw;
            }

            void ReleaseScopeResources()
            {
                installerToken?.Dispose();
                parentToken?.Dispose();
                _scopeGate.Release();
            }

            return await AwaitWithCancellationSafetyAsync(loadTask, ReleaseScopeResources, cancellationToken);
        }

        private static UniTask<SceneHandle> LoadWithoutScopeGateAsync(SceneSource source, SceneLoadOptions options, IProgress<float>? progress, CancellationToken cancellationToken)
        {
            var loadTask = source.LoadCoreAsync(options.LocalPhysicsMode, options.Priority, progress, CancellationToken.None);
            return AwaitWithCancellationSafetyAsync(loadTask, onFinished: null, cancellationToken);
        }

        private static async UniTask<SceneHandle> AwaitWithCancellationSafetyAsync(UniTask<SceneHandle> loadTask, Action? onFinished, CancellationToken cancellationToken)
        {
            if (!cancellationToken.CanBeCanceled)
            {
                try
                {
                    return await loadTask;
                }
                finally
                {
                    onFinished?.Invoke();
                }
            }

            var raceState = new LoadRaceState();
            var completionSource = new UniTaskCompletionSource<SceneHandle>();
            ObserveLoadOnceAsync(loadTask, completionSource, raceState, onFinished).Forget();

            var (cancelSignal, registration) = cancellationToken.ToUniTask();
            try
            {
                var (hasResultLeft, handle) = await UniTask.WhenAny(completionSource.Task, cancelSignal);
                if (hasResultLeft)
                {
                    return handle;
                }
            }
            finally
            {
                registration.Dispose();
            }

            if (!raceState.TryGiveUp())
            {
                return await completionSource.Task;
            }

            throw new OperationCanceledException(cancellationToken);
        }

        private static async UniTaskVoid ObserveLoadOnceAsync(UniTask<SceneHandle> loadTask, UniTaskCompletionSource<SceneHandle> completionSource, LoadRaceState raceState, Action? onFinished)
        {
            SceneHandle handle;
            try
            {
                handle = await loadTask;
            }
            catch (Exception ex)
            {
                onFinished?.Invoke();
                if (raceState.TryDeliver())
                {
                    completionSource.TrySetException(ex);
                }

                return;
            }

            onFinished?.Invoke();

            if (raceState.TryDeliver())
            {
                completionSource.TrySetResult(handle);
            }
            else
            {
                await UnloadQuietlyAsync(handle);
            }
        }

        private static async UniTask UnloadQuietlyAsync(SceneHandle handle)
        {
            try
            {
                await handle.UnloadAsync();
            }
            catch
            {
                // キャンセル後の解放失敗で未観測例外を投げない
            }
        }

        private sealed class LoadRaceState
        {
            private const int Pending = 0;
            private const int Delivered = 1;
            private const int GaveUp = 2;

            private int _outcome = Pending;

            public bool TryDeliver() => Interlocked.CompareExchange(ref _outcome, Delivered, Pending) == Pending;

            public bool TryGiveUp() => Interlocked.CompareExchange(ref _outcome, GaveUp, Pending) == Pending;
        }
    }
}
