using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests.PlayMode
{
    public class ScreenScopeParentTests
    {
        public sealed class RootService { }

        public sealed class SceneService { }

        public sealed class ResultRoute : ScreenRoute { }

        public sealed class ResultScreen : Screen<ResultRoute>
        {
            public ResultScreen(SceneService sceneService, RootService rootService, LifetimeScope ownScope)
            {
                SceneService = sceneService;
                RootService = rootService;
                OwnScope = ownScope;
                LastCreated = this;
            }

            public static ResultScreen? LastCreated { get; internal set; }

            public SceneService SceneService { get; }

            public RootService RootService { get; }

            public LifetimeScope OwnScope { get; }
        }

        private sealed class TestRootScope : LifetimeScope
        {
            protected override void Configure(IContainerBuilder builder)
            {
                builder.Register<RootService>(Lifetime.Singleton);
            }
        }

        private sealed class TestSceneScope : SceneLifetimeScope
        {
            public ScreenLifetimeScope ScreenTemplate { get; set; } = null!;

            protected override void ConfigureScene(IContainerBuilder builder)
            {
                builder.Register<SceneService>(Lifetime.Singleton);
                RegisterScreens(builder, new[] { ScreenTemplate });
            }
        }

        private sealed class TestScreenScope : ScreenLifetimeScope<ResultRoute, ResultScreen> { }

        private GameObject _rootObject = null!;
        private GameObject _sceneObject = null!;
        private GameObject _templateObject = null!;
        private TestRootScope _rootScope = null!;
        private TestSceneScope _sceneScope = null!;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            ResultScreen.LastCreated = null;

            _rootObject = new GameObject("ScreenScopeParentTests.Root");
            _rootScope = _rootObject.AddComponent<TestRootScope>();

            _templateObject = new GameObject("ScreenScopeParentTests.Template");
            _templateObject.SetActive(false);
            var template = _templateObject.AddComponent<TestScreenScope>();

            _sceneObject = new GameObject("ScreenScopeParentTests.Scene");
            _sceneObject.SetActive(false);
            _sceneScope = _sceneObject.AddComponent<TestSceneScope>();
            _sceneScope.ScreenTemplate = template;
            _sceneScope.parentReference.Object = _rootScope;
            _sceneObject.SetActive(true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_templateObject != null)
                Object.Destroy(_templateObject);
            if (_sceneObject != null)
                Object.Destroy(_sceneObject);
            if (_rootObject != null)
                Object.Destroy(_rootObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Push_ScreenInheritsSceneScopeAsParent() =>
            UniTask.ToCoroutine(async () =>
            {
                var navigator = _sceneScope.Container.Resolve<ScreenNavigator>();

                await navigator.PushAsync(new ResultRoute());

                var screen = ResultScreen.LastCreated;
                Assert.IsNotNull(screen);
                Assert.AreSame(_sceneScope, screen!.OwnScope.Parent);
                Assert.AreSame(_sceneScope.Container.Resolve<SceneService>(), screen.SceneService);
                Assert.AreSame(_rootScope.Container.Resolve<RootService>(), screen.RootService);
                Assert.IsTrue(screen.OwnScope.gameObject.activeSelf);

                await navigator.DisposeAsync();
            });

        [UnityTest]
        public IEnumerator Push_WhenTemplateLivesInDifferentSceneAndActiveSceneDiffers_StillInheritsRegisteredSceneScope() =>
            UniTask.ToCoroutine(async () =>
            {
                var previousActiveScene = SceneManager.GetActiveScene();
                var otherScene = SceneManager.CreateScene("ScreenScopeParentTests.OtherChunkScene");
                try
                {
                    SceneManager.MoveGameObjectToScene(_templateObject, otherScene);
                    SceneManager.SetActiveScene(otherScene);

                    var navigator = _sceneScope.Container.Resolve<ScreenNavigator>();
                    await navigator.PushAsync(new ResultRoute());

                    var screen = ResultScreen.LastCreated;
                    Assert.IsNotNull(screen);
                    Assert.AreSame(_sceneScope, screen!.OwnScope.Parent);
                    Assert.AreSame(_sceneScope.Container.Resolve<SceneService>(), screen.SceneService);
                    Assert.AreSame(_rootScope.Container.Resolve<RootService>(), screen.RootService);

                    await navigator.DisposeAsync();
                }
                finally
                {
                    if (previousActiveScene.IsValid() && previousActiveScene.isLoaded)
                    {
                        SceneManager.SetActiveScene(previousActiveScene);
                    }

                    if (otherScene.IsValid() && otherScene.isLoaded)
                    {
                        await SceneManager.UnloadSceneAsync(otherScene).ToUniTask();
                    }
                }
            });
    }
}
