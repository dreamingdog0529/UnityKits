using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace SceneScope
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
                throw new ArgumentException(
                    "The value cannot be an empty string.",
                    nameof(address)
                );
            _key = address;
        }

        internal override async UniTask<ILoadedScene> LoadAsync(
            CancellationToken cancellationToken,
            IProgress<float> progress
        )
        {
            var handle = Addressables.LoadSceneAsync(
                _key,
                LoadSceneMode.Additive,
                activateOnLoad: true
            );
            ReportProgressWhileLoadingAsync(handle, progress).Forget();
            SceneInstance instance;
            try
            {
                instance = await handle.ToUniTask(cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                // Release でハンドルが無効になると Status を読むこと自体が失敗するので、
                // 解放する前に確認します。
                bool failed = handle.Status == AsyncOperationStatus.Failed;

                // 失敗の経路でもキャンセルの経路でも AddressableLoadedScene は作られないので、
                // UnloadAsync にはたどり着きません。ここで明示的に解放します。
                Addressables.Release(handle);

                if (failed)
                {
                    throw new SceneLoadException($"Failed to load addressable scene '{_key}'.", ex);
                }

                throw;
            }

            return new AddressableLoadedScene(handle, instance);
        }

        public override string ToString() => $"Addressable({_key})";

        static async UniTaskVoid ReportProgressWhileLoadingAsync(
            AsyncOperationHandle<SceneInstance> handle,
            IProgress<float> progress
        )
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
                // 進捗の報告がロードに影響してはいけません。
            }
        }
    }
}
