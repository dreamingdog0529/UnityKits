using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MemoryPack;
using NUnit.Framework;
using R3;
using UnityEngine;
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
        public async Task PlayerDataAutoSave_WorkerThreadFirstDirtyUpdate_PositiveIntervalSavesOnce()
        {
            var go = new GameObject("AutoSaveWorkerDirtyTest");
            try
            {
                var backend = new ControllableSaveBackend();
                var session = new UnityTestSession(backend);
                var context = new CapturingSynchronizationContext();
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.MainThreadContextOverrideForTests = context;
                autoSave.ForegroundCheckpointOverrideForTests = false;
                autoSave.IntervalSeconds = 1f;
                autoSave.Bind(session);

                await Task.Run(() => session.Profile.Replace(new UnityTestProfile { Name = "WorkerHero", Level = 12 }));

                Assert.That(context.PostCount, Is.EqualTo(1));
                context.DrainAll();

                autoSave.TickForTests(0.4f);
                Assert.That(backend.WriteAttemptCount, Is.EqualTo(0));

                autoSave.TickForTests(0.6f);
                var commitTask = autoSave.GetInFlightCommitTaskForTests();
                if (commitTask is not null)
                    await WaitWithTimeoutAsync(commitTask);

                Assert.That(backend.WriteAttemptCount, Is.EqualTo(1));
                Assert.That(backend.SuccessfulWriteCount, Is.EqualTo(1));
                Assert.That(session.IsDirty, Is.False);

                autoSave.TickForTests(2f);
                Assert.That(backend.WriteAttemptCount, Is.EqualTo(1));

                await using var reloaded = await UnityTestSession.OpenAsync(backend);
                Assert.That(reloaded.Profile.Value.Name, Is.EqualTo("WorkerHero"));
                Assert.That(reloaded.Profile.Value.Level, Is.EqualTo(12));
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task PlayerDataAutoSave_WorkerThreadLateNotificationAfterDestroy_NoUnityApiOrException()
        {
            var go = new GameObject("AutoSaveDestroyRaceTest");
            var backend = new ControllableSaveBackend();
            var session = new UnityTestSession(backend);
            var context = new CapturingSynchronizationContext();

            try
            {
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.MainThreadContextOverrideForTests = context;
                autoSave.ForegroundCheckpointOverrideForTests = true;
                autoSave.IntervalSeconds = 1f;
                autoSave.Bind(session);

                await Task.Run(() =>
                    session.Profile.Replace(new UnityTestProfile { Name = "QueuedBeforeDestroy", Level = 2 })
                );
                Assert.That(context.PostCount, Is.EqualTo(1));

                UnityEngine.Object.DestroyImmediate(go);
                go = null!;

                Assert.DoesNotThrow(() => context.DrainAll());

                await Task.Run(() =>
                    session.Profile.Replace(new UnityTestProfile { Name = "AfterDestroy", Level = 3 })
                );
                Assert.That(context.PostCount, Is.EqualTo(1));
                Assert.That(backend.WriteAttemptCount, Is.EqualTo(0));
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task PlayerDataAutoSave_RebindWhileInFlight_PauseOnNewSessionStillSavesNewSessionOnce()
        {
            var go = new GameObject("AutoSaveRebindPauseTest");
            try
            {
                var writeAStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseWriteA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var writeBCompleted = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );

                var backendA = new ControllableSaveBackend(
                    async (_, _) =>
                    {
                        writeAStarted.TrySetResult(true);
                        await releaseWriteA.Task.ConfigureAwait(false);
                    }
                );
                var backendB = new ControllableSaveBackend(
                    (_, _) => Task.CompletedTask,
                    () => writeBCompleted.TrySetResult(true)
                );

                var sessionA = new UnityTestSession(backendA);
                var sessionB = new UnityTestSession(backendB);

                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.IntervalSeconds = 0f;
                autoSave.CommitOnPause = true;
                autoSave.Bind(sessionA);

                sessionA.Profile.Replace(new UnityTestProfile { Name = "SessionA", Level = 10 });
                autoSave.SimulateApplicationPauseForTests(true);
                await WaitWithTimeoutAsync(writeAStarted.Task);

                autoSave.Bind(sessionB);
                sessionB.Profile.Replace(new UnityTestProfile { Name = "SessionB", Level = 20 });
                autoSave.SimulateApplicationPauseForTests(true);

                Assert.That(backendB.WriteAttemptCount, Is.EqualTo(0));

                releaseWriteA.TrySetResult(true);
                await WaitWithTimeoutAsync(writeBCompleted.Task);
                await WaitWithTimeoutAsync(autoSave.FlushAsync());

                Assert.That(backendA.SuccessfulWriteCount, Is.EqualTo(1));
                Assert.That(backendB.SuccessfulWriteCount, Is.EqualTo(1));
                Assert.That(sessionB.IsDirty, Is.False);

                await using var reloadedB = await UnityTestSession.OpenAsync(backendB);
                Assert.That(reloadedB.Profile.Value.Name, Is.EqualTo("SessionB"));
                Assert.That(reloadedB.Profile.Value.Level, Is.EqualTo(20));
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task PlayerDataAutoSave_RebindWhileInFlight_PendingRequestFromPreviousGenerationDoesNotWriteNewSession()
        {
            var go = new GameObject("AutoSaveRebindIsolationTest");
            try
            {
                var writeAStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseWriteA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                var backendA = new ControllableSaveBackend(
                    async (_, _) =>
                    {
                        writeAStarted.TrySetResult(true);
                        await releaseWriteA.Task.ConfigureAwait(false);
                    }
                );
                var backendB = new ControllableSaveBackend();

                var sessionA = new UnityTestSession(backendA);
                var sessionB = new UnityTestSession(backendB);

                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.IntervalSeconds = 0f;
                autoSave.CommitOnPause = true;
                autoSave.Bind(sessionA);

                sessionA.Profile.Replace(new UnityTestProfile { Name = "SessionA1", Level = 10 });
                autoSave.SimulateApplicationPauseForTests(true);
                await WaitWithTimeoutAsync(writeAStarted.Task);

                sessionA.Profile.Replace(new UnityTestProfile { Name = "SessionA2", Level = 11 });
                autoSave.SimulateApplicationPauseForTests(true);

                var inFlightTaskA = autoSave.GetInFlightCommitTaskForTests();
                Assert.That(inFlightTaskA, Is.Not.Null);

                sessionB.Profile.Replace(new UnityTestProfile { Name = "SessionBDirty", Level = 99 });
                autoSave.Bind(sessionB);

                releaseWriteA.TrySetResult(true);
                await WaitWithTimeoutAsync(inFlightTaskA!);

                Assert.That(autoSave.HasInFlightCommitForTests, Is.False);
                Assert.That(backendA.SuccessfulWriteCount, Is.EqualTo(1));
                Assert.That(backendB.WriteAttemptCount, Is.EqualTo(0));
                Assert.That(sessionB.IsDirty, Is.True);
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task PlayerDataAutoSave_IntervalZeroWithForegroundCheckpoint_NoAutomaticWritesButExplicitFlushWritesOnce()
        {
            var go = new GameObject("AutoSaveIntervalZeroTest");
            try
            {
                var backend = new ControllableSaveBackend();
                var session = new UnityTestSession(backend);
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.ForegroundCheckpointOverrideForTests = true;
                autoSave.IntervalSeconds = 0f;
                autoSave.CommitOnPause = true;
                autoSave.Bind(session);

                session.Profile.Replace(new UnityTestProfile { Name = "IntervalZero", Level = 5 });

                autoSave.TickForTests(0.016f);
                autoSave.TickForTests(10f);
                autoSave.TickForTests(60f);

                Assert.That(backend.WriteAttemptCount, Is.EqualTo(0));
                Assert.That(session.IsDirty, Is.True);

                await WaitWithTimeoutAsync(autoSave.FlushAsync());

                Assert.That(backend.WriteAttemptCount, Is.EqualTo(1));
                Assert.That(backend.SuccessfulWriteCount, Is.EqualTo(1));
                Assert.That(session.IsDirty, Is.False);
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task PlayerDataAutoSave_PositiveIntervalForegroundCheckpoint_SavesOnNextUpdateAndRequeuesIfMutatedInFlight()
        {
            var go = new GameObject("AutoSaveForegroundCheckpointTest");
            try
            {
                var write1Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseWrite1 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                var backend = new ControllableSaveBackend(
                    async (attempt, _) =>
                    {
                        if (attempt == 1)
                        {
                            write1Started.TrySetResult(true);
                            await releaseWrite1.Task.ConfigureAwait(false);
                        }
                    }
                );
                var session = new UnityTestSession(backend);
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.ForegroundCheckpointOverrideForTests = true;
                autoSave.IntervalSeconds = 30f;
                autoSave.CommitOnPause = true;
                autoSave.Bind(session);

                session.Profile.Replace(new UnityTestProfile { Name = "CheckpointV1", Level = 1 });
                autoSave.TickForTests(0.016f);
                await WaitWithTimeoutAsync(write1Started.Task);

                var write1Task = autoSave.GetInFlightCommitTaskForTests();
                Assert.That(write1Task, Is.Not.Null);

                session.Profile.Replace(new UnityTestProfile { Name = "CheckpointV2", Level = 2 });
                releaseWrite1.TrySetResult(true);
                await WaitWithTimeoutAsync(write1Task!);

                Assert.That(session.IsDirty, Is.True);
                Assert.That(backend.SuccessfulWriteCount, Is.EqualTo(1));

                autoSave.TickForTests(0.016f);
                var write2Task = autoSave.GetInFlightCommitTaskForTests();
                if (write2Task is not null)
                    await WaitWithTimeoutAsync(write2Task);

                Assert.That(backend.SuccessfulWriteCount, Is.EqualTo(2));
                Assert.That(session.IsDirty, Is.False);

                await using var reloaded = await UnityTestSession.OpenAsync(backend);
                Assert.That(reloaded.Profile.Value.Name, Is.EqualTo("CheckpointV2"));
                Assert.That(reloaded.Profile.Value.Level, Is.EqualTo(2));
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task PlayerDataAutoSave_FailedPauseCommit_NotTreatedAsSucceededAndRetriesOnResume()
        {
            var go = new GameObject("AutoSavePauseRetryTest");
            try
            {
                var shouldFail = true;
                var backend = new ControllableSaveBackend(
                    (_, _) =>
                    {
                        if (shouldFail)
                            return Task.FromException(new IOException("Simulated interrupted pause write."));
                        return Task.CompletedTask;
                    }
                );

                var session = new UnityTestSession(backend);
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.IntervalSeconds = 0f;
                autoSave.CommitOnPause = true;
                autoSave.Bind(session);

                session.Profile.Replace(new UnityTestProfile { Name = "ResumeSurvivor", Level = 77 });
                autoSave.SimulateApplicationPauseForTests(true);

                var failedTask = autoSave.GetInFlightCommitTaskForTests();
                if (failedTask is not null)
                    await WaitWithTimeoutAsync(failedTask);

                Assert.That(backend.WriteAttemptCount, Is.EqualTo(1));
                Assert.That(backend.SuccessfulWriteCount, Is.EqualTo(0));
                Assert.That(session.IsDirty, Is.True);
                Assert.That(autoSave.HasPendingRetryForTests, Is.True);
                Assert.That(autoSave.LastCommitFailedForTests, Is.True);

                shouldFail = false;
                autoSave.SimulateApplicationPauseForTests(false);

                var retryTask = autoSave.GetInFlightCommitTaskForTests();
                if (retryTask is not null)
                    await WaitWithTimeoutAsync(retryTask);

                Assert.That(backend.WriteAttemptCount, Is.EqualTo(2));
                Assert.That(backend.SuccessfulWriteCount, Is.EqualTo(1));
                Assert.That(session.IsDirty, Is.False);
                Assert.That(autoSave.HasPendingRetryForTests, Is.False);
                Assert.That(autoSave.LastCommitFailedForTests, Is.False);

                await using var reloaded = await UnityTestSession.OpenAsync(backend);
                Assert.That(reloaded.Profile.Value.Name, Is.EqualTo("ResumeSurvivor"));
                Assert.That(reloaded.Profile.Value.Level, Is.EqualTo(77));
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task PlayerDataAutoSave_FlushAsync_PropagatesFailureAndWaitsForInFlightFollowUpMutation()
        {
            var go = new GameObject("AutoSaveFlushObservableTest");
            try
            {
                var failFirst = true;
                var write2Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseWrite2 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var write3Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var releaseWrite3 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                var backend = new ControllableSaveBackend(
                    async (attempt, _) =>
                    {
                        if (attempt == 1 && failFirst)
                            throw new IOException("Simulated flush failure.");

                        if (attempt == 2)
                        {
                            write2Started.TrySetResult(true);
                            await releaseWrite2.Task.ConfigureAwait(false);
                        }
                        else if (attempt == 3)
                        {
                            write3Started.TrySetResult(true);
                            await releaseWrite3.Task.ConfigureAwait(false);
                        }
                    }
                );

                var session = new UnityTestSession(backend);
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.IntervalSeconds = 0f;
                autoSave.Bind(session);

                session.Profile.Replace(new UnityTestProfile { Name = "FlushV1", Level = 1 });
                Assert.ThrowsAsync<IOException>(async () => await WaitWithTimeoutAsync(autoSave.FlushAsync()));
                Assert.That(session.IsDirty, Is.True);

                failFirst = false;
                var firstFlush = autoSave.FlushAsync();
                await WaitWithTimeoutAsync(write2Started.Task);

                session.Profile.Replace(new UnityTestProfile { Name = "FlushV2", Level = 2 });
                var secondFlush = autoSave.FlushAsync();

                releaseWrite2.TrySetResult(true);
                await WaitWithTimeoutAsync(firstFlush);
                await WaitWithTimeoutAsync(write3Started.Task);
                Assert.That(secondFlush.IsCompleted, Is.False);

                releaseWrite3.TrySetResult(true);
                await WaitWithTimeoutAsync(secondFlush);

                Assert.That(backend.SuccessfulWriteCount, Is.EqualTo(2));
                Assert.That(session.IsDirty, Is.False);

                await using var reloaded = await UnityTestSession.OpenAsync(backend);
                Assert.That(reloaded.Profile.Value.Name, Is.EqualTo("FlushV2"));
                Assert.That(reloaded.Profile.Value.Level, Is.EqualTo(2));
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PlayerDataAutoSave_FlushAsync_UnboundThrowsInvalidOperationAndDestroyedThrowsObjectDisposed()
        {
            var go = new GameObject("AutoSaveFlushStateTest");
            try
            {
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await WaitWithTimeoutAsync(autoSave.FlushAsync())
                );

                UnityEngine.Object.DestroyImmediate(go);
                go = null!;

                Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                    await WaitWithTimeoutAsync(autoSave.FlushAsync())
                );
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public async Task PlayerDataAutoSave_ZeroInterval_PauseInFlightThenResume_RetriesAfterFailure()
        {
            var go = new GameObject("AutoSaveZeroIntervalPauseResumeTest");
            try
            {
                var attempt1Started = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var releaseAttempt1 = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var attempt2Completed = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );

                var backend = new ControllableSaveBackend(
                    async (attempt, _) =>
                    {
                        if (attempt == 1)
                        {
                            attempt1Started.TrySetResult(true);
                            await releaseAttempt1.Task.ConfigureAwait(false);
                            throw new IOException("Simulated pause commit failure.");
                        }
                    },
                    () => attempt2Completed.TrySetResult(true)
                );

                var session = new UnityTestSession(backend);
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.IntervalSeconds = 0f;
                autoSave.CommitOnPause = true;
                autoSave.Bind(session);

                session.Profile.Replace(new UnityTestProfile { Name = "PauseRetryHero", Level = 15 });
                autoSave.SimulateApplicationPauseForTests(true);
                await WaitWithTimeoutAsync(attempt1Started.Task);

                // Resume arrives while the pause commit is still in flight; zero interval must still retry.
                autoSave.SimulateApplicationPauseForTests(false);
                releaseAttempt1.TrySetResult(true);

                await WaitWithTimeoutAsync(attempt2Completed.Task);
                var inFlight = autoSave.GetInFlightCommitTaskForTests();
                if (inFlight is not null)
                    await WaitWithTimeoutAsync(inFlight);

                Assert.That(backend.WriteAttemptCount, Is.EqualTo(2));
                Assert.That(backend.SuccessfulWriteCount, Is.EqualTo(1));
                Assert.That(session.IsDirty, Is.False);
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PlayerDataAutoSave_FlushAsync_TerminatesEvenWhenLoggerAndSubscribersThrow()
        {
            var go = new GameObject("AutoSaveThrowingLoggerAndSubscriberTest");
            try
            {
                var failWrite = true;
                var backend = new ControllableSaveBackend(
                    (attempt, _) =>
                    {
                        if (failWrite)
                            throw new IOException("Simulated backend error.");
                        return Task.CompletedTask;
                    }
                );

                var session = new UnityTestSession(backend);
                var autoSave = go.AddComponent<PlayerDataAutoSave>();
                autoSave.IntervalSeconds = 0f;
                autoSave.CommitFailed += _ => throw new InvalidOperationException("CommitFailed subscriber threw.");
                autoSave.CommitNotificationFailed += _ =>
                    throw new InvalidOperationException("CommitNotificationFailed subscriber threw.");
                autoSave.Bind(session, new ThrowingAutoSaveLogger());

                session.Profile.Replace(new UnityTestProfile { Name = "FailPath", Level = 1 });
                Assert.ThrowsAsync<IOException>(async () => await WaitWithTimeoutAsync(autoSave.FlushAsync()));
                Assert.That(autoSave.LastCommitFailed, Is.True);

                failWrite = false;
                session.Committed += () => throw new InvalidOperationException("Session Committed subscriber threw.");
                Assert.ThrowsAsync<SaveNotificationException>(async () =>
                    await WaitWithTimeoutAsync(autoSave.FlushAsync())
                );
                Assert.That(session.IsDirty, Is.False);
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private sealed class ThrowingAutoSaveLogger : Microsoft.Extensions.Logging.ILogger<PlayerDataAutoSave>
        {
            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

            public void Log<TState>(
                Microsoft.Extensions.Logging.LogLevel logLevel,
                Microsoft.Extensions.Logging.EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            ) => throw new InvalidOperationException("Logger threw during Log.");

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }

        private static async Task WaitWithTimeoutAsync(Task task, int timeoutMilliseconds = 5000)
        {
            var timeout = Task.Delay(timeoutMilliseconds);
            var completed = await Task.WhenAny(task, timeout).ConfigureAwait(false);
            if (!ReferenceEquals(completed, task))
                Assert.Fail($"Timed out waiting for task after {timeoutMilliseconds}ms.");
            await task.ConfigureAwait(false);
        }

        private sealed class CapturingSynchronizationContext : SynchronizationContext
        {
            private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();
            private int _postCount;

            public int PostCount => Volatile.Read(ref _postCount);

            public override void Post(SendOrPostCallback d, object? state)
            {
                Interlocked.Increment(ref _postCount);
                _queue.Enqueue((d, state));
            }

            public void DrainAll()
            {
                while (_queue.TryDequeue(out var item))
                    item.Callback(item.State);
            }
        }

        private sealed class ControllableSaveBackend : ISaveBackend
        {
            private readonly ISaveBackend _inner = SaveBackend.InMemory();
            private readonly Func<int, CancellationToken, Task>? _beforeWriteAsync;
            private readonly Action? _afterWrite;
            private int _writeAttemptCount;
            private int _successfulWriteCount;

            public ControllableSaveBackend(
                Func<int, CancellationToken, Task>? beforeWriteAsync = null,
                Action? afterWrite = null
            )
            {
                _beforeWriteAsync = beforeWriteAsync;
                _afterWrite = afterWrite;
            }

            public int WriteAttemptCount => Volatile.Read(ref _writeAttemptCount);

            public int SuccessfulWriteCount => Volatile.Read(ref _successfulWriteCount);

            public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
                _inner.ReadAsync(cancellationToken);

            public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
            {
                var attempt = Interlocked.Increment(ref _writeAttemptCount);
                if (_beforeWriteAsync is not null)
                    await _beforeWriteAsync(attempt, cancellationToken).ConfigureAwait(false);

                await _inner.WriteAsync(bundle, cancellationToken).ConfigureAwait(false);
                Interlocked.Increment(ref _successfulWriteCount);
                _afterWrite?.Invoke();
            }
        }
    }
}
