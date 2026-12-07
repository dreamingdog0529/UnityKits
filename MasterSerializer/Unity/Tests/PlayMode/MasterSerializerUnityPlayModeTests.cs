using System.Collections;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.MasterSerializer.Unity.Tests.PlayMode
{
    public sealed class MasterSerializerUnityPlayModeTests
    {
        sealed class FakeDb
        {
            public FakeDb(string payload)
            {
                Payload = payload;
            }

            public string Payload { get; }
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
            while (!loadTask.IsCompleted)
            {
                yield return null;
            }

            Assert.That(loadTask.Result.Payload, Is.EqualTo("play-v1"));
            Assert.That(provider.LoadCount, Is.EqualTo(1));

            var reloadTask = provider.ReloadAsync().AsTask();
            while (!reloadTask.IsCompleted)
            {
                yield return null;
            }

            Assert.That(reloadTask.Result.Payload, Is.EqualTo("play-v2"));
            Assert.That(provider.LoadCount, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator TextAssetLoader_WorksInPlayMode()
        {
            var asset = new TextAsset("runtime-text-asset");
            using var provider = MasterDataProvider
                .Create(bytes => new FakeDb(Encoding.UTF8.GetString(bytes)))
                .WithTextAsset(asset)
                .Build();

            var task = provider.LoadAsync().AsTask();
            while (!task.IsCompleted)
            {
                yield return null;
            }

            Assert.That(task.Result.Payload, Is.EqualTo("runtime-text-asset"));
        }
    }
}
