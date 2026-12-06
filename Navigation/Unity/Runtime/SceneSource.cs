using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    public readonly struct SceneLoadOptions : IEquatable<SceneLoadOptions>
    {
        public LocalPhysicsMode LocalPhysicsMode { get; init; }

        public int? Priority { get; init; }

        public LifetimeScope? ParentScope { get; init; }

        public IInstaller? Installer { get; init; }

        internal bool RequiresScopeGate => ParentScope != null || Installer is not null;

        public bool Equals(SceneLoadOptions other) => LocalPhysicsMode == other.LocalPhysicsMode && Priority == other.Priority && ReferenceEquals(ParentScope, other.ParentScope) && ReferenceEquals(Installer, other.Installer);

        public override bool Equals(object? obj) => obj is SceneLoadOptions other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(LocalPhysicsMode, Priority, ParentScope, Installer);

        public static bool operator ==(SceneLoadOptions left, SceneLoadOptions right) => left.Equals(right);

        public static bool operator !=(SceneLoadOptions left, SceneLoadOptions right) => !left.Equals(right);
    }

    public abstract class SceneSource
    {
        public abstract string Name { get; }

        public static SceneSource FromPath(string scenePath) => new BuiltinSceneSource(scenePath);

        protected internal abstract UniTask<SceneHandle> LoadCoreAsync(LocalPhysicsMode localPhysicsMode, int? priority, IProgress<float>? progress, CancellationToken cancellationToken);
    }

    public sealed class SceneHandle : IUniTaskAsyncDisposable
    {
        private const int StateActive = 0;
        private const int StateUnloading = 1;
        private const int StateUnloaded = 2;

        private readonly Func<UniTask> _unloadAsync;
        private int _state = StateActive;

        public SceneHandle(Scene scene, Func<UniTask> unloadAsync)
        {
            Scene = scene;
            _unloadAsync = unloadAsync ?? throw new ArgumentNullException(nameof(unloadAsync));
        }

        public Scene Scene { get; }

        public bool IsUnloaded => Volatile.Read(ref _state) == StateUnloaded;

        public async UniTask UnloadAsync()
        {
            if (Interlocked.CompareExchange(ref _state, StateUnloading, StateActive) != StateActive)
            {
                return;
            }

            try
            {
                await _unloadAsync();
                Volatile.Write(ref _state, StateUnloaded);
            }
            catch
            {
                Volatile.Write(ref _state, StateActive);
                throw;
            }
        }

        public UniTask DisposeAsync() => UnloadAsync();
    }
}
