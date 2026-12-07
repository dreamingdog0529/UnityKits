using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.MasterSerializer.Csv;
using UnityKits.MasterSerializer.Schema;
#if UNITYKITS_MASTERSERIALIZER_R3
using R3;
#endif
#if UNITYKITS_MASTERSERIALIZER_VCONTAINER
using VContainer;
#endif
#if UNITYKITS_MASTERSERIALIZER_DEBUG
using UnityKits.Debug;
using UnityKits.MasterSerializer.Debug;
#endif
#if UNITYKITS_MASTERSERIALIZER_ADDRESSABLES
using UnityKits.MasterSerializer.Addressables;
#endif

namespace UnityKits.MasterSerializer.Unity.Tests.EditMode
{
    public sealed class MasterSerializerUnityEditModeTests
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
        public void TextAssetLoader_LoadsMasterDataSynchronously()
        {
            var textAsset = new TextAsset("unity-master-v1");
            textAsset.name = "GameMaster";
            using var provider = MasterDataProvider.Create(Parse).WithTextAsset(textAsset).Build();

            var task = provider.LoadAsync();
            Assert.That(task.IsCompletedSuccessfully, Is.True);
            var db = task.Result;
            Assert.That(db.Text, Is.EqualTo("unity-master-v1"));
            Assert.That(provider.Key, Is.EqualTo("GameMaster"));
            Assert.That(provider.IsLoaded, Is.True);
        }

        [Test]
        public void RuntimeSettings_ConfiguresProviderKey()
        {
            var settings = ScriptableObject.CreateInstance<MasterDataRuntimeSettings>();
            try
            {
                using var provider = MasterDataProvider
                    .Create(Parse)
                    .WithRuntimeSettings(settings)
                    .WithBytes(Encoding.UTF8.GetBytes("ok"))
                    .Build();

                Assert.That(provider.Key, Is.EqualTo("MasterData"));
                Assert.That(provider.LoadAsync().Result.Text, Is.EqualTo("ok"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

#if UNITYKITS_MASTERSERIALIZER_R3
        [Test]
        public void R3Adapter_ObservesLoadAndUnload()
        {
            using var provider = MasterDataProvider.Create(Parse).WithBytes(Encoding.UTF8.GetBytes("r3-data")).Build();

            var states = new List<bool>();
            var values = new List<string>();
            using var s1 = provider.ObserveIsLoaded().Subscribe(v => states.Add(v));
            using var s2 = provider.ObserveDatabase().Subscribe(db => values.Add(db.Text));

            _ = provider.LoadAsync().Result;
            provider.Unload();

            Assert.That(states, Is.EqualTo(new[] { false, true, false }));
            Assert.That(values, Is.EqualTo(new[] { "r3-data" }));
        }
#endif

#if UNITYKITS_MASTERSERIALIZER_VCONTAINER
        sealed class CustomLoader : IMasterDataBinaryLoader
        {
            public ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default) =>
                new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"di:{key}"));
        }

        [Test]
        public void VContainerAdapter_RegistersProviderAndInterfaces()
        {
            var builder = new ContainerBuilder();
            builder.RegisterMasterData(Parse).WithAddress("DiMaster").WithLoader<CustomLoader>();

            using var resolver = builder.Build();
            var concrete = resolver.Resolve<MasterDataProvider<FakeDb>>();
            var generic = resolver.Resolve<IMasterDataProvider<FakeDb>>();
            var untyped = resolver.Resolve<IMasterDataProvider>();

            Assert.That(generic, Is.SameAs(concrete));
            Assert.That(untyped, Is.SameAs(concrete));

            var db = concrete.LoadAsync().Result;
            Assert.That(db.Text, Is.EqualTo("di:DiMaster"));
        }
#endif

#if UNITYKITS_MASTERSERIALIZER_DEBUG
        [Test]
        public void DebugAdapter_CapturesSnapshotAndHandlesUnloadControl()
        {
            using var provider = MasterDataProvider
                .Create(Parse)
                .WithKey("DebugMaster")
                .WithBytes(Encoding.UTF8.GetBytes("debug-payload"))
                .Build();

            var hub = new DebugHub();
            using var binding = provider.BindDebug(hub, sectionName: "master", controlPrefix: "master");

            _ = provider.LoadAsync().Result;
            var section = hub.CaptureSection("master");
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            var data = section.Data!.Value;
            Assert.That(data.GetProperty("key").GetString(), Is.EqualTo("DebugMaster"));
            Assert.That(data.GetProperty("isLoaded").GetBoolean(), Is.True);
            Assert.That(data.GetProperty("loadCount").GetInt32(), Is.EqualTo(1));

            _ = hub.Invoke("master.unload");
            Assert.That(provider.IsLoaded, Is.False);
        }
#endif

#if UNITYKITS_MASTERSERIALIZER_ADDRESSABLES
        [Test]
        public void AddressablesAdapter_ConfiguresAddressablesLoader()
        {
            using var provider = MasterDataProvider.Create(Parse).WithAddressables("NonExistentAddress").Build();
            Assert.That(provider.Key, Is.EqualTo("NonExistentAddress"));
            Assert.That(provider.IsLoaded, Is.False);
        }
#endif

        [Test]
        public void CsvTableStore_SyncsAndReadsInEditor()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"ms-unity-csv-{Guid.NewGuid():N}");
            try
            {
                var store = new CsvTableStore(tempDir);
                var schema = new MasterSchema(
                    "Item",
                    "Id",
                    new[]
                    {
                        new MasterColumn("Id", MasterValueType.Int32, isPrimaryKey: true),
                        new MasterColumn("Name", MasterValueType.String),
                    }
                );

                var sync = store.SyncTemplateAsync(schema, TemplateSyncMode.CreateOnly).GetAwaiter().GetResult();
                Assert.That(sync.Action, Is.EqualTo(TemplateSyncAction.Created));

                var table = store.ReadTableAsync(schema).GetAwaiter().GetResult();
                Assert.That(table.Headers, Is.EqualTo(new[] { "Id", "Name" }));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }
    }
}
