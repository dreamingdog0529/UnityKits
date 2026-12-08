using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Navigation.Unity;
using UnityKits.Navigation.VContainer;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests.EditMode.VContainer
{
    public sealed class NavigationVContainerEditModeTests
    {
        private sealed class FakeSceneSource : SceneSource
        {
            public FakeSceneSource(string name) => Name = name;

            public override string Name { get; }
        }

        private sealed class FakeHandle : ISceneHandle
        {
            public FakeHandle(string name) => Name = name;

            public string Name { get; }

            public bool IsUnloaded { get; private set; }

            public SceneHandler? Handler => null;

            public IScreenNavigator? ScreenNavigator => null;

            public IReadOnlyList<IAsyncDisposable> AsyncCleanups => Array.Empty<IAsyncDisposable>();

            public void Activate() { }

            public ValueTask UnloadAsync()
            {
                IsUnloaded = true;
                return default;
            }

            public ValueTask DisposeAsync() => UnloadAsync();
        }

        private sealed class FakeBackend : ISceneBackend
        {
            public ValueTask<ISceneHandle> LoadAsync(
                SceneSource source,
                SceneLoadRequest request,
                IProgress<float>? progress = null,
                CancellationToken cancellationToken = default
            ) => new(new FakeHandle(source.Name));
        }

        private sealed class SampleRoute : ScreenRoute { }

        private sealed class SampleScreen : Screen<SampleRoute> { }

        private sealed class SampleScreenScope : ScreenLifetimeScope<SampleRoute, SampleScreen> { }

        private sealed class ThrowingScreenScope : ScreenLifetimeScope<SampleRoute, SampleScreen>
        {
            protected override void ConfigureScreen(IContainerBuilder builder)
            {
                throw new InvalidOperationException("scope configure failed");
            }
        }

        [Test]
        public void RegisterNavigation_ResolvesSceneNavigator_AndValidatesArguments()
        {
            var builder = new ContainerBuilder();
            Assert.Throws<ArgumentNullException>(() =>
                ((IContainerBuilder)null!).RegisterNavigation(new FakeBackend())
            );
            Assert.Throws<ArgumentNullException>(() => builder.RegisterNavigation((ISceneBackend)null!));
            Assert.Throws<ArgumentNullException>(() => builder.RegisterNavigation((LifetimeScope)null!));

            builder.RegisterNavigation(new FakeBackend());
            using var container = builder.Build();

            var nav = container.Resolve<ISceneNavigator>();
            Assert.That(nav, Is.Not.Null);
            nav.PushAsync(new FakeSceneSource("Boot")).AsTask().GetAwaiter().GetResult();
            Assert.That(nav.Current?.Name, Is.EqualTo("Boot"));
        }

        [Test]
        public void ScreenLifetimeScope_FromScope_CreatesAndDestroysClone()
        {
            Assert.Throws<ArgumentNullException>(() => ScreenRegistrationVContainerExtensions.FromScope(null!));

            var templateGo = new GameObject("TemplateScreen");
            templateGo.SetActive(false);
            var template = templateGo.AddComponent<SampleScreenScope>();
            try
            {
                var nav = ScreenNavigator.Create().AddScope(template).Build();
                nav.PushAsync(new SampleRoute()).AsTask().GetAwaiter().GetResult();
                Assert.That(nav.Count, Is.EqualTo(1));
                nav.DisposeAsync().AsTask().GetAwaiter().GetResult();
                Assert.That(nav.Count, Is.EqualTo(0));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(templateGo);
            }
        }

        [Test]
        public void ScreenLifetimeScope_BuildFailure_DestroysCloneWithoutLeak()
        {
            var templateGo = new GameObject("ThrowingTemplateScreen");
            templateGo.SetActive(false);
            var template = templateGo.AddComponent<ThrowingScreenScope>();
            var beforeCount = UnityEngine
                .Object.FindObjectsByType<ThrowingScreenScope>(FindObjectsInactive.Include)
                .Length;
            try
            {
                var nav = ScreenNavigator.Create().AddScope(template).Build();
                try
                {
                    Assert.Throws<InvalidOperationException>(() =>
                        nav.PushAsync(new SampleRoute()).AsTask().GetAwaiter().GetResult()
                    );
                    var afterCount = UnityEngine
                        .Object.FindObjectsByType<ThrowingScreenScope>(FindObjectsInactive.Include)
                        .Length;
                    Assert.That(afterCount, Is.EqualTo(beforeCount));
                }
                finally
                {
                    nav.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(templateGo);
            }
        }

        [Test]
        public void VContainerSceneBackend_GuardsNullNonUnityAndPreCanceled()
        {
            var backend = new VContainerSceneBackend();
            Assert.ThrowsAsync<ArgumentNullException>(async () => await backend.LoadAsync(null!, default));
            Assert.ThrowsAsync<ArgumentException>(async () =>
                await backend.LoadAsync(new FakeSceneSource("NonUnity"), default)
            );

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await backend.LoadAsync(
                    UnitySceneSource.FromPath("Assets/Scenes/Missing.unity"),
                    default,
                    cancellationToken: cts.Token
                )
            );
        }
    }
}
