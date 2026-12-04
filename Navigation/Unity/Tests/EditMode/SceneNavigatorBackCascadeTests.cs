using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneNavigatorBackCascadeTests
    {
        private static readonly SceneReference _sceneA = SceneReference.FromPath("FakeA");
        private static readonly SceneReference _sceneB = SceneReference.FromPath("FakeB");

        private FakeSceneLoader _loader = null!;
        private FakeSceneEntrypoint _entryA = null!;
        private FakeSceneEntrypoint _entryB = null!;
        private SceneNavigator _navigator = null!;

        private sealed class ScreenRouteA : ScreenRoute { }

        private sealed class ScreenRouteB : ScreenRoute { }

        private sealed class ConfirmRoute : ScreenRoute<bool> { }

        private class PlainScreen<TRoute> : Screen<TRoute>
            where TRoute : ScreenRoute
        {
            public int ExitCount { get; private set; }

            public override UniTask ExitAsync(CancellationToken cancellationToken)
            {
                ExitCount++;
                return UniTask.CompletedTask;
            }
        }

        private sealed class BackInputScreen<TRoute> : PlainScreen<TRoute>
            where TRoute : ScreenRoute
        {
            public BackInputResult ResultToReturn { get; set; } = BackInputResult.GoBack;

            public int CallCount { get; private set; }

            public override UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken)
            {
                CallCount++;
                return UniTask.FromResult(ResultToReturn);
            }
        }

        private sealed class ConfirmScreen : Screen<ConfirmRoute, bool> { }

        private static ScreenNavigator CreateScreenNavigator(BackInputScreen<ScreenRouteB>? topScreen = null, PlainScreen<ScreenRouteA>? rootScreen = null)
        {
            return new ScreenNavigator(new[] { ScreenRegistration.FromFactory<ScreenRouteA>(_ => UniTask.FromResult<Screen<ScreenRouteA>>(rootScreen ?? new PlainScreen<ScreenRouteA>())), ScreenRegistration.FromFactory<ScreenRouteB>(_ => UniTask.FromResult<Screen<ScreenRouteB>>(topScreen ?? new BackInputScreen<ScreenRouteB>())), ScreenRegistration.FromFactory<ConfirmRoute>(_ => UniTask.FromResult<Screen<ConfirmRoute>>(new ConfirmScreen())) });
        }

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneEntrypoint();
            _entryB = new FakeSceneEntrypoint();
            _loader.Register(_sceneA, _entryA).Register(_sceneB, _entryB);
            _navigator = new SceneNavigator(_loader);
        }

        [TearDown]
        public void TearDown() => _navigator.Dispose();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        private void EnterTwoScenes(IScreenNavigator? screensForB)
        {
            if (screensForB is not null)
                _loader.RegisterScreenNavigator(_sceneB, screensForB);
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
        }

        [Test]
        public void ScreenConsumes_SceneStaysUntouched()
        {
            var topScreen = new BackInputScreen<ScreenRouteB> { ResultToReturn = BackInputResult.Consumed };
            var screens = CreateScreenNavigator(topScreen);
            Run(screens.PushAsync(new ScreenRouteA()));
            Run(screens.PushAsync(new ScreenRouteB()));
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, topScreen.CallCount);
            Assert.AreEqual(2, screens.Depth);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreEqual(0, _entryB.ExitContexts.Count);

            Run(screens.DisposeAsync());
        }

        [Test]
        public void ScreenPops_SceneStaysUntouched()
        {
            var screens = CreateScreenNavigator();
            Run(screens.PushAsync(new ScreenRouteA()));
            Run(screens.PushAsync(new ScreenRouteB()));
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, screens.Depth);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreEqual(0, _entryB.ExitContexts.Count);

            Run(screens.DisposeAsync());
        }

        [Test]
        public void CalledScreenDismissed_SceneStaysUntouched()
        {
            var screens = CreateScreenNavigator();
            Run(screens.PushAsync(new ScreenRouteA()));
            var call = screens.CallAsync(new ConfirmRoute());
            Assert.AreEqual(UniTaskStatus.Pending, call.Status);
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, screens.Depth);
            Assert.AreEqual(UniTaskStatus.Succeeded, call.Status);
            Assert.IsFalse(call.GetAwaiter().GetResult().HasValue);
            Assert.AreEqual(2, _navigator.Depth);

            Run(screens.DisposeAsync());
        }

        [Test]
        public void ScreenCannotConsume_EntrypointConsumes()
        {
            var screens = CreateScreenNavigator();
            Run(screens.PushAsync(new ScreenRouteA()));
            _entryB.BackInputToReturn = BackInputResult.Consumed;
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, screens.Depth);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreEqual(0, _entryB.ExitContexts.Count);

            Run(screens.DisposeAsync());
        }

        [Test]
        public void NeitherConsumes_ScenePopsAndDisposesAttachedScreens()
        {
            var rootScreen = new PlainScreen<ScreenRouteA>();
            var screens = CreateScreenNavigator(rootScreen: rootScreen);
            Run(screens.PushAsync(new ScreenRouteA()));
            _entryB.BackInputToReturn = BackInputResult.GoBack;
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(_sceneA, _navigator.Current);
            Assert.AreEqual(0, screens.Depth);
            Assert.AreEqual(1, rootScreen.ExitCount);
            Assert.Throws<ObjectDisposedException>(() => Run(screens.PushAsync(new ScreenRouteA())));
        }

        [Test]
        public void SceneExit_AutomaticallyDisposesAttachedScreensAndDismissesPendingCalls()
        {
            var rootScreen = new PlainScreen<ScreenRouteA>();
            var screens = CreateScreenNavigator(rootScreen: rootScreen);
            Run(screens.PushAsync(new ScreenRouteA()));
            var call = screens.CallAsync(new ConfirmRoute());
            EnterTwoScenes(screens);

            Run(_navigator.PopAsync());

            Assert.AreEqual(UniTaskStatus.Succeeded, call.Status);
            Assert.IsFalse(call.GetAwaiter().GetResult().HasValue);
            Assert.AreEqual(0, screens.Depth);
            Assert.AreEqual(1, rootScreen.ExitCount);
        }

        [Test]
        public void NoScreenNavigator_EntrypointDecides()
        {
            _entryB.BackInputToReturn = BackInputResult.Consumed;
            EnterTwoScenes(null);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));
            Assert.AreEqual(2, _navigator.Depth);
        }

        [Test]
        public void NoScreenNavigator_GoBack_Pops()
        {
            _entryB.BackInputToReturn = BackInputResult.GoBack;
            EnterTwoScenes(null);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(_sceneA, _navigator.Current);
        }
    }
}
