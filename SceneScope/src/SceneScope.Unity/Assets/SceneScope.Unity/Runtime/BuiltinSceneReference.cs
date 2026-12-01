using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    /// <summary>
    /// Build Settings に登録されたシーンを、プロジェクト内のパス（例:
    /// <c>Assets/Scenes/Title.unity</c>）で指す参照です。シーン名ではなくパスで
    /// 識別するので、別フォルダーにある同名のシーンも区別できます。
    /// </summary>
    public sealed class BuiltinSceneReference : SceneReference
    {
        readonly string _scenePath;

        public BuiltinSceneReference(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath))
                throw new ArgumentException(
                    "The value cannot be an empty string.",
                    nameof(scenePath)
                );
            _scenePath = scenePath;
        }

        public string ScenePath => _scenePath;

        internal override async UniTask<ILoadedScene> LoadAsync(
            CancellationToken cancellationToken,
            IProgress<float> progress
        )
        {
            var buildIndex = SceneUtility.GetBuildIndexByScenePath(_scenePath);
            if (buildIndex < 0)
            {
                throw new SceneLoadException(
                    $"Failed to begin loading builtin scene '{_scenePath}'. Is it registered in Build Settings?"
                );
            }

            // 同じパスのシーンが複数ロードされていると、SceneManager の検索では
            // どれのことか区別できないので、代わりに sceneLoaded イベントで、この読み込みが
            // 完了した Scene そのものをつかまえます。
            // このクロージャで loaded / _scenePath をつかまえるのは避けられない手間です。
            // sceneLoaded の形（Action<Scene, LoadSceneMode>）は決まっていて、ローカルの状態を
            // 渡す別の方法がないためです（変えられません）。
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
                var operation = SceneManager.LoadSceneAsync(buildIndex, LoadSceneMode.Additive);
                if (operation == null)
                {
                    throw new SceneLoadException(
                        $"Failed to begin loading builtin scene '{_scenePath}'. Is it registered in Build Settings?"
                    );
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
                throw new SceneLoadException(
                    $"Builtin scene '{_scenePath}' finished loading but could not be captured."
                );
            }

            return new BuiltinLoadedScene(loaded);
        }

        public override string ToString() => $"Builtin({_scenePath})";

        static async UniTaskVoid ReportProgressWhileLoadingAsync(
            AsyncOperation operation,
            IProgress<float> progress
        )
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
                // 進捗の報告がロードに影響してはいけません。
            }
        }
    }
}
