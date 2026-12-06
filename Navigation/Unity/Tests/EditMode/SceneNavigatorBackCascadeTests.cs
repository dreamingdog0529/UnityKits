using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneNavigatorBackCascadeTests
    {
        private static readonly SceneSource _sceneA = SceneSource.FromPath("FakeA");
        private static readonly SceneSource _sceneB = SceneSource.FromPath("FakeB");

        private FakeSceneLoader _loader = null!;
        private FakeSceneHandler _entryA = null!;
        private FakeSceneHandler _entryB = null!;
        private SceneNavigator _navigator = null!;

        private sealed class ScreenRouteA : ScreenRoute { }

        private sealed class ScreenRouteB : ScreenRoute { }

        private sealed class ConfirmRoute : ScreenRoute<bool> { }

        private class PlainScreen<TRoute> : Screen<TRoute>
            where TRoute : ScreenRoute
        {
            public int ExitCount { get; private set; }

            public override UniTask OnExitAsync(CancellationToken cancellationToken)
            {
                ExitCount++;
                return UniTask.CompletedTask;
            }
        }

        private sealed class BackInputScreen<TRoute> : PlainScreen<TRoute>
            where TRoute : ScreenRoute
        {
            public BackHandling ResultToReturn { get; set; } = BackHandling.Propagate;

            public int CallCount { get; private set; }

            public override UniTask<BackHandling> OnBackAsync(CancellationToken cancellationToken)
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
            _entryA = new FakeSceneHandler();
            _entryB = new FakeSceneHandler();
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
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
        }

        [Test]
        public void ScreenConsumes_SceneStaysUntouched()
        {
            var topScreen = new BackInputScreen<ScreenRouteB> { ResultToReturn = BackHandling.Handled };
            var screens = CreateScreenNavigator(topScreen);
            Run(screens.PushAsync(new ScreenRouteA()));
            Run(screens.PushAsync(new ScreenRouteB()));
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.TryGoBackAsync()));

            Assert.AreEqual(1, topScreen.CallCount);
            Assert.AreEqual(2, screens.Count);
            Assert.AreEqual(2, _navigator.Count);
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

            Assert.IsTrue(Run(_navigator.TryGoBackAsync()));

            Assert.AreEqual(1, screens.Count);
            Assert.AreEqual(2, _navigator.Count);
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

            Assert.IsTrue(Run(_navigator.TryGoBackAsync()));

            Assert.AreEqual(1, screens.Count);
            Assert.AreEqual(UniTaskStatus.Succeeded, call.Status);
            Assert.IsFalse(call.GetAwaiter().GetResult().HasValue);
            Assert.AreEqual(2, _navigator.Count);

            Run(screens.DisposeAsync());
        }

        [Test]
        public void ScreenCannotConsume_EntrypointConsumes()
        {
            var screens = CreateScreenNavigator();
            Run(screens.PushAsync(new ScreenRouteA()));
            _entryB.BackInputToReturn = BackHandling.Handled;
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.TryGoBackAsync()));

            Assert.AreEqual(1, screens.Count);
            Assert.AreEqual(2, _navigator.Count);
            Assert.AreEqual(0, _entryB.ExitContexts.Count);

            Run(screens.DisposeAsync());
        }

        [Test]
        public void NeitherConsumes_ScenePopsAndDisposesAttachedScreens()
        {
            var rootScreen = new PlainScreen<ScreenRouteA>();
            var screens = CreateScreenNavigator(rootScreen: rootScreen);
            Run(screens.PushAsync(new ScreenRouteA()));
            _entryB.BackInputToReturn = BackHandling.Propagate;
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.TryGoBackAsync()));

            Assert.AreEqual(1, _navigator.Count);
            Assert.AreEqual(_sceneA, _navigator.Current);
            Assert.AreEqual(0, screens.Count);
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
            Assert.AreEqual(0, screens.Count);
            Assert.AreEqual(1, rootScreen.ExitCount);
        }

        [Test]
        public void NoScreenNavigator_EntrypointDecides()
        {
            _entryB.BackInputToReturn = BackHandling.Handled;
            EnterTwoScenes(null);

            Assert.IsTrue(Run(_navigator.TryGoBackAsync()));
            Assert.AreEqual(2, _navigator.Count);
        }

        [Test]
        public void NoScreenNavigator_GoBack_Pops()
        {
            _entryB.BackInputToReturn = BackHandling.Propagate;
            EnterTwoScenes(null);

            Assert.IsTrue(Run(_navigator.TryGoBackAsync()));
            Assert.AreEqual(1, _navigator.Count);
            Assert.AreEqual(_sceneA, _navigator.Current);
        }
    }
}
