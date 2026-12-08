using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;
using UnityKits.Navigation.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.VContainer
{
    public sealed class VContainerSceneBackend : ISceneBackend
    {
        private readonly LifetimeScope? _parentScope;
        private readonly SceneScopeGate _scopeGate;

        public VContainerSceneBackend(LifetimeScope? parentScope = null)
            : this(parentScope, SceneScopeGate.Shared) { }

        internal VContainerSceneBackend(LifetimeScope? parentScope, SceneScopeGate scopeGate)
        {
            _parentScope = parentScope;
            _scopeGate = scopeGate ?? throw new ArgumentNullException(nameof(scopeGate));
        }

        public ValueTask<ISceneHandle> LoadAsync(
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
                    $"Scene source '{source.GetType().Name}' must derive from {nameof(UnitySceneSource)} to be loaded by {nameof(VContainerSceneBackend)}.",
                    nameof(source)
                );
            }

            var needsGate = _parentScope != null || request.HasArgument;
            return needsGate
                ? LoadWithScopeGateAsync(unitySource, request, progress, cancellationToken)
                : LoadWithoutScopeGateAsync(unitySource, request, progress, cancellationToken);
        }

        private async ValueTask<ISceneHandle> LoadWithScopeGateAsync(
            UnitySceneSource source,
            SceneLoadRequest request,
            IProgress<float>? progress,
            CancellationToken cancellationToken
        )
        {
            await _scopeGate.WaitAsync(cancellationToken);

            IDisposable? parentToken = null;
            IDisposable? installerToken = null;
            ValueTask<UnitySceneHandle> loadTask;
            try
            {
                if (_parentScope != null)
                {
                    parentToken = LifetimeScope.EnqueueParent(_parentScope);
                }

                if (request.HasArgument && request.Argument is not null)
                {
                    var argType = request.ArgumentType ?? request.Argument.GetType();
                    var argValue = request.Argument;
                    installerToken = LifetimeScope.Enqueue(builder => builder.RegisterInstance(argValue).As(argType));
                }

                var localPhysics = UnitySceneSource.ToLocalPhysicsMode(request.Options.PhysicsMode);
                loadTask = source.LoadUnityAsync(
                    localPhysics,
                    request.Options.Priority,
                    progress,
                    CancellationToken.None
                );
            }
            catch
            {
                ReleaseScopeResources(installerToken, parentToken, _scopeGate);
                throw;
            }

            void ReleaseResources() => ReleaseScopeResources(installerToken, parentToken, _scopeGate);

            var handle = await UnitySceneLoader.AwaitWithCancellationSafetyAsync(
                loadTask,
                ReleaseResources,
                cancellationToken
            );
            return handle.WithContentResolver(ResolveSceneScope);
        }

        private static void ReleaseScopeResources(
            IDisposable? installerToken,
            IDisposable? parentToken,
            SceneScopeGate scopeGate
        )
        {
            try
            {
                try
                {
                    installerToken?.Dispose();
                }
                finally
                {
                    parentToken?.Dispose();
                }
            }
            finally
            {
                scopeGate.Release();
            }
        }

        private static async ValueTask<ISceneHandle> LoadWithoutScopeGateAsync(
            UnitySceneSource source,
            SceneLoadRequest request,
            IProgress<float>? progress,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            var localPhysics = UnitySceneSource.ToLocalPhysicsMode(request.Options.PhysicsMode);
            var loadTask = source.LoadUnityAsync(
                localPhysics,
                request.Options.Priority,
                progress,
                CancellationToken.None
            );
            var handle = await UnitySceneLoader.AwaitWithCancellationSafetyAsync(
                loadTask,
                onFinished: null,
                cancellationToken
            );
            return handle.WithContentResolver(ResolveSceneScope);
        }

        private static IUnitySceneContent? ResolveSceneScope(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

            foreach (var root in scene.GetRootGameObjects())
            {
                var scope = root.GetComponentInChildren<SceneLifetimeScope>(true);
                if (scope != null && scope.Container is not null)
                    return scope;
            }

            return null;
        }
    }
}
