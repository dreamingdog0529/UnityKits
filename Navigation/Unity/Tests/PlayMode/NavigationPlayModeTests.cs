using System;
using System.Collections;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Navigation.Addressables;
using UnityKits.Navigation.TestFixtures;
using UnityKits.Navigation.Unity;
using UnityKits.Navigation.VContainer;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests
{
    public sealed class NavigationPlayModeTests
    {
        private static readonly string[] _testScenePaths =
        {
            TestSceneNames.SceneAPath,
            TestSceneNames.SceneBPath,
            TestSceneNames.DuplicateSceneAPath,
            $"Assets/Tests/Scenes/{TestSceneNames.AddressableScene}.unity",
        };

        private sealed class RootTestScope : LifetimeScope
        {
            protected override void Configure(IContainerBuilder builder) { }
        }

        private GameObject? _rootGo;
        private RootTestScope? _rootScope;

        [SetUp]
        public void SetUp()
        {
            TestSceneLifecycleRecorder.Clear();
            TestLifecycleRecorder.Clear();
            _rootGo = new GameObject("NavigationPlayModeRootScope");
            _rootScope = _rootGo.AddComponent<RootTestScope>();
            _rootScope.Build();
        }

        [TearDown]
        public void TearDown()
        {
            TestSceneLifecycleRecorder.Clear();
            TestLifecycleRecorder.Clear();
            if (_rootGo != null)
            {
                UnityEngine.Object.Destroy(_rootGo);
                _rootGo = null;
                _rootScope = null;
            }
        }

        [UnityTest]
        public IEnumerator BuiltinScenes_PushPopLifecycleAndStateRestore() =>
            RunAsync(async () =>
            {
                var sceneA = UnitySceneSource.FromPath(TestSceneNames.SceneAPath);
                var sceneB = UnitySceneSource.FromPath(TestSceneNames.SceneBPath);

                var backend = new VContainerSceneBackend(_rootScope);
                using var nav = SceneNavigator.Create(backend).Build();
                try
                {
                    TestSceneLifecycleRecorder.NextCaptureValue = 77;
                    await nav.To(sceneA).WithArgument(new TestParam("arg-A")).PushAsync();
                    Assert.That(nav.Count, Is.EqualTo(1));
                    Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(TestSceneNames.SceneA));
                    Assert.That(TestSceneLifecycleRecorder.Events.Count, Is.EqualTo(1));
                    Assert.That(TestSceneLifecycleRecorder.Events[0].ParamValue, Is.EqualTo("arg-A"));

                    await nav.PushAsync(sceneB);
                    Assert.That(nav.Count, Is.EqualTo(2));
                    Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(TestSceneNames.SceneB));

                    await nav.PopAsync();
                    Assert.That(nav.Count, Is.EqualTo(1));
                    Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(TestSceneNames.SceneA));
                    var lastEnter = TestSceneLifecycleRecorder.Events[^1];
                    Assert.That(lastEnter.Mode, Is.EqualTo(NavigationMode.Back));
                    Assert.That(lastEnter.RestoredValue, Is.EqualTo(77));
                }
                finally
                {
                    await UnloadAllTestScenesAsync();
                }
            });

        [UnityTest]
        public IEnumerator AddressableScene_LoadsAndUnloadsCleanly() =>
            RunAsync(async () =>
            {
                var addrScene = AddressableSceneSource.FromAddress(TestSceneNames.AddressableSceneAddress);
                var sceneA = UnitySceneSource.FromPath(TestSceneNames.SceneAPath);

                var backend = new VContainerSceneBackend(_rootScope);
                using var nav = new SceneNavigator(backend);
                try
                {
                    await nav.PushAsync(addrScene);
                    Assert.That(nav.Current, Is.EqualTo(addrScene));
                    Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(TestSceneNames.AddressableScene));

                    await nav.ReplaceAsync(sceneA);
                    Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(TestSceneNames.SceneA));
                    Assert.That(SceneManager.GetSceneByName(TestSceneNames.AddressableScene).isLoaded, Is.False);
                }
                finally
                {
                    await UnloadAllTestScenesAsync();
                }
            });

        [UnityTest]
        public IEnumerator DuplicateSceneNames_DistinguishedByPath() =>
            RunAsync(async () =>
            {
                var sceneA = UnitySceneSource.FromPath(TestSceneNames.SceneAPath);
                var dupA = UnitySceneSource.FromPath(TestSceneNames.DuplicateSceneAPath);

                var backend = new VContainerSceneBackend(_rootScope);
                using var nav = new SceneNavigator(backend);
                try
                {
                    await nav.PushAsync(sceneA);
                    Assert.That(SceneManager.GetActiveScene().path, Is.EqualTo(TestSceneNames.SceneAPath));

                    await nav.ReplaceAsync(dupA);
                    Assert.That(SceneManager.GetActiveScene().path, Is.EqualTo(TestSceneNames.DuplicateSceneAPath));
                }
                finally
                {
                    await UnloadAllTestScenesAsync();
                }
            });

        private static async Task UnloadAllTestScenesAsync()
        {
            for (var i = SceneManager.sceneCount - 1; i >= 0; i--)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded || !IsTestScenePath(scene.path))
                {
                    continue;
                }

                var op = SceneManager.UnloadSceneAsync(scene);
                if (op != null)
                {
                    var tcs = new TaskCompletionSource<bool>();
                    op.completed += _ => tcs.TrySetResult(true);
                    await tcs.Task;
                }
            }
        }

        private static bool IsTestScenePath(string scenePath)
        {
            for (var i = 0; i < _testScenePaths.Length; i++)
            {
                if (string.Equals(scenePath, _testScenePaths[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static IEnumerator RunAsync(Func<Task> body)
        {
            var task = body();
            while (!task.IsCompleted)
            {
                yield return null;
            }

            if (task.IsFaulted)
            {
                throw task.Exception!.GetBaseException();
            }

            if (task.IsCanceled)
            {
                Assert.Fail("Async test task was canceled.");
            }
        }
    }
}
