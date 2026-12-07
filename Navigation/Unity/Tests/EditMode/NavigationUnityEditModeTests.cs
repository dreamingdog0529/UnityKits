using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityKits.Debug;
using UnityKits.Navigation.Addressables;
using UnityKits.Navigation.Debug;
using UnityKits.Navigation.Unity;
using UnityKits.Navigation.VContainer;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests
{
    public sealed class NavigationUnityEditModeTests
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

        [Test]
        public void BuiltinSceneSource_ValidationAndEquality()
        {
            Assert.Throws<ArgumentNullException>(() => new BuiltinSceneSource(null!));
            Assert.Throws<ArgumentException>(() => new BuiltinSceneSource("  "));

            var a1 = UnitySceneSource.FromPath("Assets/Scenes/TestSceneA.unity");
            var a2 = new BuiltinSceneSource("Assets/Scenes/TestSceneA.unity");
            var b = UnitySceneSource.FromPath("Assets/Scenes/TestSceneB.unity");

            Assert.That(a1.Name, Is.EqualTo("TestSceneA"));
            Assert.That(a1, Is.EqualTo(a2));
            Assert.That(a1.GetHashCode(), Is.EqualTo(a2.GetHashCode()));
            Assert.That(a1, Is.Not.EqualTo(b));
        }

        [Test]
        public void AddressableSceneSource_ValidationAndEquality()
        {
            Assert.Throws<ArgumentNullException>(() => new AddressableSceneSource((string)null!));
            Assert.Throws<ArgumentException>(() => new AddressableSceneSource(""));
            Assert.Throws<ArgumentNullException>(() => new AddressableSceneSource((AssetReference)null!));

            var s1 = AddressableSceneSource.FromAddress("scenes/title");
            var s2 = new AddressableSceneSource("scenes/title");
            var s3 = AddressableSceneSource.FromAddress("scenes/game");

            Assert.That(s1.Name, Is.EqualTo("scenes/title"));
            Assert.That(s1, Is.EqualTo(s2));
            Assert.That(s1.GetHashCode(), Is.EqualTo(s2.GetHashCode()));
            Assert.That(s1, Is.Not.EqualTo(s3));
        }

        [Test]
        public void GameObjectScreenPresentation_ControlsActiveAndBlocker()
        {
            var root = new GameObject("ScreenRoot");
            var blocker = new GameObject("InputBlocker");
            try
            {
                root.SetActive(false);
                blocker.SetActive(false);

                var presentation = new GameObjectScreenPresentation(root, blocker);
                presentation.ShowAsync().GetAwaiter().GetResult();
                Assert.That(root.activeSelf, Is.True);

                presentation.SetInputBlocked(true);
                Assert.That(blocker.activeSelf, Is.True);

                presentation.SetInputBlocked(false);
                Assert.That(blocker.activeSelf, Is.False);

                presentation.HideAsync().GetAwaiter().GetResult();
                Assert.That(root.activeSelf, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(blocker);
            }
        }

        [Test]
        public void DebugAdapter_BindsSceneAndScreenNavigatorsToDebugHub()
        {
            var hub = new DebugHub();
            using var sceneNav = new SceneNavigator(new FakeBackend());
            sceneNav.PushAsync(new FakeSceneSource("Title")).GetAwaiter().GetResult();
            sceneNav.PushAsync(new FakeSceneSource("Game")).GetAwaiter().GetResult();

            var screenNav = ScreenNavigator.Create().Add<SampleRoute>(() => new SampleScreen()).Build();
            screenNav.PushAsync(new SampleRoute()).GetAwaiter().GetResult();

            using (sceneNav.BindDebug(hub))
            using (screenNav.BindDebug(hub))
            {
                var snapshot = hub.CaptureSnapshot();
                DebugSectionSnapshot? navSection = null;
                DebugSectionSnapshot? screenSection = null;
                foreach (var s in snapshot.Sections)
                {
                    if (s.Name == "navigation")
                        navSection = s;
                    if (s.Name == "navigation.screens")
                        screenSection = s;
                }

                Assert.That(navSection, Is.Not.Null);
                Assert.That(screenSection, Is.Not.Null);
                Assert.That(navSection!.Data!.Value.GetProperty("count").GetInt32(), Is.EqualTo(2));
                Assert.That(navSection.Data!.Value.GetProperty("currentScene").GetString(), Is.EqualTo("Game"));
                Assert.That(screenSection!.Data!.Value.GetProperty("count").GetInt32(), Is.EqualTo(1));

                var result = hub.Invoke("navigation.back");
                Assert.That(result.IsSuccess, Is.True);
                Assert.That(sceneNav.Current?.Name, Is.EqualTo("Title"));
            }

            Assert.That(hub.CaptureSnapshot().Sections.Count, Is.EqualTo(0));
            screenNav.DisposeAsync().GetAwaiter().GetResult();
        }

        [Test]
        public void VContainer_RegisterNavigation_ResolvesSceneNavigator()
        {
            var builder = new ContainerBuilder();
            builder.RegisterNavigation(new FakeBackend());
            using var container = builder.Build();

            var nav = container.Resolve<ISceneNavigator>();
            Assert.That(nav, Is.Not.Null);
            nav.PushAsync(new FakeSceneSource("Boot")).GetAwaiter().GetResult();
            Assert.That(nav.Current?.Name, Is.EqualTo("Boot"));
        }

        [Test]
        public void ScreenLifetimeScope_FromScope_CreatesAndDestroysClone()
        {
            var templateGo = new GameObject("TemplateScreen");
            templateGo.SetActive(false);
            var template = templateGo.AddComponent<SampleScreenScope>();
            try
            {
                var nav = ScreenNavigator.Create().AddScope(template).Build();
                nav.PushAsync(new SampleRoute()).GetAwaiter().GetResult();
                Assert.That(nav.Count, Is.EqualTo(1));
                nav.DisposeAsync().GetAwaiter().GetResult();
                Assert.That(nav.Count, Is.EqualTo(0));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(templateGo);
            }
        }
    }
}
