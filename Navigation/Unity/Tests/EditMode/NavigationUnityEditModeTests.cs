using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityKits.Navigation.Addressables;
using UnityKits.Navigation.Unity;

namespace UnityKits.Navigation.Tests
{
    public sealed class NavigationUnityEditModeTests
    {
        private sealed class NonUnitySceneSource : SceneSource
        {
            public override string Name => "NonUnity";
        }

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
            Assert.Throws<ArgumentNullException>(() => new GameObjectScreenPresentation(null!));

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
        public void UnitySceneHandle_ConcurrentUnloadWaitsForCompletion_AndRetriesAfterFailure()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var unloadCalls = 0;
            var handle = new UnitySceneHandle(default, async () =>
            {
                unloadCalls++;
                await gate.Task.ConfigureAwait(false);
            });

            var first = handle.UnloadAsync().AsTask();
            var second = handle.UnloadAsync().AsTask();

            Assert.That(first.IsCompleted, Is.False);
            Assert.That(second.IsCompleted, Is.False);
            Assert.That(unloadCalls, Is.EqualTo(1));

            gate.TrySetResult(true);
            Task.WhenAll(first, second).GetAwaiter().GetResult();

            Assert.That(handle.IsUnloaded, Is.True);
            handle.UnloadAsync().GetAwaiter().GetResult();
            Assert.That(unloadCalls, Is.EqualTo(1));

            var failOnce = true;
            var retryCalls = 0;
            var retryHandle = new UnitySceneHandle(default, () =>
            {
                retryCalls++;
                if (failOnce)
                {
                    failOnce = false;
                    throw new InvalidOperationException("unload failed");
                }

                return default;
            });

            Assert.Throws<InvalidOperationException>(() => retryHandle.UnloadAsync().AsTask().GetAwaiter().GetResult());
            Assert.That(retryHandle.IsUnloaded, Is.False);

            retryHandle.UnloadAsync().AsTask().GetAwaiter().GetResult();
            Assert.That(retryHandle.IsUnloaded, Is.True);
            Assert.That(retryCalls, Is.EqualTo(2));
        }

        [Test]
        public void UnitySceneLoader_GuardsNullNonUnityAndPreCanceled()
        {
            var loader = UnitySceneLoader.Shared;
            Assert.ThrowsAsync<ArgumentNullException>(async () => await loader.LoadAsync(null!, default));
            Assert.ThrowsAsync<ArgumentException>(async () =>
                await loader.LoadAsync(new NonUnitySceneSource(), default)
            );

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await loader.LoadHandleAsync(
                    UnitySceneSource.FromPath("Assets/Scenes/Missing.unity"),
                    cancellationToken: cts.Token
                )
            );
        }
    }
}
