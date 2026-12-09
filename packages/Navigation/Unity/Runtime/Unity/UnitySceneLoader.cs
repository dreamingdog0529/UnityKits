using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Navigation.Unity
{
    public sealed class UnitySceneLoader : ISceneBackend
    {
        public static UnitySceneLoader Shared { get; } = new();

        public async ValueTask<UnitySceneHandle> LoadHandleAsync(
            UnitySceneSource source,
            SceneLoadOptions options = default,
            IProgress<float>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            if (source is null)
                throw new ArgumentNullException(nameof(source));

            cancellationToken.ThrowIfCancellationRequested();

            var localPhysics = UnitySceneSource.ToLocalPhysicsMode(options.PhysicsMode);
            var loadTask = source.LoadUnityAsync(localPhysics, options.Priority, progress, CancellationToken.None);

            return await AwaitWithCancellationSafetyAsync(loadTask, onFinished: null, cancellationToken);
        }

        public async ValueTask<ISceneHandle> LoadAsync(
            SceneSource source,
            SceneLoadRequest request,
            IProgress<float>? progress = null,
            CancellationToken cancellationToken = default
        )
        {
            if (source is null)
                throw new ArgumentNullException(nameof(source));

            if (source is not UnitySceneSource unitySource)
            {
                throw new ArgumentException(
                    $"Scene source '{source.GetType().Name}' must derive from {nameof(UnitySceneSource)} to be loaded by {nameof(UnitySceneLoader)}.",
                    nameof(source)
                );
            }

            return await LoadHandleAsync(unitySource, request.Options, progress, cancellationToken);
        }

        internal static async ValueTask<UnitySceneHandle> AwaitWithCancellationSafetyAsync(
            ValueTask<UnitySceneHandle> loadTask,
            Action? onFinished,
            CancellationToken cancellationToken
        )
        {
            if (!cancellationToken.CanBeCanceled)
            {
                UnitySceneHandle handle;
                try
                {
                    handle = await loadTask;
                }
                catch
                {
                    InvokeFinishedSafe(onFinished);
                    throw;
                }

                try
                {
                    onFinished?.Invoke();
                }
                catch
                {
                    await UnloadSafeAsync(handle);
                    throw;
                }

                return handle;
            }

            var completionSource = new TaskCompletionSource<UnitySceneHandle>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var raceState = new LoadRaceState();
            _ = ObserveLoadOnceAsync(loadTask, completionSource, raceState, onFinished);

            var cancelSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelSource
            );

            var winner = await Task.WhenAny(completionSource.Task, cancelSource.Task);
            if (ReferenceEquals(winner, completionSource.Task))
            {
                return await completionSource.Task;
            }

            if (!raceState.TryGiveUp())
            {
                return await completionSource.Task;
            }

            throw new OperationCanceledException(cancellationToken);
        }

        private static async Task ObserveLoadOnceAsync(
            ValueTask<UnitySceneHandle> loadTask,
            TaskCompletionSource<UnitySceneHandle> completionSource,
            LoadRaceState raceState,
            Action? onFinished
        )
        {
            UnitySceneHandle handle;
            try
            {
                handle = await loadTask;
            }
            catch (Exception ex)
            {
                InvokeFinishedSafe(onFinished);
                if (raceState.TryDeliver())
                {
                    completionSource.TrySetException(ex);
                }

                return;
            }

            Exception? finishedException = null;
            try
            {
                onFinished?.Invoke();
            }
            catch (Exception ex)
            {
                finishedException = ex;
            }

            if (finishedException is not null)
            {
                await UnloadSafeAsync(handle);
                if (raceState.TryDeliver())
                {
                    completionSource.TrySetException(finishedException);
                }

                return;
            }

            if (raceState.TryDeliver())
            {
                completionSource.TrySetResult(handle);
            }
            else
            {
                await UnloadSafeAsync(handle);
            }
        }

        private static void InvokeFinishedSafe(Action? onFinished)
        {
            if (onFinished is null)
                return;

            try
            {
                onFinished();
            }
            catch { }
        }

        private static async Task UnloadSafeAsync(UnitySceneHandle handle)
        {
            try
            {
                await handle.UnloadAsync();
            }
            catch { }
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
