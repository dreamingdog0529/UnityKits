using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.Navigation.Tests.EditMode.R3
{
    public sealed class NavigationR3EditModeTests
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
        public void ObserveCurrent_ReplaysAndCapturesSynchronousTransition()
        {
            using var sceneNav = new SceneNavigator(new FakeBackend());
            var observed = new List<string?>();
            var triggered = false;

            using var sub = sceneNav
                .ObserveCurrent(replayCurrent: true)
                .Subscribe(scene =>
                {
                    observed.Add(scene?.Name);
                    if (!triggered)
                    {
                        triggered = true;
                        sceneNav.PushAsync(new FakeSceneSource("Boot")).AsTask().GetAwaiter().GetResult();
                    }
                });

            Assert.That(observed, Is.EqualTo(new string?[] { null, "Boot" }));
        }

        [Test]
        public void ScreenNavigator_ObserveStackAndCompleted_WorksInUnityEditMode()
        {
            var screenNav = ScreenNavigator.Create().Add<SampleRoute>(() => new SampleScreen()).Build();
            try
            {
                var stackCounts = new List<int>();
                var completed = new List<ScreenTransitionEvent>();

                using var d1 = screenNav.ObserveStack(replayCurrent: true).Subscribe(s => stackCounts.Add(s.Count));
                using var d2 = screenNav.ObserveTransitionCompleted().Subscribe(e => completed.Add(e));

                screenNav.PushAsync(new SampleRoute()).AsTask().GetAwaiter().GetResult();
                Assert.That(stackCounts, Is.EqualTo(new[] { 0, 1 }));
                Assert.That(completed.Count, Is.EqualTo(1));
            }
            finally
            {
                screenNav.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
    }
}
