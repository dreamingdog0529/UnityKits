using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation
{
    public readonly struct SceneLoadOptions : IEquatable<SceneLoadOptions>
    {
        public LocalPhysicsMode LocalPhysicsMode { get; init; }

        public int? Priority { get; init; }

        public bool Equals(SceneLoadOptions other) => LocalPhysicsMode == other.LocalPhysicsMode && Priority == other.Priority;

        public override bool Equals(object? obj) => obj is SceneLoadOptions other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(LocalPhysicsMode, Priority);

        public static bool operator ==(SceneLoadOptions left, SceneLoadOptions right) => left.Equals(right);

        public static bool operator !=(SceneLoadOptions left, SceneLoadOptions right) => !left.Equals(right);
    }

    public abstract class SceneReference
    {
        public abstract string Name { get; }

        public static SceneReference FromPath(string scenePath) => new BuiltinSceneReference(scenePath);

        protected internal abstract UniTask<SceneLoadHandle> LoadAsync(IProgress<float>? progress, CancellationToken cancellationToken);

        protected internal virtual UniTask<SceneLoadHandle> LoadAsync(SceneLoadOptions options, IProgress<float>? progress, CancellationToken cancellationToken) => LoadAsync(progress, cancellationToken);
    }

    public readonly struct SceneLoadHandle : IUniTaskAsyncDisposable
    {
        private readonly UnloadState? _unloadState;

        public SceneLoadHandle(Scene scene, Func<UniTask> unloadAsync)
        {
            Scene = scene;
            _unloadState = new UnloadState(unloadAsync ?? throw new ArgumentNullException(nameof(unloadAsync)));
        }

        public Scene Scene { get; }

        public bool IsUnloaded => _unloadState is null || _unloadState.IsUnloaded;

        public UniTask UnloadAsync() => _unloadState is null ? UniTask.CompletedTask : _unloadState.UnloadAsync();

        public UniTask DisposeAsync() => UnloadAsync();

        private sealed class UnloadState
        {
            private const int StateActive = 0;
            private const int StateUnloading = 1;
            private const int StateUnloaded = 2;

            private readonly Func<UniTask> _unloadAsync;
            private int _state = StateActive;

            public UnloadState(Func<UniTask> unloadAsync) => _unloadAsync = unloadAsync;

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
                    // 解放失敗時は再試行できるように状態を戻す
                    Volatile.Write(ref _state, StateActive);
                    throw;
                }
            }
        }
    }
}
