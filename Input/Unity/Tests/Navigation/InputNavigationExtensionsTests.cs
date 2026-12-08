using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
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
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            var callOrder = new List<string>();
            var screenNav = new FakeScreenNavigator(ct =>
            {
                callOrder.Add("screen");
                return new ValueTask<bool>(true);
            });
            var sceneNav = new FakeSceneNavigator(ct =>
            {
                callOrder.Add("scene");
                return new ValueTask<bool>(true);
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
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            var callOrder = new List<string>();
            var screenNav = new FakeScreenNavigator(ct =>
            {
                callOrder.Add("screen");
                return new ValueTask<bool>(false);
            });
            var sceneNav = new FakeSceneNavigator(ct =>
            {
                callOrder.Add("scene");
                return new ValueTask<bool>(true);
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
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            var pending = new TaskCompletionSource<bool>();
            var screenCalls = 0;
            var sceneCalls = 0;

            var screenNav = new FakeScreenNavigator(_ =>
            {
                screenCalls++;
                return new ValueTask<bool>(pending.Task);
            });
            var sceneNav = new FakeSceneNavigator(_ =>
            {
                sceneCalls++;
                return new ValueTask<bool>(true);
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

        [Test]
        public void BindBackNavigation_WhenHandlerThrows_InvokesOnErrorAndIgnoresCancellation()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            Exception? captured = null;
            var throwCanceled = false;
            var sceneNav = new FakeSceneNavigator(_ =>
            {
                if (throwCanceled)
                    throw new OperationCanceledException();
                throw new InvalidOperationException("nav boom");
            });

            using var binding = service.BindBackNavigation("UI", "Cancel", sceneNav, onError: ex => captured = ex);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);
            Assert.That(captured, Is.TypeOf<InvalidOperationException>());

            captured = null;
            throwCanceled = true;
            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);
            Assert.That(captured, Is.Null);
        }

        [Test]
        public void BindBackNavigation_Dispose_CancelsInFlightAndIgnoresSubsequentInput()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            CancellationToken observedToken = default;
            var calls = 0;
            var pending = new TaskCompletionSource<bool>();
            var sceneNav = new FakeSceneNavigator(ct =>
            {
                calls++;
                observedToken = ct;
                return new ValueTask<bool>(pending.Task);
            });

            var binding = service.BindBackNavigation("UI", "Cancel", sceneNav);
            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(observedToken.IsCancellationRequested, Is.False);

            binding.Dispose();
            Assert.That(observedToken.IsCancellationRequested, Is.True);
            pending.TrySetCanceled(observedToken);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void BindBackNavigation_NullArguments_ThrowArgumentNullException()
        {
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).Build();
            var screenNav = new FakeScreenNavigator(_ => new ValueTask<bool>(true));
            var sceneNav = new FakeSceneNavigator(_ => new ValueTask<bool>(true));

            Assert.Throws<ArgumentNullException>(() =>
                InputNavigationExtensions.BindBackNavigation(null!, "UI", "Cancel", sceneNav)
            );
            Assert.Throws<ArgumentNullException>(() =>
                InputNavigationExtensions.BindBackNavigation(null!, "UI", "Cancel", screenNav, sceneNav)
            );
            Assert.Throws<ArgumentNullException>(() =>
                service.BindBackNavigation("UI", "Cancel", (ISceneNavigator)null!)
            );
            Assert.Throws<ArgumentNullException>(() =>
                service.BindBackNavigation("UI", "Cancel", (IScreenNavigator)null!, sceneNav)
            );
            Assert.Throws<ArgumentNullException>(() => service.BindBackNavigation("UI", "Cancel", screenNav, null!));
        }

        [Test]
        public void BindBackNavigation_WhenScreenIsTransitioning_SuppressesWithoutFallbackToScene()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            var screenCalls = 0;
            var sceneCalls = 0;
            Exception? captured = null;

            var screenNav = new FakeScreenNavigator(_ =>
            {
                screenCalls++;
                throw new InvalidOperationException("transitioning");
            })
            {
                IsTransitioning = true,
            };
            var sceneNav = new FakeSceneNavigator(_ =>
            {
                sceneCalls++;
                return new ValueTask<bool>(true);
            });

            using var binding = service.BindBackNavigation("UI", "Cancel", screenNav, sceneNav, onError: ex =>
                captured = ex
            );

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);

            Assert.That(captured, Is.Null);
            Assert.That(screenCalls, Is.EqualTo(0));
            Assert.That(sceneCalls, Is.EqualTo(0));
        }

        [Test]
        public void BindBackNavigation_WhenSceneIsTransitioning_SuppressesWithoutCallingTryGoBack()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("UI").Build();

            var sceneCalls = 0;
            Exception? captured = null;

            var sceneNav = new FakeSceneNavigator(_ =>
            {
                sceneCalls++;
                throw new InvalidOperationException("transitioning");
            })
            {
                IsTransitioning = true,
            };

            using var binding = service.BindBackNavigation("UI", "Cancel", sceneNav, onError: ex => captured = ex);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);

            Assert.That(captured, Is.Null);
            Assert.That(sceneCalls, Is.EqualTo(0));
        }

        private sealed class FakeScreenNavigator : IScreenNavigator
        {
            private readonly Func<CancellationToken, ValueTask<bool>> _onBack;

            public FakeScreenNavigator(Func<CancellationToken, ValueTask<bool>> onBack)
            {
                _onBack = onBack;
            }

            public int Count => 0;
            public bool CanGoBack => false;
            public ScreenRoute? Current => null;
            public IReadOnlyList<ScreenRoute> Stack => Array.Empty<ScreenRoute>();
            public bool IsTransitioning { get; set; }

            public event Action<bool>? IsTransitioningChanged
            {
                add { }
                remove { }
            }
            public event Action<IReadOnlyList<ScreenRoute>>? StackChanged
            {
                add { }
                remove { }
            }
            public event Action<ScreenTransitionEvent>? TransitionCompleted
            {
                add { }
                remove { }
            }

            public ValueTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default) => default;

            public ValueTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default) => default;

            public ValueTask ResetAsync(ScreenRoute route, CancellationToken cancellationToken = default) => default;

            public ValueTask PopAsync(CancellationToken cancellationToken = default) => default;

            public ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default) => new(false);

            public ValueTask PopToAsync<TRoute>(CancellationToken cancellationToken = default)
                where TRoute : ScreenRoute => default;

            public ValueTask<bool> TryPopToAsync<TRoute>(CancellationToken cancellationToken = default)
                where TRoute : ScreenRoute => new(false);

            public ValueTask ClearAsync(CancellationToken cancellationToken = default) => default;

            public ValueTask TrimHistoryAsync(CancellationToken cancellationToken = default) => default;

            public ValueTask CallAsync(ScreenRoute route, CancellationToken cancellationToken = default) => default;

            public ValueTask<ScreenResult<TResult>> CallAsync<TResult>(
                ScreenRoute<TResult> route,
                CancellationToken cancellationToken = default
            ) => new(default(ScreenResult<TResult>));

            public ValueTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default) =>
                _onBack(cancellationToken);
        }

        private sealed class FakeSceneNavigator : ISceneNavigator
        {
            private readonly Func<CancellationToken, ValueTask<bool>> _onBack;

            public FakeSceneNavigator(Func<CancellationToken, ValueTask<bool>> onBack)
            {
                _onBack = onBack;
            }

            public int Count => 0;
            public bool CanGoBack => false;
            public SceneSource? Current => null;
            public IReadOnlyList<SceneSource> Stack => Array.Empty<SceneSource>();
            public bool IsTransitioning { get; set; }
            public float TransitionProgress => 0f;

            public event Action<bool>? IsTransitioningChanged
            {
                add { }
                remove { }
            }
            public event Action<float>? TransitionProgressChanged
            {
                add { }
                remove { }
            }
            public event Action<IReadOnlyList<SceneSource>>? StackChanged
            {
                add { }
                remove { }
            }
            public event Action<SceneTransitionEvent>? TransitionCompleted
            {
                add { }
                remove { }
            }

            public ValueTask PushAsync(SceneSource scene, CancellationToken cancellationToken = default) => default;

            public ValueTask PushAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => default;

            public ValueTask PushAsync(
                SceneSource scene,
                SceneLoadRequest request,
                CancellationToken cancellationToken = default
            ) => default;

            public ValueTask ReplaceAsync(SceneSource scene, CancellationToken cancellationToken = default) => default;

            public ValueTask ReplaceAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => default;

            public ValueTask ReplaceAsync(
                SceneSource scene,
                SceneLoadRequest request,
                CancellationToken cancellationToken = default
            ) => default;

            public ValueTask ResetAsync(SceneSource scene, CancellationToken cancellationToken = default) => default;

            public ValueTask ResetAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => default;

            public ValueTask ResetAsync(
                SceneSource scene,
                SceneLoadRequest request,
                CancellationToken cancellationToken = default
            ) => default;

            public ValueTask PopAsync(CancellationToken cancellationToken = default) => default;

            public ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default) => new(false);

            public ValueTask PopToAsync(SceneSource scene, CancellationToken cancellationToken = default) => default;

            public ValueTask<bool> TryPopToAsync(SceneSource scene, CancellationToken cancellationToken = default) =>
                new(false);

            public ValueTask TrimHistoryAsync(CancellationToken cancellationToken = default) => default;

            public ValueTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default) =>
                _onBack(cancellationToken);
        }
    }
}
