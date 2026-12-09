using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Navigation
{
    public interface ISceneNavigator
    {
        int Count { get; }

        bool CanGoBack { get; }

        SceneSource? Current { get; }

        IReadOnlyList<SceneSource> Stack { get; }

        bool IsTransitioning { get; }

        float TransitionProgress { get; }

        event Action<bool>? IsTransitioningChanged;

        event Action<float>? TransitionProgressChanged;

        event Action<IReadOnlyList<SceneSource>>? StackChanged;

        event Action<SceneTransitionEvent>? TransitionCompleted;

        ValueTask PushAsync(SceneSource scene, CancellationToken cancellationToken = default);

        ValueTask PushAsync<TArg>(SceneSource scene, TArg argument, CancellationToken cancellationToken = default)
            where TArg : notnull;

        ValueTask PushAsync(SceneSource scene, SceneLoadRequest request, CancellationToken cancellationToken = default);

        ValueTask ReplaceAsync(SceneSource scene, CancellationToken cancellationToken = default);

        ValueTask ReplaceAsync<TArg>(SceneSource scene, TArg argument, CancellationToken cancellationToken = default)
            where TArg : notnull;

        ValueTask ReplaceAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken = default
        );

        ValueTask ResetAsync(SceneSource scene, CancellationToken cancellationToken = default);

        ValueTask ResetAsync<TArg>(SceneSource scene, TArg argument, CancellationToken cancellationToken = default)
            where TArg : notnull;

        ValueTask ResetAsync(
            SceneSource scene,
            SceneLoadRequest request,
            CancellationToken cancellationToken = default
        );

        ValueTask PopAsync(CancellationToken cancellationToken = default);

        ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        ValueTask PopToAsync(SceneSource scene, CancellationToken cancellationToken = default);

        ValueTask<bool> TryPopToAsync(SceneSource scene, CancellationToken cancellationToken = default);

        ValueTask TrimHistoryAsync(CancellationToken cancellationToken = default);

        ValueTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default);
    }

    public readonly struct SceneTransitionRequest
    {
        private readonly ISceneNavigator _navigator;
        private readonly SceneSource _scene;
        private readonly SceneLoadOptions _options;
        private readonly object? _argument;
        private readonly Type? _argumentType;

        internal SceneTransitionRequest(
            ISceneNavigator navigator,
            SceneSource scene,
            SceneLoadOptions options,
            object? argument,
            Type? argumentType
        )
        {
            _navigator = navigator;
            _scene = scene;
            _options = options;
            _argument = argument;
            _argumentType = argumentType;
        }

        public SceneTransitionRequest WithArgument<TArg>(TArg argument)
            where TArg : notnull
        {
            EnsureInitialized();
            if (argument is null)
                throw new ArgumentNullException(nameof(argument));

            return new SceneTransitionRequest(_navigator, _scene, _options, argument, typeof(TArg));
        }

        public SceneTransitionRequest WithPhysicsMode(ScenePhysicsMode physicsMode)
        {
            EnsureInitialized();
            return new SceneTransitionRequest(
                _navigator,
                _scene,
                _options.WithPhysicsMode(physicsMode),
                _argument,
                _argumentType
            );
        }

        public SceneTransitionRequest WithPriority(int? priority)
        {
            EnsureInitialized();
            return new SceneTransitionRequest(
                _navigator,
                _scene,
                _options.WithPriority(priority),
                _argument,
                _argumentType
            );
        }

        public SceneTransitionRequest WithOptions(SceneLoadOptions options)
        {
            EnsureInitialized();
            return new SceneTransitionRequest(_navigator, _scene, options, _argument, _argumentType);
        }

        public ValueTask PushAsync(CancellationToken cancellationToken = default)
        {
            EnsureInitialized();
            return _navigator.PushAsync(
                _scene,
                new SceneLoadRequest(_options, _argument, _argumentType),
                cancellationToken
            );
        }

        public ValueTask ReplaceAsync(CancellationToken cancellationToken = default)
        {
            EnsureInitialized();
            return _navigator.ReplaceAsync(
                _scene,
                new SceneLoadRequest(_options, _argument, _argumentType),
                cancellationToken
            );
        }

        public ValueTask ResetAsync(CancellationToken cancellationToken = default)
        {
            EnsureInitialized();
            return _navigator.ResetAsync(
                _scene,
                new SceneLoadRequest(_options, _argument, _argumentType),
                cancellationToken
            );
        }

        private void EnsureInitialized()
        {
            if (_navigator is null || _scene is null)
            {
                throw new InvalidOperationException(
                    "SceneTransitionRequest is not initialized. Create it via ISceneNavigator.To(scene)."
                );
            }
        }
    }

    public static class SceneNavigatorExtensions
    {
        public static SceneTransitionRequest To(this ISceneNavigator navigator, SceneSource scene)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));

            return new SceneTransitionRequest(navigator, scene, default, null, null);
        }
    }
}
