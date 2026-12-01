using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using SceneScope.Navigation;

namespace SceneScope.Tests.EditMode
{
    /// <summary>
    /// 戻る入力のカスケードのテストです。今のシーンの画面スタック（Navigation）が先に
    /// 処理し、次にシーンのエントリポイント、最後にシーンのスタックが戻ります。
    /// 画面側は本物の <see cref="SceneScope.Navigation.ScreenNavigator"/> を使い、
    /// シーン側は偽物のローダーで組み立てます。
    /// </summary>
    public class SceneNavigatorBackCascadeTests
    {
        static readonly SceneReference _sceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference _sceneB = new BuiltinSceneReference("FakeB");

        FakeSceneLoader _loader;
        FakeSceneEntrypoint _entryA;
        FakeSceneEntrypoint _entryB;
        SceneNavigator _navigator;

        sealed class ScreenRouteA : Route { }

        sealed class ScreenRouteB : Route { }

        sealed class ConfirmRoute : Route<bool> { }

        class PlainHandler<TRoute> : IScreenLifecycleHandler<TRoute>
            where TRoute : Route
        {
            public UniTask InitializeAsync(ScreenInitializationContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask TerminateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask PrepareAsync(TRoute route, ScreenPreparationContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask ActivateAsync(TRoute route, ScreenActivityContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask DeactivateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;
        }

        sealed class BackInputHandler<TRoute> : PlainHandler<TRoute>, IScreenBackInputHandler
            where TRoute : Route
        {
            public ScreenBackInputResult ResultToReturn { get; set; } = ScreenBackInputResult.GoBack;

            public int CallCount { get; private set; }

            public UniTask<ScreenBackInputResult> HandleBackInputAsync(CancellationToken cancellationToken)
            {
                CallCount++;
                return UniTask.FromResult(ResultToReturn);
            }
        }

        sealed class ConfirmHandler : IScreenLifecycleHandler<ConfirmRoute, bool>
        {
            public UniTask InitializeAsync(ScreenInitializationContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask TerminateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask PrepareAsync(ConfirmRoute route, ScreenPreparationContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask ActivateAsync(ConfirmRoute route, ScreenActivityContext<bool> context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask DeactivateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;
        }

        static SceneScope.Navigation.ScreenNavigator CreateScreenNavigator(BackInputHandler<ScreenRouteB> topHandler = null)
        {
            return new SceneScope.Navigation.ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<ScreenRouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(new PlainHandler<ScreenRouteA>())));
                    builder.Register<ScreenRouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(topHandler ?? new BackInputHandler<ScreenRouteB>())));
                    builder.Register<ConfirmRoute>(RouteEntryOperations.Invoke, LowerPresentationPolicy.Modal, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(new ConfirmHandler())));
                })
            );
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

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        void EnterTwoScenes(SceneScope.Navigation.IScreenNavigator screensForB)
        {
            if (screensForB != null)
                _loader.RegisterScreenNavigator(_sceneB, screensForB);
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
        }

        [Test]
        public void ScreenConsumes_SceneStaysUntouched()
        {
            var topHandler = new BackInputHandler<ScreenRouteB> { ResultToReturn = ScreenBackInputResult.Consumed };
            var screens = CreateScreenNavigator(topHandler);
            Run(screens.PushAsync(new ScreenRouteA()));
            Run(screens.PushAsync(new ScreenRouteB()));
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, topHandler.CallCount);
            Assert.AreEqual(2, screens.Depth, "A consumed press must not pop a screen.");
            Assert.AreEqual(2, _navigator.Depth, "A consumed press must not pop a scene.");
            Assert.AreEqual(0, _entryB.ExitContexts.Count);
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
        }

        [Test]
        public void InvokedScreenDismissed_SceneStaysUntouched()
        {
            var screens = CreateScreenNavigator();
            Run(screens.PushAsync(new ScreenRouteA()));
            var invoke = screens.InvokeAsync(new ConfirmRoute());
            Assert.AreEqual(UniTaskStatus.Pending, invoke.Status);
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, screens.Depth);
            Assert.AreEqual(UniTaskStatus.Canceled, invoke.Status);
            Assert.AreEqual(2, _navigator.Depth);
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
            Assert.AreEqual(2, _navigator.Depth, "The entrypoint consumed the press, so the scene stays.");
            Assert.AreEqual(0, _entryB.ExitContexts.Count);
        }

        [Test]
        public void NeitherConsumes_ScenePops()
        {
            var screens = CreateScreenNavigator();
            Run(screens.PushAsync(new ScreenRouteA()));
            _entryB.BackInputToReturn = BackInputResult.GoBack;
            EnterTwoScenes(screens);

            Assert.IsTrue(Run(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(_sceneA, _navigator.Current);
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
