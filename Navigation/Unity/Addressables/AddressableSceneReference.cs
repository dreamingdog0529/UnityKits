using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation.Addressables
{
    public sealed class AddressableSceneReference : SceneReference, IEquatable<AddressableSceneReference>
    {
        private readonly object _key;
        private readonly string? _address;
        private readonly AssetReference? _assetReference;

        public AddressableSceneReference(AssetReference sceneReference)
        {
            if (sceneReference is null)
                throw new ArgumentNullException(nameof(sceneReference));

            _key = sceneReference;
            _assetReference = sceneReference;
            var runtimeKey = sceneReference.RuntimeKey?.ToString();
            Name = !string.IsNullOrEmpty(runtimeKey) ? runtimeKey : sceneReference.AssetGUID;
        }

        public AddressableSceneReference(string address)
        {
            if (address is null)
                throw new ArgumentNullException(nameof(address));
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("The address cannot be empty or whitespace.", nameof(address));

            _key = address;
            _address = address;
            Name = address;
        }

        private const int DefaultLoadPriority = 100;

        public override string Name { get; }

        protected override UniTask<SceneLoadHandle> LoadAsync(IProgress<float>? progress, CancellationToken cancellationToken) => LoadAsync(default, progress, cancellationToken);

        protected override async UniTask<SceneLoadHandle> LoadAsync(SceneLoadOptions options, IProgress<float>? progress, CancellationToken cancellationToken)
        {
            var parameters = new LoadSceneParameters(LoadSceneMode.Additive, options.LocalPhysicsMode);
            var priority = options.Priority ?? DefaultLoadPriority;
            var handle = UnityEngine.AddressableAssets.Addressables.LoadSceneAsync(_key, parameters, activateOnLoad: true, priority: priority);
            ReportProgressWhileLoadingAsync(handle, progress).Forget();
            SceneInstance instance;
            try
            {
                instance = await handle.ToUniTask(cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                // ハンドルを解放するとStatusを読めないため、解放前に確認する
                var failed = handle.Status == AsyncOperationStatus.Failed;

                // 失敗経路とキャンセル経路ではUnloadAsyncへたどり着かないため、ここで明示的に解放する
                UnityEngine.AddressableAssets.Addressables.Release(handle);

                if (failed)
                {
                    throw new SceneLoadException($"Failed to load addressable scene '{Name}'.", ex);
                }

                throw;
            }

            return new SceneLoadHandle(instance.Scene, () => UnloadAsync(handle));
        }

        public bool Equals(AddressableSceneReference? other)
        {
            if (other is null)
                return false;
            if (ReferenceEquals(this, other))
                return true;

            if (_address is not null || other._address is not null)
            {
                return string.Equals(_address, other._address, StringComparison.Ordinal);
            }

            return _assetReference is not null && other._assetReference is not null && string.Equals(_assetReference.AssetGUID, other._assetReference.AssetGUID, StringComparison.Ordinal) && string.Equals(_assetReference.SubObjectName, other._assetReference.SubObjectName, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj) => obj is AddressableSceneReference other && Equals(other);

        public override int GetHashCode()
        {
            if (_address is not null)
                return StringComparer.Ordinal.GetHashCode(_address);

            if (_assetReference is not null)
                return HashCode.Combine(StringComparer.Ordinal.GetHashCode(_assetReference.AssetGUID ?? string.Empty), StringComparer.Ordinal.GetHashCode(_assetReference.SubObjectName ?? string.Empty));

            return 0;
        }

        public override string ToString() => $"Addressable({Name})";

        private static async UniTask UnloadAsync(AsyncOperationHandle<SceneInstance> handle)
        {
            await UnityEngine.AddressableAssets.Addressables.UnloadSceneAsync(handle, autoReleaseHandle: true).ToUniTask();
        }

        private static async UniTaskVoid ReportProgressWhileLoadingAsync(AsyncOperationHandle<SceneInstance> handle, IProgress<float>? progress)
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
