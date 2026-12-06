using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation
{
    public sealed class BuiltinSceneSource : SceneSource, IEquatable<BuiltinSceneSource>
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

        protected internal override async UniTask<SceneHandle> LoadCoreAsync(LocalPhysicsMode localPhysicsMode, int? priority, IProgress<float>? progress, CancellationToken cancellationToken)
        {
            var buildIndex = SceneUtility.GetBuildIndexByScenePath(ScenePath);
            if (buildIndex < 0)
            {
                throw new SceneLoadException($"Failed to begin loading builtin scene '{ScenePath}'. Is it registered in Build Settings?");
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
                    throw new SceneLoadException($"Failed to begin loading builtin scene '{ScenePath}'. Is it registered in Build Settings?");
                }

                if (priority.HasValue)
                {
                    operation.priority = priority.Value;
                }

                ReportProgressWhileLoadingAsync(operation, progress).Forget();
                await operation.ToUniTask(cancellationToken: cancellationToken);
            }
            finally
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }

            if (!loaded.IsValid())
            {
                throw new SceneLoadException($"Builtin scene '{ScenePath}' finished loading but could not be captured.");
            }

            return new SceneHandle(loaded, () => UnloadAsync(loaded));
        }

        public bool Equals(BuiltinSceneSource? other) => other is not null && string.Equals(ScenePath, other.ScenePath, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is BuiltinSceneSource other && Equals(other);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ScenePath);

        public override string ToString() => $"Builtin({ScenePath})";

        private static async UniTask UnloadAsync(Scene scene)
        {
            var operation = SceneManager.UnloadSceneAsync(scene);
            if (operation == null)
            {
                throw new SceneLoadException($"Failed to begin unloading builtin scene '{scene.name}'.");
            }

            await operation.ToUniTask();
        }

        private static async UniTaskVoid ReportProgressWhileLoadingAsync(AsyncOperation operation, IProgress<float>? progress)
        {
            if (progress is null)
                return;

            try
            {
                while (!operation.isDone)
                {
                    progress.Report(operation.progress);
                    await UniTask.Yield();
                }

                progress.Report(operation.progress);
            }
            catch
            {
                // 進捗報告の例外でロード本体を妨げない
            }
        }
    }
}
