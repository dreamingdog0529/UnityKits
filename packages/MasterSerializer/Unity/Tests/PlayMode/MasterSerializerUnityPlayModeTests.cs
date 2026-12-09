using System;
using System.Collections;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.MasterSerializer.Unity.Tests.PlayMode
{
    public sealed class MasterSerializerUnityPlayModeTests
    {
        const float DefaultTimeoutSeconds = 5f;

        sealed class FakeDb
        {
            public FakeDb(string payload)
            {
                Payload = payload;
            }

            public string Payload { get; }
        }

        static IEnumerator WaitForTask(Task task, float timeoutSeconds = DefaultTimeoutSeconds)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!task.IsCompleted)
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    Assert.Fail($"Timed out after {timeoutSeconds:0.##}s waiting for task completion.");
                }

                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator LoadAndReloadAsync_CompletesAcrossFrames()
        {
            var version = 0;
            using var provider = MasterDataProvider
                .Create(bytes => new FakeDb(Encoding.UTF8.GetString(bytes)))
                .WithKey("PlayModeMaster")
                .WithLoader(
                    async (_, ct) =>
                    {
                        await Task.Delay(10, ct);
                        version++;
                        return Encoding.UTF8.GetBytes($"play-v{version}");
                    }
                )
                .Build();

            var loadTask = provider.LoadAsync().AsTask();
            yield return WaitForTask(loadTask);

            Assert.That(loadTask.Result.Payload, Is.EqualTo("play-v1"));
            Assert.That(provider.LoadCount, Is.EqualTo(1));

            var reloadTask = provider.ReloadAsync().AsTask();
            yield return WaitForTask(reloadTask);

            Assert.That(reloadTask.Result.Payload, Is.EqualTo("play-v2"));
            Assert.That(provider.LoadCount, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator TextAssetLoader_WorksInPlayMode()
        {
            var asset = new TextAsset("runtime-text-asset");
            try
            {
                using var provider = MasterDataProvider
                    .Create(bytes => new FakeDb(Encoding.UTF8.GetString(bytes)))
                    .WithTextAsset(asset)
                    .Build();

                var task = provider.LoadAsync().AsTask();
                yield return WaitForTask(task);

                Assert.That(task.Result.Payload, Is.EqualTo("runtime-text-asset"));
            }
            finally
            {
                UnityEngine.Object.Destroy(asset);
            }
        }

        [UnityTest]
        public IEnumerator ResourcesLoader_MissingAsset_ThrowsMasterDataLoadException()
        {
            var loader = new ResourcesMasterDataBinaryLoader();
            var task = loader.LoadAsync("__NonExistent_MasterSerializer_PlayMode_Asset__").AsTask();
            yield return WaitForTask(task);

            Assert.That(task.IsFaulted, Is.True);
            Assert.That(task.Exception!.InnerException, Is.InstanceOf<MasterDataLoadException>());
        }

        [UnityTest]
        public IEnumerator ResourcesLoader_CanceledToken_CancelsBeforeOrDuringLoad()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var loader = new ResourcesMasterDataBinaryLoader();
            Assert.Throws<OperationCanceledException>(() => _ = loader.LoadAsync("AnyResourcePath", cts.Token));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReloadAsync_WhenLoaderFails_PreservesPreviousDatabase()
        {
            var shouldFail = false;
            using var provider = MasterDataProvider
                .Create(bytes => new FakeDb(Encoding.UTF8.GetString(bytes)))
                .WithKey("PlayModeReloadMaster")
                .WithLoader(
                    async (_, ct) =>
                    {
                        await Task.Delay(10, ct);
                        if (shouldFail)
                        {
                            throw new InvalidOperationException("Simulated reload failure.");
                        }

                        return Encoding.UTF8.GetBytes("initial-v1");
                    }
                )
                .Build();

            var loadTask = provider.LoadAsync().AsTask();
            yield return WaitForTask(loadTask);
            var initialDb = loadTask.Result;
            Assert.That(initialDb.Payload, Is.EqualTo("initial-v1"));

            shouldFail = true;
            var reloadTask = provider.ReloadAsync().AsTask();
            yield return WaitForTask(reloadTask);

            Assert.That(reloadTask.IsFaulted, Is.True);
            Assert.That(reloadTask.Exception!.InnerException, Is.InstanceOf<MasterDataLoadException>());
            Assert.That(provider.IsLoaded, Is.True);
            Assert.That(provider.Database, Is.SameAs(initialDb));
            Assert.That(provider.LastError, Is.InstanceOf<MasterDataLoadException>());
        }
    }
}
