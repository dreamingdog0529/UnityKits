using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation
{
    public sealed class BuiltinSceneReference : SceneReference, IEquatable<BuiltinSceneReference>
    {
        private readonly string _scenePath;

        public BuiltinSceneReference(string scenePath)
        {
            if (scenePath is null)
                throw new ArgumentNullException(nameof(scenePath));
            if (string.IsNullOrWhiteSpace(scenePath))
                throw new ArgumentException("The scene path cannot be empty or whitespace.", nameof(scenePath));

            _scenePath = scenePath;
            Name = Path.GetFileNameWithoutExtension(scenePath);
        }

        public string ScenePath => _scenePath;

        public override string Name { get; }

        protected internal override UniTask<SceneLoadHandle> LoadAsync(IProgress<float>? progress, CancellationToken cancellationToken) => LoadAsync(default, progress, cancellationToken);

        protected internal override async UniTask<SceneLoadHandle> LoadAsync(SceneLoadOptions options, IProgress<float>? progress, CancellationToken cancellationToken)
        {
            var buildIndex = SceneUtility.GetBuildIndexByScenePath(_scenePath);
            if (buildIndex < 0)
            {
                throw new SceneLoadException($"Failed to begin loading builtin scene '{_scenePath}'. Is it registered in Build Settings?");
            }

            // 同じパスのシーンが複数ロードされているとSceneManagerの検索では区別できないため、sceneLoadedイベントでこの読み込みが完了したSceneをつかむ
            Scene loaded = default;
            void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                if (scene.path == _scenePath)
                {
                    loaded = scene;
                }
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            try
            {
                var parameters = new LoadSceneParameters(LoadSceneMode.Additive, options.LocalPhysicsMode);
                var operation = SceneManager.LoadSceneAsync(buildIndex, parameters);
                if (operation == null)
                {
                    throw new SceneLoadException($"Failed to begin loading builtin scene '{_scenePath}'. Is it registered in Build Settings?");
                }

                if (options.Priority.HasValue)
                {
                    operation.priority = options.Priority.Value;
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
                throw new SceneLoadException($"Builtin scene '{_scenePath}' finished loading but could not be captured.");
            }

            return new SceneLoadHandle(loaded, () => UnloadAsync(loaded));
        }

        public bool Equals(BuiltinSceneReference? other) => other is not null && string.Equals(_scenePath, other._scenePath, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is BuiltinSceneReference other && Equals(other);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(_scenePath);

        public override string ToString() => $"Builtin({_scenePath})";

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
                // 進捗の報告がロードに影響しないようにする
            }
        }
    }
}
