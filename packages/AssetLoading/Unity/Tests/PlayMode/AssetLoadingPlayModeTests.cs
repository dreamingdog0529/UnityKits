using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.AssetLoading.Tests
{
    public sealed class AssetLoadingPlayModeTests
    {
        private sealed class PlayModeAsset : ScriptableObject { }

        private sealed class FakePlayModeBackend : IAssetBackend
        {
            private readonly Dictionary<string, int> _loadCounts = new(StringComparer.Ordinal);
            private readonly List<PlayModeAsset> _released = new();

            public IReadOnlyList<PlayModeAsset> Released => _released;

            public TaskCompletionSource<bool>? NextLoadGate { get; set; }

            public int LoadCount(string address) => _loadCounts.TryGetValue(address, out var c) ? c : 0;

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                _loadCounts[address] = LoadCount(address) + 1;
                var gate = NextLoadGate;
                NextLoadGate = null;

                if (gate is not null)
                {
                    return LoadWithGateAsync<T>(address, gate, cancellationToken);
                }

                return new ValueTask<LoadedAsset<T>>(CreateAsset<T>(address, cancellationToken));
            }

            private async ValueTask<LoadedAsset<T>> LoadWithGateAsync<T>(
                string address,
                TaskCompletionSource<bool> gate,
                CancellationToken cancellationToken
            )
                where T : class
            {
                await gate.Task.ConfigureAwait(true);
                return CreateAsset<T>(address, cancellationToken);
            }

            private LoadedAsset<T> CreateAsset<T>(string address, CancellationToken cancellationToken)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();
                var asset = ScriptableObject.CreateInstance<PlayModeAsset>();
                asset.name = address;
                var released = false;
                return new LoadedAsset<T>((T)(object)asset, () =>
                {
                    if (released)
                    {
                        return;
                    }

                    released = true;
                    _released.Add(asset);
                    if (asset != null)
                    {
                        UnityEngine.Object.Destroy(asset);
                    }
                });
            }
        }

        private const int MaxWaitFrames = 300;

        private FakePlayModeBackend _backend = null!;
        private AssetLoader _loader = null!;

        [SetUp]
        public void SetUp()
        {
            _backend = new FakePlayModeBackend();
            _loader = new AssetLoader(_backend);
        }

        [TearDown]
        public void TearDown()
        {
            _loader.Dispose();
        }

        [UnityTest]
        public IEnumerator Leases_ShareOneLoadAndReleaseWithLastLease() =>
            RunAsync(async () =>
            {
                var leaseA = await _loader.LoadAsync<PlayModeAsset>("shared");
                var leaseB = await _loader.LoadAsync<PlayModeAsset>("shared");
                var asset = leaseA.Asset;

                Assert.That(leaseA.IsValid, Is.True);
                Assert.That(leaseB.IsValid, Is.True);
                Assert.That(leaseB.Asset, Is.SameAs(asset));
                Assert.That(_backend.LoadCount("shared"), Is.EqualTo(1));
                Assert.That(_loader.LoadedCount, Is.EqualTo(1));

                leaseA.Dispose();
                Assert.That(leaseA.IsValid, Is.False);
                Assert.That(leaseB.IsValid, Is.True);
                Assert.That(_backend.Released, Is.Empty);

                leaseB.Dispose();
                Assert.That(leaseB.IsValid, Is.False);
                Assert.That(_backend.Released, Has.Count.EqualTo(1));
                Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            });

        [UnityTest]
        public IEnumerator LoaderDispose_ReleasesAssetsAndInvalidatesLeases() =>
            RunAsync(async () =>
            {
                var lease = await _loader.LoadAsync<PlayModeAsset>("owned");

                _loader.Dispose();

                Assert.That(_backend.Released, Has.Count.EqualTo(1));
                Assert.That(lease.IsValid, Is.False);
                Assert.Throws<ObjectDisposedException>(() => _ = lease.Asset);
                Assert.DoesNotThrow(() => lease.Dispose());
            });

        [UnityTest]
        public IEnumerator StarterCanceled_JoinerStillReceivesValidLease() =>
            RunAsync(async () =>
            {
                var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _backend.NextLoadGate = gate;
                using var starterCts = new CancellationTokenSource();

                var starterTask = _loader.LoadAsync<PlayModeAsset>("shared", starterCts.Token);
                var joinerTask = _loader.LoadAsync<PlayModeAsset>("shared");

                await Task.Yield();
                starterCts.Cancel();
                Assert.That(starterTask.IsCanceled, Is.True);

                gate.TrySetResult(true);

                using var joinerLease = await joinerTask;
                Assert.That(joinerLease.IsValid, Is.True);
                Assert.That(joinerLease.Asset, Is.Not.Null);
                Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator LoadManyAndRetain_WorkAcrossFrames() =>
            RunAsync(async () =>
            {
                AssetLease<PlayModeAsset> retained;
                using (var group = await _loader.LoadManyAsync<PlayModeAsset>(new[] { "a", "b" }))
                {
                    Assert.That(group.Count, Is.EqualTo(2));
                    retained = group[0].Retain();
                }

                Assert.That(_loader.LoadedCount, Is.EqualTo(1));
                Assert.That(retained.IsValid, Is.True);

                retained.Dispose();
                Assert.That(_loader.LoadedCount, Is.EqualTo(0));
                Assert.That(_backend.Released, Has.Count.EqualTo(2));
            });

        [UnityTest]
        public IEnumerator CachedUnityObject_DestroyedExternallyDuringPlayMode_IsRejectedAndReloaded()
        {
            var firstTask = _loader.LoadAsync<PlayModeAsset>("dynamic").AsTask();
            yield return WaitForCompletion(firstTask);

            var first = firstTask.GetAwaiter().GetResult();
            UnityEngine.Object.Destroy(first.Asset);
            yield return null;

            Assert.That(_loader.TryAcquireCached<PlayModeAsset>("dynamic", out var cached), Is.False);
            Assert.That(cached, Is.Null);
            Assert.That(first.IsValid, Is.False);

            var reloadTask = _loader.LoadAsync<PlayModeAsset>("dynamic").AsTask();
            yield return WaitForCompletion(reloadTask);

            using var reloaded = reloadTask.GetAwaiter().GetResult();
            Assert.That(reloaded.IsValid, Is.True);
            Assert.That(reloaded.Asset != null, Is.True);
            Assert.That(_backend.LoadCount("dynamic"), Is.EqualTo(2));
        }

        private static IEnumerator RunAsync(Func<Task> body)
        {
            var task = body();
            yield return WaitForCompletion(task);
            task.GetAwaiter().GetResult();
        }

        private static IEnumerator WaitForCompletion(Task task)
        {
            var waitedFrames = 0;
            while (!task.IsCompleted)
            {
                if (++waitedFrames > MaxWaitFrames)
                {
                    Assert.Fail($"Task did not complete within {MaxWaitFrames} frames.");
                }

                yield return null;
            }
        }
    }
}
