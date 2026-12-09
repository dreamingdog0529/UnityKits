using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation.Unity
{
    public sealed class BuiltinSceneSource : UnitySceneSource, IEquatable<BuiltinSceneSource>
    {
        public BuiltinSceneSource(string scenePath)
        {
            if (scenePath is null)
                throw new ArgumentNullException(nameof(scenePath));
            if (string.IsNullOrWhiteSpace(scenePath))
                throw new ArgumentException("The scene path cannot be empty or whitespace.", nameof(scenePath));

            ScenePath = scenePath;
            Name = Path.GetFileNameWithoutExtension(scenePath);
        }

        public string ScenePath { get; }

        public override string Name { get; }

        protected internal override async ValueTask<UnitySceneHandle> LoadUnityAsync(
            LocalPhysicsMode localPhysicsMode,
            int? priority,
            IProgress<float>? progress,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            var buildIndex = SceneUtility.GetBuildIndexByScenePath(ScenePath);
            if (buildIndex < 0)
            {
                throw new SceneLoadException(
                    $"Failed to begin loading builtin scene '{ScenePath}'. Is it registered in Build Settings?"
                );
            }

            Scene loaded = default;
            void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                if (scene.path == ScenePath)
                {
                    loaded = scene;
                }
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            try
            {
                var parameters = new LoadSceneParameters(LoadSceneMode.Additive, localPhysicsMode);
                var operation = SceneManager.LoadSceneAsync(buildIndex, parameters);
                if (operation == null)
                {
                    throw new SceneLoadException(
                        $"Failed to begin loading builtin scene '{ScenePath}'. Is it registered in Build Settings?"
                    );
                }

                if (priority.HasValue)
                {
                    operation.priority = priority.Value;
                }

                await AwaitOperationAsync(operation, progress, cancellationToken);
            }
            finally
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }

            if (!loaded.IsValid())
            {
                throw new SceneLoadException(
                    $"Builtin scene '{ScenePath}' finished loading but could not be captured."
                );
            }

            return new UnitySceneHandle(loaded, () => UnloadAsync(loaded));
        }

        public bool Equals(BuiltinSceneSource? other) =>
            other is not null && string.Equals(ScenePath, other.ScenePath, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is BuiltinSceneSource other && Equals(other);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ScenePath);

        public override string ToString() => $"Builtin({ScenePath})";

        private static async ValueTask UnloadAsync(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return;
            }

            var operation = SceneManager.UnloadSceneAsync(scene);
            if (operation == null)
            {
                throw new SceneLoadException($"Failed to begin unloading builtin scene '{scene.name}'.");
            }

            await AwaitOperationAsync(operation, progress: null, CancellationToken.None);
        }

        private static async ValueTask AwaitOperationAsync(
            AsyncOperation operation,
            IProgress<float>? progress,
            CancellationToken cancellationToken
        )
        {
            if (operation.isDone)
            {
                ReportProgressSafe(progress, operation.progress);
                return;
            }

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnCompleted(AsyncOperation _) => tcs.TrySetResult(true);
            operation.completed += OnCompleted;
            using var pollCts = progress is not null ? new CancellationTokenSource() : null;
            try
            {
                if (operation.isDone)
                {
                    tcs.TrySetResult(true);
                }

                if (progress is not null)
                {
                    _ = PollProgressAsync(operation, progress, pollCts!.Token);
                }

                if (!cancellationToken.CanBeCanceled)
                {
                    await tcs.Task;
                    ReportProgressSafe(progress, operation.progress);
                    return;
                }

                var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var registration = cancellationToken.Register(
                    static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                    cancelTcs
                );

                var winner = await Task.WhenAny(tcs.Task, cancelTcs.Task);
                if (ReferenceEquals(winner, cancelTcs.Task))
                {
                    throw new OperationCanceledException(cancellationToken);
                }

                await tcs.Task;
                ReportProgressSafe(progress, operation.progress);
            }
            finally
            {
                pollCts?.Cancel();
                operation.completed -= OnCompleted;
            }
        }

        private static async Task PollProgressAsync(
            AsyncOperation operation,
            IProgress<float> progress,
            CancellationToken cancellationToken
        )
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested && !operation.isDone)
                {
                    ReportProgressSafe(progress, operation.progress);
                    await Awaitable.NextFrameAsync(cancellationToken);
                }

                if (!cancellationToken.IsCancellationRequested)
                {
                    ReportProgressSafe(progress, operation.progress);
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        private static void ReportProgressSafe(IProgress<float>? progress, float value)
        {
            if (progress is null)
                return;

            try
            {
                progress.Report(value);
            }
            catch
            {
                // 進捗報告の例外でロード本体を妨げない
            }
        }
    }
}
