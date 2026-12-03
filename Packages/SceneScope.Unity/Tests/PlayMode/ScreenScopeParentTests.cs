using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.SceneScope.Navigation;
using UnityKits.SceneScope.Navigation.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SceneScope.Tests
{
    public class ScreenScopeParentTests
    {
        public sealed class RootService { }

        public sealed class SceneService { }

        public sealed class ResultRoute : ScreenRoute { }

        public sealed class ResultHandler : IScreenLifecycleHandler<ResultRoute>
        {
            public ResultHandler(SceneService sceneService, RootService rootService, LifetimeScope ownScope)
            {
                SceneService = sceneService;
                RootService = rootService;
                OwnScope = ownScope;
                LastCreated = this;
            }

            public static ResultHandler LastCreated { get; internal set; }

            public SceneService SceneService { get; }

            public RootService RootService { get; }

            public LifetimeScope OwnScope { get; }

            public UniTask InitializeAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask TerminateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask PrepareAsync(ResultRoute route, ScreenPreparationContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask ActivateAsync(ResultRoute route, ScreenActivityContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask DeactivateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;
        }

        sealed class TestRootScope : LifetimeScope
        {
            protected override void Configure(IContainerBuilder builder)
            {
                builder.Register<RootService>(Lifetime.Singleton);
            }
        }

        sealed class TestSceneScope : SceneLifetimeScope
        {
            public ScreenDefinition ScreenDefinition { get; set; }

            protected override void ConfigureScene(IContainerBuilder builder)
            {
                builder.Register<SceneService>(Lifetime.Singleton);
                builder.RegisterInstance<IScreenNavigator>(new ScreenNavigator(new[] { ScreenDefinition }, NullLogger<ScreenNavigator>.Instance));
            }
        }

        sealed class TestScreenScope : ScreenLifetimeScope<ResultRoute>
        {
            protected override void Configure(IContainerBuilder builder)
            {
                builder.Register<ResultHandler>(Lifetime.Scoped).As<IScreenLifecycleHandler<ResultRoute>>();
            }
        }

        private GameObject _rootObject;
        private GameObject _sceneObject;
        private GameObject _templateObject;
        private TestRootScope _rootScope;
        private TestSceneScope _sceneScope;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            ResultHandler.LastCreated = null;

            _rootObject = new GameObject("ScreenScopeParentTests.Root");
            _rootScope = _rootObject.AddComponent<TestRootScope>();

            _templateObject = new GameObject("ScreenScopeParentTests.Template");
            _templateObject.SetActive(false);
            var template = _templateObject.AddComponent<TestScreenScope>();

            _sceneObject = new GameObject("ScreenScopeParentTests.Scene");
            _sceneObject.SetActive(false);
            _sceneScope = _sceneObject.AddComponent<TestSceneScope>();
            _sceneScope.ScreenDefinition = template.Definition;
            _sceneScope.parentReference.Object = _rootScope;
            _sceneObject.SetActive(true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_templateObject != null)
                UnityEngine.Object.Destroy(_templateObject);
            if (_sceneObject != null)
                UnityEngine.Object.Destroy(_sceneObject);
            if (_rootObject != null)
                UnityEngine.Object.Destroy(_rootObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Push_ScreenInheritsSceneScopeAsParent() =>
            UniTask.ToCoroutine(async () =>
            {
                var navigator = _sceneScope.Container.Resolve<IScreenNavigator>();

                await navigator.PushAsync(new ResultRoute());

                var handler = ResultHandler.LastCreated;
                Assert.IsNotNull(handler);
                Assert.AreSame(_sceneScope, handler.OwnScope.Parent);
                Assert.AreSame(_sceneScope.Container.Resolve<SceneService>(), handler.SceneService);
                Assert.AreSame(_rootScope.Container.Resolve<RootService>(), handler.RootService);

                await navigator.ShutdownAsync();
            });
    }
}
