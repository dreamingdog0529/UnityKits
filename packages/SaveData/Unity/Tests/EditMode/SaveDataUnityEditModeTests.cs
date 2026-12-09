using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using MemoryPack;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityKits.Debug;
using UnityKits.SaveData.Debug;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Schema;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Unity;
using UnityKits.SaveData.VContainer;
using VContainer;

namespace UnityKits.SaveData.Unity.Tests.EditMode
{
    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class UnityTestProfile
    {
        [MemoryPackOrder(0)]
        public string Name { get; set; } = "Hero";

        [MemoryPackOrder(1)]
        public int Level { get; set; } = 1;
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class UnityTestItem
    {
        [PlayerDataKey]
        [MemoryPackOrder(0)]
        public string Id { get; set; } = string.Empty;

        [MemoryPackOrder(1)]
        public int Count { get; set; }
    }

    [PlayerDataSession]
    [PlayerDataSingle(typeof(UnityTestProfile), "Profile")]
    [PlayerDataCollection(typeof(UnityTestItem), "Items")]
    public sealed partial class UnityTestSession { }

    [PlayerDataSession]
    [PlayerDataSingle(typeof(UnityTestProfile), "Profile")]
    public sealed partial class UnitySecondTestSession { }

    public sealed class SaveDataUnityEditModeTests
    {
        private string _relativeFolder = null!;
        private string _fullPath = null!;

        [SetUp]
        public void SetUp()
        {
            _relativeFolder = "SaveDataUnityTests_" + Guid.NewGuid().ToString("N");
            _fullPath = Path.Combine(Application.persistentDataPath, _relativeFolder);
            LiveSessionRegistry.ClearForTests();
        }

        [TearDown]
        public void TearDown()
        {
            LiveSessionRegistry.ClearForTests();
            if (Directory.Exists(_fullPath))
                Directory.Delete(_fullPath, recursive: true);
        }

        [Test]
        public async Task UnitySaveBackend_FluentSlotCompressedEncrypted_RoundTripsGeneratedSession()
        {
            var key = new byte[32];
            for (var i = 0; i < key.Length; i++)
                key[i] = (byte)(i + 10);

            using (
                var writerBackend = UnitySaveBackend
                    .Create(_relativeFolder)
                    .WithSlot(1)
                    .WithCompression()
                    .WithEncryption(key)
            )
            {
                await using var writer = await UnityTestSession.OpenAsync(writerBackend);
                writer.Profile.Replace(new UnityTestProfile { Name = "UnityHero", Level = 42 });
                writer.Items.Upsert(new UnityTestItem { Id = "elixir", Count = 3 });
                await writer.CommitAsync();
            }

            using (
                var readerBackend = UnitySaveBackend
                    .Create(_relativeFolder)
                    .WithSlot(1)
                    .WithCompression()
                    .WithEncryption(key)
            )
            {
                await using var reader = await UnityTestSession.OpenAsync(readerBackend);
                Assert.That(reader.IsLoaded, Is.True);
                Assert.That(reader.Profile.Value.Name, Is.EqualTo("UnityHero"));
                Assert.That(reader.Profile.Value.Level, Is.EqualTo(42));
                Assert.That(reader.Items["elixir"].Count, Is.EqualTo(3));
            }
        }

        [Test]
        public void PlayerDataAutoSave_Configuration_SetsProperties()
        {
            var go = new GameObject("AutoSaveTest");
            try
            {
                var session = new UnityTestSession(SaveBackend.InMemory());
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.Bind(session);
                autoSave.IntervalSeconds = 15f;
                autoSave.CommitOnPause = false;
                autoSave.CommitOnQuit = true;

                Assert.That(autoSave.IntervalSeconds, Is.EqualTo(15f));
                Assert.That(autoSave.CommitOnPause, Is.False);
                Assert.That(autoSave.CommitOnQuit, Is.True);
                Assert.Throws<ArgumentOutOfRangeException>(() => autoSave.IntervalSeconds = -1f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void LiveSessionRegistry_RegisterAndDispose_UpdatesEntries()
        {
            var session = new UnityTestSession(SaveBackend.InMemory());
            var changeCount = 0;
            Action handler = () => changeCount++;
            LiveSessionRegistry.Changed += handler;
            try
            {
                using (LiveSessionRegistry.Register("TestSlot", session))
                {
                    Assert.That(LiveSessionRegistry.Entries.Count, Is.EqualTo(1));
                    Assert.That(LiveSessionRegistry.Entries[0].Name, Is.EqualTo("TestSlot"));
                    Assert.That(LiveSessionRegistry.Entries[0].Session, Is.SameAs(session));
                }

                Assert.That(LiveSessionRegistry.Entries, Is.Empty);
                Assert.That(changeCount, Is.EqualTo(2));
            }
            finally
            {
                LiveSessionRegistry.Changed -= handler;
            }
        }

        [Test]
        public async Task R3Adapter_ObserveExtensions_WorkInUnity()
        {
            var session = new UnityTestSession(SaveBackend.InMemory());
            var levels = new List<int>();
            var itemCounts = new List<int>();
            var dirtyStates = new List<bool>();

            using var s1 = session.Profile.ObserveValue().Subscribe(p => levels.Add(p.Level));
            using var s2 = session.Items.ObserveCount().Subscribe(itemCounts.Add);
            using var s3 = session.ObserveIsDirty().Subscribe(dirtyStates.Add);

            session.Profile.Replace(new UnityTestProfile { Name = "R3Hero", Level = 9 });
            session.Items.Upsert(new UnityTestItem { Id = "key", Count = 1 });
            await session.CommitAsync();

            Assert.That(levels, Is.EqualTo(new[] { 1, 9 }));
            Assert.That(itemCounts, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(dirtyStates, Is.EqualTo(new[] { false, true, false }));
        }

        [Test]
        public async Task VContainerAdapter_RegisterSaveData_ResolvesSessionAndAppliesValidators()
        {
            var validated = 0;
            var builder = new ContainerBuilder();
            builder
                .RegisterSaveData<UnityTestSession>()
                .WithInMemoryBackend()
                .WithCompression()
                .WithValidator(_ => validated++);

            using var container = builder.Build();
            var session = container.Resolve<UnityTestSession>();
            var asInterface = container.Resolve<ISaveSession>();

            Assert.That(asInterface, Is.SameAs(session));

            session.Profile.Replace(new UnityTestProfile { Name = "DiHero", Level = 5 });
            await session.CommitAsync();
            Assert.That(validated, Is.EqualTo(1));
        }

        [Test]
        public async Task DebugAdapter_BindDebug_CapturesSnapshotAndInvokesResetControl()
        {
            var hub = new DebugHub();
            var session = new UnityTestSession(SaveBackend.InMemory());
            using var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            await session.LoadAsync();
            session.Profile.Replace(new UnityTestProfile { Name = "DebugHero", Level = 33 });

            var section = hub.CaptureSection("savedata");
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            var elem = section.Data!.Value;
            Assert.That(elem.GetProperty("isLoaded").GetBoolean(), Is.True);
            Assert.That(elem.GetProperty("isDirty").GetBoolean(), Is.True);
            Assert.That(elem.GetProperty("loadCount").GetInt32(), Is.EqualTo(1));

            var result = hub.Invoke("savedata.resetToDefaults");
            Assert.That(result.IsSuccess, Is.True);

            Assert.That(session.Profile.Value.Name, Is.EqualTo("Hero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(1));
        }

        [Test]
        public void UnitySaveBackend_PathTraversalAndRootedPath_ThrowArgumentException()
        {
            Assert.Throws<ArgumentException>(() => UnitySaveBackend.Create("../escape"));
            Assert.Throws<ArgumentException>(() => UnitySaveBackend.Create("sub/../../escape"));
            Assert.Throws<ArgumentException>(() => UnitySaveBackend.Create(Path.GetTempPath()));
        }

        [Test]
        public void PlayerDataAutoSave_InvalidIntervalOrNullSession_Throws()
        {
            var go = new GameObject("AutoSaveValidationTest");
            try
            {
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                Assert.Throws<ArgumentOutOfRangeException>(() => autoSave.IntervalSeconds = float.NaN);
                Assert.Throws<ArgumentOutOfRangeException>(() => autoSave.IntervalSeconds = float.PositiveInfinity);
                Assert.Throws<ArgumentOutOfRangeException>(() => autoSave.IntervalSeconds = float.NegativeInfinity);
                Assert.Throws<ArgumentNullException>(() => autoSave.Bind(null!));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task VContainerAdapter_TwoSessionTypes_UseIndependentBackends()
        {
            var builder = new ContainerBuilder();
            builder.RegisterSaveData<UnityTestSession>().WithInMemoryBackend();
            builder.RegisterSaveData<UnitySecondTestSession>().WithInMemoryBackend();

            using var container = builder.Build();
            var first = container.Resolve<UnityTestSession>();
            var second = container.Resolve<UnitySecondTestSession>();

            first.Profile.Replace(new UnityTestProfile { Name = "FirstOnly", Level = 10 });
            await first.CommitAsync();
            await second.LoadAsync();

            Assert.That(second.Profile.Value.Name, Is.EqualTo("Hero"));
            Assert.That(second.Profile.Value.Level, Is.EqualTo(1));
        }

        [Test]
        public async Task DebugAdapter_BindDebug_CommitReloadAndDisposeCleanup()
        {
            var hub = new DebugHub();
            var backend = SaveBackend.InMemory();
            var session = new UnityTestSession(backend);
            var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            session.Profile.Replace(new UnityTestProfile { Name = "CommittedHero", Level = 12 });
            var commitResult = hub.Invoke("savedata.commit");
            Assert.That(commitResult.IsSuccess, Is.True);
            await Task.Delay(20);
            Assert.That(session.IsDirty, Is.False);

            session.Profile.Replace(new UnityTestProfile { Name = "UnsavedHero", Level = 99 });
            Assert.That(session.IsDirty, Is.True);

            var reloadResult = hub.Invoke("savedata.reload");
            Assert.That(reloadResult.IsSuccess, Is.True);
            await Task.Delay(20);
            Assert.That(session.Profile.Value.Name, Is.EqualTo("CommittedHero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(12));

            var resetResult = hub.Invoke("savedata.resetToDefaults");
            Assert.That(resetResult.IsSuccess, Is.True);
            Assert.That(session.Profile.Value.Name, Is.EqualTo("Hero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(1));

            binding.Dispose();

            Assert.That(hub.CaptureSection("savedata"), Is.Null);
            Assert.That(hub.Invoke("savedata.commit").IsSuccess, Is.False);
            Assert.That(hub.Invoke("savedata.reload").IsSuccess, Is.False);
            Assert.That(hub.Invoke("savedata.resetToDefaults").IsSuccess, Is.False);
        }
    }
}
