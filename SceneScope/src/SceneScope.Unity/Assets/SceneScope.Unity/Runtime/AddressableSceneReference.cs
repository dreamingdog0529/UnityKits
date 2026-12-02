using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace UnityKits.SceneScope
{
    public sealed class AddressableSceneReference : SceneReference
    {
        readonly object _key;

        public AddressableSceneReference(AssetReference sceneReference)
        {
            if (sceneReference is null)
                throw new ArgumentNullException(nameof(sceneReference));
            _key = sceneReference;
        }

        public AddressableSceneReference(string address)
        {
            if (string.IsNullOrEmpty(address))
                throw new ArgumentException("The value cannot be an empty string.", nameof(address));
            _key = address;
        }

        internal override async UniTask<ILoadedScene> LoadAsync(CancellationToken cancellationToken, IProgress<float> progress)
        {
            var handle = Addressables.LoadSceneAsync(_key, LoadSceneMode.Additive, activateOnLoad: true);
            ReportProgressWhileLoadingAsync(handle, progress).Forget();
            SceneInstance instance;
            try
            {
                instance = await handle.ToUniTask(cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                // ハンドルを解放するとStatusを読めないため、解放前に確認する
                bool failed = handle.Status == AsyncOperationStatus.Failed;

                // 失敗経路とキャンセル経路ではUnloadAsyncへたどり着かないため、ここで明示的に解放する
                Addressables.Release(handle);

                if (failed)
                {
                    throw new SceneLoadException($"Failed to load addressable scene '{_key}'.", ex);
                }

                throw;
            }

            return new LoadedScene(instance.Scene, () => UnloadAsync(handle));
        }

        public override string ToString() => $"Addressable({_key})";

        static async UniTask UnloadAsync(AsyncOperationHandle<SceneInstance> handle)
        {
            await Addressables.UnloadSceneAsync(handle, autoReleaseHandle: true).ToUniTask();
        }

        static async UniTaskVoid ReportProgressWhileLoadingAsync(AsyncOperationHandle<SceneInstance> handle, IProgress<float> progress)
        {
            if (progress is null)
                return;
            try
            {
                while (!handle.IsDone)
                {
                    progress.Report(handle.PercentComplete);
                    await UniTask.Yield();
                }

                progress.Report(handle.PercentComplete);
            }
            catch
            {
                // 進捗の報告がロードに影響しないようにする
            }
        }
    }
}
