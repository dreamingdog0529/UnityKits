using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityKits.Navigation.Unity;

namespace UnityKits.Navigation.Addressables
{
    public sealed class AddressableSceneSource : UnitySceneSource, IEquatable<AddressableSceneSource>
    {
        private const int DefaultLoadPriority = 100;

        private readonly object _key;
        private readonly string? _address;
        private readonly AssetReference? _assetReference;

        public AddressableSceneSource(AssetReference sceneReference)
        {
            if (sceneReference is null)
                throw new ArgumentNullException(nameof(sceneReference));
            if (!sceneReference.RuntimeKeyIsValid() || string.IsNullOrWhiteSpace(sceneReference.AssetGUID))
            {
                throw new ArgumentException(
                    "The scene reference must point to a valid addressable asset.",
                    nameof(sceneReference)
                );
            }

            _key = sceneReference;
            _assetReference = sceneReference;
            var runtimeKey = sceneReference.RuntimeKey?.ToString();
            Name = !string.IsNullOrWhiteSpace(runtimeKey) ? runtimeKey : sceneReference.AssetGUID;
        }

        public AddressableSceneSource(string address)
        {
            if (address is null)
                throw new ArgumentNullException(nameof(address));
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("The address cannot be empty or whitespace.", nameof(address));

            _key = address;
            _address = address;
            Name = address;
        }

        public static AddressableSceneSource FromAddress(string address) => new(address);

        public static AddressableSceneSource FromReference(AssetReference sceneReference) => new(sceneReference);

        public override string Name { get; }

        protected internal override async ValueTask<UnitySceneHandle> LoadUnityAsync(
            LocalPhysicsMode localPhysicsMode,
            int? priority,
            IProgress<float>? progress,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            var parameters = new LoadSceneParameters(LoadSceneMode.Additive, localPhysicsMode);
            var handle = UnityEngine.AddressableAssets.Addressables.LoadSceneAsync(
                _key,
                parameters,
                activateOnLoad: true,
                priority: priority ?? DefaultLoadPriority
            );

            using var pollCts = progress is not null ? new CancellationTokenSource() : null;
            if (progress is not null)
            {
                _ = PollProgressAsync(handle, progress, pollCts!.Token);
            }

            SceneInstance instance;
            try
            {
                instance = await AwaitHandleAsync(handle, cancellationToken);
            }
            catch (Exception ex)
            {
                var failed = handle.IsValid() && handle.Status != AsyncOperationStatus.Succeeded;
                if (handle.IsValid())
                {
                    UnityEngine.AddressableAssets.Addressables.Release(handle);
                }

                if (ex is OperationCanceledException)
                {
                    throw;
                }

                if (failed)
                {
                    throw new SceneLoadException($"Failed to load addressable scene '{Name}'.", ex);
                }

                throw;
            }
            finally
            {
                pollCts?.Cancel();
            }

            if (!handle.IsValid() || handle.Status != AsyncOperationStatus.Succeeded || !instance.Scene.IsValid())
            {
                var cause = handle.IsValid() ? handle.OperationException : null;
                if (handle.IsValid())
                {
                    UnityEngine.AddressableAssets.Addressables.Release(handle);
                }

                throw cause is not null
                    ? new SceneLoadException($"Failed to load addressable scene '{Name}'.", cause)
                    : new SceneLoadException($"Failed to load addressable scene '{Name}'.");
            }

            if (progress is not null)
            {
                try
                {
                    progress.Report(handle.PercentComplete);
                }
                catch { }
            }

            return new UnitySceneHandle(instance.Scene, () => UnloadAsync(handle));
        }

        public bool Equals(AddressableSceneSource? other)
        {
            if (other is null)
                return false;
            if (ReferenceEquals(this, other))
                return true;

            if (_address is not null || other._address is not null)
            {
                return string.Equals(_address, other._address, StringComparison.Ordinal);
            }

            return _assetReference is not null
                && other._assetReference is not null
                && string.Equals(_assetReference.AssetGUID, other._assetReference.AssetGUID, StringComparison.Ordinal)
                && string.Equals(
                    _assetReference.SubObjectName,
                    other._assetReference.SubObjectName,
                    StringComparison.Ordinal
                );
        }

        public override bool Equals(object? obj) => obj is AddressableSceneSource other && Equals(other);

        public override int GetHashCode()
        {
            if (_address is not null)
                return StringComparer.Ordinal.GetHashCode(_address);

            if (_assetReference is not null)
            {
                return HashCode.Combine(
                    StringComparer.Ordinal.GetHashCode(_assetReference.AssetGUID ?? string.Empty),
                    StringComparer.Ordinal.GetHashCode(_assetReference.SubObjectName ?? string.Empty)
                );
            }

            return 0;
        }

        public override string ToString() => $"Addressable({Name})";

        private static async ValueTask<SceneInstance> AwaitHandleAsync(
            AsyncOperationHandle<SceneInstance> handle,
            CancellationToken cancellationToken
        )
        {
            if (!cancellationToken.CanBeCanceled)
            {
                return await handle.Task;
            }

            var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelTcs
            );

            var loadTask = handle.Task;
            var winner = await Task.WhenAny(loadTask, cancelTcs.Task);
            if (ReferenceEquals(winner, cancelTcs.Task))
            {
                ObserveFault(loadTask);
                throw new OperationCanceledException(cancellationToken);
            }

            return await loadTask;
        }

        private static void ObserveFault(Task task)
        {
            _ = task.ContinueWith(
                static t =>
                {
                    _ = t.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }

        private static async ValueTask UnloadAsync(AsyncOperationHandle<SceneInstance> handle)
        {
            if (!handle.IsValid())
            {
                return;
            }

            var unloadHandle = UnityEngine.AddressableAssets.Addressables.UnloadSceneAsync(
                handle,
                autoReleaseHandle: false
            );
            try
            {
                await unloadHandle.Task;
                if (unloadHandle.IsValid() && unloadHandle.Status != AsyncOperationStatus.Succeeded)
                {
                    throw unloadHandle.OperationException is { } ex
                        ? new SceneLoadException("Failed to unload addressable scene.", ex)
                        : new SceneLoadException("Failed to unload addressable scene.");
                }
            }
            finally
            {
                if (unloadHandle.IsValid())
                {
                    UnityEngine.AddressableAssets.Addressables.Release(unloadHandle);
                }
            }
        }

        private static async Task PollProgressAsync(
            AsyncOperationHandle<SceneInstance> handle,
            IProgress<float> progress,
            CancellationToken cancellationToken
        )
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested && handle.IsValid() && !handle.IsDone)
                {
                    progress.Report(handle.PercentComplete);
                    await Awaitable.NextFrameAsync(cancellationToken);
                }

                if (!cancellationToken.IsCancellationRequested && handle.IsValid())
                {
                    progress.Report(handle.PercentComplete);
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }
    }
}
