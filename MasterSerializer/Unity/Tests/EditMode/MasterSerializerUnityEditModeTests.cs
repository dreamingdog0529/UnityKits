using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using MasterMemory;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.MasterSerializer.Csv;
using UnityKits.MasterSerializer.Editor;
using UnityKits.MasterSerializer.Schema;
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

        sealed class FakeRow
        {
            public FakeRow(int id, string name)
            {
                Id = id;
                Name = name;
            }

            public int Id { get; }

            public string Name { get; }
        }

        sealed class FakeRegistryProvider : IMasterTableRegistryProvider
        {
            readonly IReadOnlyList<IMasterRegistry> _registries;

            public FakeRegistryProvider(IReadOnlyList<IMasterRegistry> registries)
            {
                _registries = registries;
            }

            public IReadOnlyList<IMasterRegistry> GetRegistries() => _registries;

            public DatabaseBuilderBase CreateDatabaseBuilder() =>
                throw new NotSupportedException("DatabaseBuilder is not required for CSV sync/validate/export tests.");

            public void ValidateBinary(ReadOnlyMemory<byte> binary) { }
        }

        static FakeDb Parse(byte[] bytes) => new FakeDb(Encoding.UTF8.GetString(bytes));

        static MasterSchema CreateItemSchema() =>
            new MasterSchema(
                "Item",
                "Id",
                new[]
                {
                    new MasterColumn("Id", MasterValueType.Int32, isPrimaryKey: true),
                    new MasterColumn(
                        "Name",
                        MasterValueType.String,
                        constraints: new MasterFieldConstraints(IsRequired: true)
                    ),
                }
            );

        static bool TryParseFakeRow(
            in TableRow row,
            [MaybeNullWhen(false)] out FakeRow value,
            ICollection<ValidationProblem> problems
        )
        {
            var idText = row[0].RawText.Trim();
            var nameText = row[1].RawText.Trim();
            var valid = true;
            if (!int.TryParse(idText, out var id))
            {
                problems.Add(new ValidationProblem("Item", row.RowNumber, "Id", "TypeMismatch", "Invalid Id."));
                valid = false;
            }

            if (string.IsNullOrEmpty(nameText))
            {
                problems.Add(new ValidationProblem("Item", row.RowNumber, "Name", "Required", "Name is required."));
                valid = false;
            }

            value = valid ? new FakeRow(id, nameText) : default;
            return valid;
        }

        static IMasterRegistry CreateItemRegistry()
        {
            var schema = CreateItemSchema();
            var definition = new MasterTableDefinition<FakeRow>(schema, TryParseFakeRow);

            return MasterRegistry
                .CreateBuilder<DatabaseBuilderBase>("Game")
                .Add(definition, static (_, _) => { })
                .Build();
        }

        [Test]
        public void TextAssetLoader_LoadsMasterDataSynchronously()
        {
            var textAsset = new TextAsset("unity-master-v1");
            try
            {
                textAsset.name = "GameMaster";
                using var provider = MasterDataProvider.Create(Parse).WithTextAsset(textAsset).Build();

                var task = provider.LoadAsync();
                Assert.That(task.IsCompletedSuccessfully, Is.True);
                var db = task.Result;
                Assert.That(db.Text, Is.EqualTo("unity-master-v1"));
                Assert.That(provider.Key, Is.EqualTo("GameMaster"));
                Assert.That(provider.IsLoaded, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(textAsset);
            }
        }

        [Test]
        public void TextAssetLoader_DestroyedAsset_ThrowsMasterDataLoadException()
        {
            var textAsset = new TextAsset("ephemeral");
            var loader = new TextAssetMasterDataBinaryLoader(textAsset);
            UnityEngine.Object.DestroyImmediate(textAsset);

            Assert.Throws<MasterDataLoadException>(() => _ = loader.LoadAsync("DestroyedKey"));
        }

        [Test]
        public void TextAssetLoader_CanceledToken_ThrowsOperationCanceledException()
        {
            var textAsset = new TextAsset("cancel-test");
            try
            {
                var loader = new TextAssetMasterDataBinaryLoader(textAsset);
                using var cts = new CancellationTokenSource();
                cts.Cancel();

                Assert.Throws<OperationCanceledException>(() => _ = loader.LoadAsync("CancelKey", cts.Token));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(textAsset);
            }
        }

        [Test]
        public void ResourcesLoader_EmptyOrWhitespaceKey_ThrowsArgumentException()
        {
            var loader = new ResourcesMasterDataBinaryLoader();
            Assert.Throws<ArgumentException>(() => _ = loader.LoadAsync(string.Empty));
            Assert.Throws<ArgumentException>(() => _ = loader.LoadAsync("   "));
        }

        [Test]
        public void ResourcesLoader_CanceledToken_ThrowsOperationCanceledException()
        {
            var loader = new ResourcesMasterDataBinaryLoader();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.Throws<OperationCanceledException>(() => _ = loader.LoadAsync("MasterData", cts.Token));
        }

        [UnityTest]
        public IEnumerator ResourcesLoader_MissingAsset_ThrowsMasterDataLoadException()
        {
            var loader = new ResourcesMasterDataBinaryLoader();
            var task = loader.LoadAsync("__NonExistent_MasterSerializer_EditMode_Asset__").AsTask();
            var sw = Stopwatch.StartNew();
            while (!task.IsCompleted)
            {
                if (sw.Elapsed > TimeSpan.FromSeconds(5))
                {
                    Assert.Fail("ResourcesMasterDataBinaryLoader.LoadAsync timed out.");
                }

                yield return null;
            }

            Assert.That(task.IsFaulted, Is.True);
            Assert.That(task.Exception!.InnerException, Is.InstanceOf<MasterDataLoadException>());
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

#if UNITYKITS_MASTERSERIALIZER_ADDRESSABLES
        [Test]
        public void AddressablesAdapter_ConfiguresAddressablesLoader()
        {
            using var provider = MasterDataProvider.Create(Parse).WithAddressables("NonExistentAddress").Build();
            Assert.That(provider.Key, Is.EqualTo("NonExistentAddress"));
            Assert.That(provider.IsLoaded, Is.False);
        }
#endif

        [TestCase("../Outside/MasterData.bytes")]
        [TestCase("Assets/../Outside/MasterData.bytes")]
        [TestCase("Assets/MasterData/../../Evil.bytes")]
        [TestCase("MasterData/MasterData.bytes")]
        [TestCase("/tmp/MasterData.bytes")]
        [TestCase("   ")]
        public void MasterDataAddressableRegistrar_WriteAndRegister_RejectsInvalidOrTraversalPath(string invalidPath)
        {
            var registrarType = typeof(MasterDataImporter).Assembly.GetType(
                "UnityKits.MasterSerializer.Editor.MasterDataAddressableRegistrar"
            );
            Assert.That(registrarType, Is.Not.Null);

            var method = registrarType!.GetMethod("WriteAndRegister", BindingFlags.Public | BindingFlags.Static);
            Assert.That(method, Is.Not.Null);

            ReadOnlyMemory<byte> payload = Encoding.UTF8.GetBytes("test-binary");
            var ex = Assert.Throws<TargetInvocationException>(() =>
                method!.Invoke(null, new object[] { payload, invalidPath, "MasterData" })
            );
            Assert.That(ex!.InnerException, Is.InstanceOf<ArgumentException>());
        }

        [Test]
        public void CsvTableStore_SyncsAndReadsInEditor()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"ms-unity-csv-{Guid.NewGuid():N}");
            try
            {
                var store = new CsvTableStore(tempDir);
                var schema = CreateItemSchema();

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

        [UnityTest]
        public IEnumerator MasterDataImporter_CsvSyncValidateAndExportManifest_WorkEndToEnd()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"ms-unity-importer-{Guid.NewGuid():N}");
            var csvDir = Path.Combine(tempDir, "csv");
            var manifestPath = Path.Combine(tempDir, "master-schema.json");
            var settings = ScriptableObject.CreateInstance<MasterDataImportSettings>();
            try
            {
                var serialized = new SerializedObject(settings);
                serialized.FindProperty("_storeKind")!.enumValueIndex = (int)MasterStoreKind.Csv;
                serialized.FindProperty("_csvRootDirectory")!.stringValue = csvDir;
                serialized.FindProperty("_schemaManifestPath")!.stringValue = manifestPath;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                var registryProvider = new FakeRegistryProvider(new[] { CreateItemRegistry() });
                var importer = new MasterDataImporter(settings, registryProvider);

                var syncTask = importer.SyncTemplatesAsync(TemplateSyncMode.CreateOnly);
                var sw = Stopwatch.StartNew();
                while (!syncTask.IsCompleted)
                {
                    if (sw.Elapsed > TimeSpan.FromSeconds(5))
                    {
                        Assert.Fail("SyncTemplatesAsync timed out.");
                    }

                    yield return null;
                }

                var synced = syncTask.GetAwaiter().GetResult();
                Assert.That(synced.Count, Is.EqualTo(1));
                Assert.That(synced[0].Action, Is.EqualTo(TemplateSyncAction.Created));

                var csvPath = importer.GetCsvPath("Item");
                File.WriteAllText(csvPath, "Id,Name\n1,Potion\n2,Ether\n", new UTF8Encoding(false));

                var validateTask = importer.ValidateAsync();
                sw.Restart();
                while (!validateTask.IsCompleted)
                {
                    if (sw.Elapsed > TimeSpan.FromSeconds(5))
                    {
                        Assert.Fail("ValidateAsync timed out.");
                    }

                    yield return null;
                }

                var report = validateTask.GetAwaiter().GetResult();
                Assert.That(report.IsValid, Is.True);

                File.WriteAllText(csvPath, "Id,Name\n1,\n", new UTF8Encoding(false));
                var invalidValidateTask = importer.ValidateAsync();
                sw.Restart();
                while (!invalidValidateTask.IsCompleted)
                {
                    if (sw.Elapsed > TimeSpan.FromSeconds(5))
                    {
                        Assert.Fail("ValidateAsync (invalid) timed out.");
                    }

                    yield return null;
                }

                var invalidReport = invalidValidateTask.GetAwaiter().GetResult();
                Assert.That(invalidReport.IsValid, Is.False);
                Assert.That(invalidReport.Problems.Count, Is.EqualTo(1));

                var exportTask = importer.ExportSchemaManifestAsync();
                sw.Restart();
                while (!exportTask.IsCompleted)
                {
                    if (sw.Elapsed > TimeSpan.FromSeconds(5))
                    {
                        Assert.Fail("ExportSchemaManifestAsync timed out.");
                    }

                    yield return null;
                }

                var exportedPath = exportTask.GetAwaiter().GetResult();
                Assert.That(exportedPath, Is.EqualTo(manifestPath));
                Assert.That(File.Exists(manifestPath), Is.True);

                var schemas = MasterSchemaManifest.Deserialize(File.ReadAllText(manifestPath));
                Assert.That(schemas.Count, Is.EqualTo(1));
                Assert.That(schemas[0].TableName, Is.EqualTo("Item"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }
    }
}
