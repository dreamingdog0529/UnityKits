using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine.InputSystem;
using UnityKits.Input.Tests;
using UnityKits.Navigation;

namespace UnityKits.Input.Navigation.Tests
{
    public sealed class InputNavigationExtensionsTests : InputTestFixture
    {
        [Test]
        public void BindBackNavigation_ClosesScreenFirstAndDoesNotPopSceneWhenConsumed()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            var callOrder = new List<string>();
            var screenNav = new FakeScreenNavigator(ct =>
            {
                callOrder.Add("screen");
                return UniTask.FromResult(true);
            });
            var sceneNav = new FakeSceneNavigator(ct =>
            {
                callOrder.Add("scene");
                return UniTask.FromResult(true);
            });

            using var binding = service.BindBackNavigation("UI", "Cancel", screenNav, sceneNav);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);

            Assert.That(callOrder, Is.EqualTo(new[] { "screen" }));
        }

        [Test]
        public void BindBackNavigation_WhenScreenDoesNotConsume_FallsBackToSceneNavigator()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            var callOrder = new List<string>();
            var screenNav = new FakeScreenNavigator(ct =>
            {
                callOrder.Add("screen");
                return UniTask.FromResult(false);
            });
            var sceneNav = new FakeSceneNavigator(ct =>
            {
                callOrder.Add("scene");
                return UniTask.FromResult(true);
            });

            using var binding = service.BindBackNavigation("UI", "Cancel", screenNav, sceneNav);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);

            Assert.That(callOrder, Is.EqualTo(new[] { "screen", "scene" }));
        }

        [Test]
        public void BindBackNavigation_WhileInFlight_IgnoresReentrantPresses()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            var pending = new UniTaskCompletionSource<bool>();
            var screenCalls = 0;
            var sceneCalls = 0;

            var screenNav = new FakeScreenNavigator(_ =>
            {
                screenCalls++;
                return pending.Task;
            });
            var sceneNav = new FakeSceneNavigator(_ =>
            {
                sceneCalls++;
                return UniTask.FromResult(true);
            });

            using var binding = service.BindBackNavigation("UI", "Cancel", screenNav, sceneNav);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);
            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);

            Assert.That(screenCalls, Is.EqualTo(1));
            Assert.That(sceneCalls, Is.EqualTo(0));

            pending.TrySetResult(true);
            Assert.That(sceneCalls, Is.EqualTo(0));
        }

        private sealed class FakeScreenNavigator : IScreenNavigator
        {
            private readonly Func<CancellationToken, UniTask<bool>> _onBack;
            private readonly ReactiveProperty<bool> _isTransitioning = new(false);

            public FakeScreenNavigator(Func<CancellationToken, UniTask<bool>> onBack)
            {
                _onBack = onBack;
            }

            public int Count => 0;
            public bool CanGoBack => false;
            public ScreenRoute? Current => null;
            public IReadOnlyList<ScreenRoute> Stack => Array.Empty<ScreenRoute>();
            public ReadOnlyReactiveProperty<bool> IsTransitioning => _isTransitioning;

            public UniTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default) =>
                UniTask.CompletedTask;

            public UniTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default) =>
                UniTask.CompletedTask;

            public UniTask ResetAsync(ScreenRoute route, CancellationToken cancellationToken = default) =>
                UniTask.CompletedTask;

            public UniTask PopAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;

            public UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default) =>
                UniTask.FromResult(false);

            public UniTask TrimHistoryAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;

            public UniTask CallAsync(ScreenRoute route, CancellationToken cancellationToken = default) =>
                UniTask.CompletedTask;

            public UniTask<ScreenResult<TResult>> CallAsync<TResult>(
                ScreenRoute<TResult> route,
                CancellationToken cancellationToken = default
            ) => UniTask.FromResult(default(ScreenResult<TResult>));

            public UniTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default) =>
                _onBack(cancellationToken);
        }

        private sealed class FakeSceneNavigator : ISceneNavigator
        {
            private readonly Func<CancellationToken, UniTask<bool>> _onBack;
            private readonly ReactiveProperty<bool> _isTransitioning = new(false);
            private readonly ReactiveProperty<float> _progress = new(0f);

            public FakeSceneNavigator(Func<CancellationToken, UniTask<bool>> onBack)
            {
                _onBack = onBack;
            }

            public int Count => 0;
            public bool CanGoBack => false;
            public SceneSource? Current => null;
            public IReadOnlyList<SceneSource> Stack => Array.Empty<SceneSource>();
            public ReadOnlyReactiveProperty<bool> IsTransitioning => _isTransitioning;
            public ReadOnlyReactiveProperty<float> TransitionProgress => _progress;

            public UniTask PushAsync(SceneSource scene, CancellationToken cancellationToken = default) =>
                UniTask.CompletedTask;

            public UniTask PushAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => UniTask.CompletedTask;

            public UniTask ReplaceAsync(SceneSource scene, CancellationToken cancellationToken = default) =>
                UniTask.CompletedTask;

            public UniTask ReplaceAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => UniTask.CompletedTask;

            public UniTask ResetAsync(SceneSource scene, CancellationToken cancellationToken = default) =>
                UniTask.CompletedTask;

            public UniTask ResetAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => UniTask.CompletedTask;

            public UniTask PopAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;

            public UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default) =>
                UniTask.FromResult(false);

            public UniTask TrimHistoryAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;

            public UniTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default) =>
                _onBack(cancellationToken);
        }
    }
}
