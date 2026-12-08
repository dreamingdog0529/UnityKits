using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug;
using UnityKits.Navigation.Debug;

namespace UnityKits.Navigation.Tests.EditMode.Debug
{
    public sealed class NavigationDebugEditModeTests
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

        [Test]
        public void BindDebug_BindsSceneAndScreenNavigators_TrimsNamesAndUnbindsOnDispose()
        {
            var hub = new DebugHub();
            using var sceneNav = new SceneNavigator(new FakeBackend());
            sceneNav.PushAsync(new FakeSceneSource("Title")).AsTask().GetAwaiter().GetResult();
            sceneNav.PushAsync(new FakeSceneSource("Game")).AsTask().GetAwaiter().GetResult();

            var screenNav = ScreenNavigator.Create().Add<SampleRoute>(() => new SampleScreen()).Build();
            try
            {
                screenNav.PushAsync(new SampleRoute()).AsTask().GetAwaiter().GetResult();

                using (sceneNav.BindDebug(hub, "  nav.scene  ", "  nav.scene  "))
                using (screenNav.BindDebug(hub, "  nav.screen  ", "  nav.screen  "))
                {
                    var snapshot = hub.CaptureSnapshot();
                    DebugSectionSnapshot? navSection = null;
                    DebugSectionSnapshot? screenSection = null;
                    foreach (var s in snapshot.Sections)
                    {
                        if (s.Name == "nav.scene")
                            navSection = s;
                        if (s.Name == "nav.screen")
                            screenSection = s;
                    }

                    Assert.That(navSection, Is.Not.Null);
                    Assert.That(screenSection, Is.Not.Null);
                    Assert.That(navSection!.Data!.Value.GetProperty("count").GetInt32(), Is.EqualTo(2));
                    Assert.That(navSection.Data!.Value.GetProperty("canGoBack").GetBoolean(), Is.True);
                    Assert.That(navSection.Data!.Value.GetProperty("currentScene").GetString(), Is.EqualTo("Game"));
                    Assert.That(navSection.Data!.Value.GetProperty("isTransitioning").GetBoolean(), Is.False);
                    Assert.That(screenSection!.Data!.Value.GetProperty("count").GetInt32(), Is.EqualTo(1));
                    Assert.That(screenSection.Data!.Value.GetProperty("canGoBack").GetBoolean(), Is.False);
                    Assert.That(
                        screenSection.Data!.Value.GetProperty("currentScreen").GetString(),
                        Is.EqualTo(nameof(SampleRoute))
                    );

                    var result = hub.Invoke("nav.scene.back");
                    Assert.That(result.IsSuccess, Is.True);
                    Assert.That(sceneNav.Current?.Name, Is.EqualTo("Title"));
                }

                Assert.That(hub.CaptureSnapshot().Sections.Count, Is.EqualTo(0));
            }
            finally
            {
                screenNav.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        [Test]
        public void BindDebug_ValidatesArguments_AndAbsorbsDisposedNavigatorErrorsOnButtonInvoke()
        {
            var hub = new DebugHub();
            var sceneNav = new SceneNavigator(new FakeBackend());
            var screenNav = ScreenNavigator.Create().Build();

            Assert.Throws<ArgumentNullException>(() => ((ISceneNavigator)null!).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => sceneNav.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => sceneNav.BindDebug(hub, "  "));
            Assert.Throws<ArgumentException>(() => sceneNav.BindDebug(hub, "nav", "  "));

            Assert.Throws<ArgumentNullException>(() => ((IScreenNavigator)null!).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => screenNav.BindDebug(null!));
            Assert.Throws<ArgumentException>(() => screenNav.BindDebug(hub, ""));
            Assert.Throws<ArgumentException>(() => screenNav.BindDebug(hub, "nav", ""));

            using var binding = sceneNav.BindDebug(hub);
            sceneNav.Dispose();
            var invokeResult = hub.Invoke("navigation.back");
            Assert.That(invokeResult.IsSuccess, Is.True);

            screenNav.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
