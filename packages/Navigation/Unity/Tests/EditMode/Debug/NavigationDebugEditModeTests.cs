using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;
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

        private sealed class BlockingBackend : ISceneBackend
        {
            private readonly TaskCompletionSource<ISceneHandle> _pending = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            public bool BlockNext { get; set; }

            public void CompletePending(string name) => _pending.TrySetResult(new FakeHandle(name));

            public ValueTask<ISceneHandle> LoadAsync(
                SceneSource source,
                SceneLoadRequest request,
                IProgress<float>? progress = null,
                CancellationToken cancellationToken = default
            )
            {
                if (BlockNext)
                {
                    BlockNext = false;
                    return new ValueTask<ISceneHandle>(_pending.Task);
                }

                return new ValueTask<ISceneHandle>(new FakeHandle(source.Name));
            }
        }

        private sealed class SampleRoute : ScreenRoute { }

        private sealed class DetailRoute : ScreenRoute { }

        private sealed class BlockingRoute : ScreenRoute { }

        private sealed class SampleScreen : Screen<SampleRoute> { }

        private sealed class DetailScreen : Screen<DetailRoute> { }

        private sealed class BlockingScreen : Screen<BlockingRoute>
        {
            private readonly Task _enterGate;

            public BlockingScreen(Task enterGate) => _enterGate = enterGate;

            public override ValueTask OnEnterAsync(
                BlockingRoute route,
                ScreenEnterContext context,
                CancellationToken cancellationToken
            ) => new(_enterGate);
        }

        private static DebugControlSnapshot? FindControl(DebugSnapshot snapshot, string id)
        {
            for (var i = 0; i < snapshot.Controls.Count; i++)
            {
                if (snapshot.Controls[i].Id == id)
                {
                    return snapshot.Controls[i];
                }
            }

            return null;
        }

        [Test]
        public void BindDebug_BindsSceneAndScreenNavigators_TrimsNamesAndUnbindsOnDispose()
        {
            var hub = new DebugHub();
            using var sceneNav = new SceneNavigator(new FakeBackend());
            sceneNav.PushAsync(new FakeSceneSource("Title")).AsTask().GetAwaiter().GetResult();
            sceneNav.PushAsync(new FakeSceneSource("Game")).AsTask().GetAwaiter().GetResult();

            var screenNav = ScreenNavigator
                .Create()
                .Add<SampleRoute>(() => new SampleScreen())
                .Add<DetailRoute>(() => new DetailScreen())
                .Build();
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

                    Assert.That(FindControl(snapshot, "nav.scene.back")?.IsInteractable, Is.True);
                    Assert.That(FindControl(snapshot, "nav.scene.pop")?.IsInteractable, Is.True);
                    Assert.That(FindControl(snapshot, "nav.screen.back")?.IsInteractable, Is.True);
                    Assert.That(FindControl(snapshot, "nav.screen.pop")?.IsInteractable, Is.False);
                    Assert.That(hub.Invoke("nav.screen.pop").Error, Is.EqualTo(DebugControlError.NotInteractable));

                    var sceneBackResult = hub.Invoke("nav.scene.back");
                    Assert.That(sceneBackResult.IsSuccess, Is.True);
                    Assert.That(sceneNav.Current?.Name, Is.EqualTo("Title"));

                    var afterSceneBack = hub.CaptureSnapshot();
                    Assert.That(FindControl(afterSceneBack, "nav.scene.pop")?.IsInteractable, Is.False);
                    Assert.That(hub.Invoke("nav.scene.pop").Error, Is.EqualTo(DebugControlError.NotInteractable));

                    sceneNav.PushAsync(new FakeSceneSource("Battle")).AsTask().GetAwaiter().GetResult();
                    var scenePopResult = hub.Invoke("nav.scene.pop");
                    Assert.That(scenePopResult.IsSuccess, Is.True);
                    Assert.That(sceneNav.Current?.Name, Is.EqualTo("Title"));

                    screenNav.PushAsync(new DetailRoute()).AsTask().GetAwaiter().GetResult();
                    Assert.That(FindControl(hub.CaptureSnapshot(), "nav.screen.pop")?.IsInteractable, Is.True);
                    var screenPopResult = hub.Invoke("nav.screen.pop");
                    Assert.That(screenPopResult.IsSuccess, Is.True);
                    Assert.That(screenNav.Count, Is.EqualTo(1));
                    Assert.That(screenNav.Current, Is.InstanceOf<SampleRoute>());

                    screenNav.PushAsync(new DetailRoute()).AsTask().GetAwaiter().GetResult();
                    var screenBackResult = hub.Invoke("nav.screen.back");
                    Assert.That(screenBackResult.IsSuccess, Is.True);
                    Assert.That(screenNav.Count, Is.EqualTo(1));
                    Assert.That(screenNav.Current, Is.InstanceOf<SampleRoute>());
                }

                var disposedSnapshot = hub.CaptureSnapshot();
                Assert.That(disposedSnapshot.Sections.Count, Is.EqualTo(0));
                Assert.That(disposedSnapshot.Controls.Count, Is.EqualTo(0));
                Assert.That(hub.Invoke("nav.scene.back").Error, Is.EqualTo(DebugControlError.NotFound));
                Assert.That(hub.Invoke("nav.scene.pop").Error, Is.EqualTo(DebugControlError.NotFound));
                Assert.That(hub.Invoke("nav.screen.back").Error, Is.EqualTo(DebugControlError.NotFound));
                Assert.That(hub.Invoke("nav.screen.pop").Error, Is.EqualTo(DebugControlError.NotFound));
            }
            finally
            {
                screenNav.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        private static IEnumerator RunAsync(Func<Task> body)
        {
            var task = body();
            while (!task.IsCompleted)
            {
                yield return null;
            }

            if (task.IsFaulted && task.Exception is not null)
            {
                ExceptionDispatchInfo.Capture(task.Exception.GetBaseException()).Throw();
            }

            if (task.IsCanceled)
            {
                Assert.Fail("Async test task was canceled unexpectedly.");
            }
        }

        [UnityTest]
        public IEnumerator BindDebug_DisablesButtonsWhileTransitioning() =>
            RunAsync(async () =>
            {
                var hub = new DebugHub();
                var backend = new BlockingBackend();
                using var sceneNav = new SceneNavigator(backend);
                await sceneNav.PushAsync(new FakeSceneSource("Title"));
                await sceneNav.PushAsync(new FakeSceneSource("Game"));

                var screenEnterGate = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                await using var screenNav = ScreenNavigator
                    .Create()
                    .Add<SampleRoute>(() => new SampleScreen())
                    .Add<DetailRoute>(() => new DetailScreen())
                    .Add<BlockingRoute>(() => new BlockingScreen(screenEnterGate.Task))
                    .Build();
                await screenNav.PushAsync(new SampleRoute());
                await screenNav.PushAsync(new DetailRoute());

                using var sceneBinding = sceneNav.BindDebug(hub, "nav.scene", "nav.scene");
                using var screenBinding = screenNav.BindDebug(hub, "nav.screen", "nav.screen");

                backend.BlockNext = true;
                var pendingScenePush = sceneNav.PushAsync(new FakeSceneSource("Loading")).AsTask();
                var pendingScreenPush = screenNav.PushAsync(new BlockingRoute()).AsTask();

                var snapshot = hub.CaptureSnapshot();
                Assert.That(FindControl(snapshot, "nav.scene.back")?.IsInteractable, Is.False);
                Assert.That(FindControl(snapshot, "nav.scene.pop")?.IsInteractable, Is.False);
                Assert.That(FindControl(snapshot, "nav.screen.back")?.IsInteractable, Is.False);
                Assert.That(FindControl(snapshot, "nav.screen.pop")?.IsInteractable, Is.False);
                Assert.That(hub.Invoke("nav.scene.back").Error, Is.EqualTo(DebugControlError.NotInteractable));
                Assert.That(hub.Invoke("nav.scene.pop").Error, Is.EqualTo(DebugControlError.NotInteractable));
                Assert.That(hub.Invoke("nav.screen.back").Error, Is.EqualTo(DebugControlError.NotInteractable));
                Assert.That(hub.Invoke("nav.screen.pop").Error, Is.EqualTo(DebugControlError.NotInteractable));

                backend.CompletePending("Loading");
                screenEnterGate.TrySetResult(true);
                await pendingScenePush;
                await pendingScreenPush;

                var afterSnapshot = hub.CaptureSnapshot();
                Assert.That(FindControl(afterSnapshot, "nav.scene.back")?.IsInteractable, Is.True);
                Assert.That(FindControl(afterSnapshot, "nav.scene.pop")?.IsInteractable, Is.True);
                Assert.That(FindControl(afterSnapshot, "nav.screen.back")?.IsInteractable, Is.True);
                Assert.That(FindControl(afterSnapshot, "nav.screen.pop")?.IsInteractable, Is.True);
            });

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
