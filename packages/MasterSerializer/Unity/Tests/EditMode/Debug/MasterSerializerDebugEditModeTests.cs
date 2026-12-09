using System;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.MasterSerializer.Debug.Tests.EditMode
{
    public sealed class MasterSerializerDebugEditModeTests
    {
        sealed class FakeDb
        {
            public FakeDb(string text)
            {
                Text = text;
            }

            public string Text { get; }
        }

        static FakeDb Parse(byte[] bytes) => new FakeDb(Encoding.UTF8.GetString(bytes));

        [Test]
        public void BindDebug_CapturesAotSafeSnapshotStructure()
        {
            var payload = Encoding.UTF8.GetBytes("debug-payload");
            using var provider = MasterDataProvider.Create(Parse).WithKey("DebugMaster").WithBytes(payload).Build();

            using var hub = SignalHost.Create().Build();
            using var binding = provider.BindDebug(hub, sectionName: "master", controlPrefix: "master");

            hub.TryGetSection("master", out var before);
            Assert.That(before, Is.Not.Null);
            Assert.That(before!.Data.HasValue, Is.True);
            var beforeData = before.Data!.Value;
            Assert.That(beforeData.GetProperty("key").GetString(), Is.EqualTo("DebugMaster"));
            Assert.That(beforeData.GetProperty("isLoaded").GetBoolean(), Is.False);
            Assert.That(beforeData.GetProperty("lastByteCount").GetInt32(), Is.EqualTo(0));
            Assert.That(beforeData.GetProperty("loadCount").GetInt32(), Is.EqualTo(0));
            Assert.That(beforeData.GetProperty("lastLoadedAtUtc").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(beforeData.GetProperty("lastError").ValueKind, Is.EqualTo(JsonValueKind.Null));

            _ = provider.LoadAsync().GetAwaiter().GetResult();

            hub.TryGetSection("master", out var after);
            Assert.That(after, Is.Not.Null);
            var afterData = after!.Data!.Value;
            Assert.That(afterData.GetProperty("isLoaded").GetBoolean(), Is.True);
            Assert.That(afterData.GetProperty("lastByteCount").GetInt32(), Is.EqualTo(payload.Length));
            Assert.That(afterData.GetProperty("loadCount").GetInt32(), Is.EqualTo(1));
            Assert.That(afterData.GetProperty("lastLoadedAtUtc").ValueKind, Is.EqualTo(JsonValueKind.String));
            Assert.That(afterData.GetProperty("lastError").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }

        [Test]
        public async Task BindDebug_ReloadControl_UpdatesLoadCountAndLastError()
        {
            var shouldFail = false;
            var version = 0;
            using var provider = MasterDataProvider
                .Create(Parse)
                .WithKey("ReloadableMaster")
                .WithLoader(
                    (_, _) =>
                    {
                        if (shouldFail)
                        {
                            throw new InvalidOperationException("reload boom");
                        }

                        version++;
                        return new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"v{version}"));
                    }
                )
                .Build();

            using var hub = SignalHost.Create().Build();
            using var binding = provider.BindDebug(hub, sectionName: "master", controlPrefix: "master");

            _ = await hub.InvokeAsync("master.reload");
            Assert.That(hub.TryGetSection("master", out var loadedSec), Is.True);
            var loaded = loadedSec!.Data!.Value;
            Assert.That(loaded.GetProperty("isLoaded").GetBoolean(), Is.True);
            Assert.That(loaded.GetProperty("loadCount").GetInt32(), Is.EqualTo(1));
            Assert.That(loaded.GetProperty("lastError").ValueKind, Is.EqualTo(JsonValueKind.Null));

            shouldFail = true;
            _ = await hub.InvokeAsync("master.reload");
            Assert.That(hub.TryGetSection("master", out var failedSec), Is.True);
            var failed = failedSec!.Data!.Value;
            Assert.That(failed.GetProperty("isLoaded").GetBoolean(), Is.True);
            Assert.That(failed.GetProperty("lastError").ValueKind, Is.EqualTo(JsonValueKind.String));
            Assert.That(failed.GetProperty("lastError").GetString(), Does.Contain("ReloadableMaster"));
        }

        [Test]
        public async Task BindDebug_UnloadControl_UnloadsAndSwallowsObjectDisposedAfterDispose()
        {
            var provider = MasterDataProvider
                .Create(Parse)
                .WithKey("DisposeMaster")
                .WithBytes(Encoding.UTF8.GetBytes("data"))
                .Build();

            using var hub = SignalHost.Create().Build();
            using var binding = provider.BindDebug(hub, sectionName: "master", controlPrefix: "master");

            _ = await provider.LoadAsync();
            Assert.That(provider.IsLoaded, Is.True);

            _ = await hub.InvokeAsync("master.unload");
            Assert.That(provider.IsLoaded, Is.False);

            provider.Dispose();
            _ = await hub.InvokeAsync("master.unload");
        }
    }
}
