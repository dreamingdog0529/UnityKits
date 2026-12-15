using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.Tests;

public sealed class MasterDataProviderTests
{
    static readonly bool[] _expectedTrue = { true };
    static readonly bool[] _expectedTrueFalse = { true, false };
    static readonly bool[] _expectedTrueFalseTrue = { true, false, true };

    sealed record FakeDatabase(string Content, int Length);

    static FakeDatabase ParseDb(byte[] bytes) => new(Encoding.UTF8.GetString(bytes), bytes.Length);

    [Test]
    public async Task LoadAsync_CachesDatabaseAndCompletesSynchronouslyOnSecondCall()
    {
        var loadCalls = 0;
        var fixedTime = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var loadedEvents = new List<MasterDataLoadedEventArgs<FakeDatabase>>();
        var isLoadedChanges = new List<bool>();

        using var provider = MasterDataProvider
            .Create(ParseDb)
            .WithAddress("Game/Master")
            .WithLoader(
                (key, _) =>
                {
                    Assert.That(key, Is.EqualTo("Game/Master"));
                    loadCalls++;
                    return new ValueTask<byte[]>(Encoding.UTF8.GetBytes("v1"));
                }
            )
            .WithTimeProvider(() => fixedTime)
            .Build();

        provider.Loaded += args => loadedEvents.Add(args);
        provider.IsLoadedChanged += v => isLoadedChanges.Add(v);

        Assert.That(provider.IsLoaded, Is.False);
        Assert.That(provider.TryGetDatabase(out _), Is.False);
        Assert.Throws<MasterDataLoadException>(() => _ = provider.Database);

        var db1 = await provider.LoadAsync();
        Assert.That(db1.Content, Is.EqualTo("v1"));
        Assert.That(provider.IsLoaded, Is.True);
        Assert.That(provider.Database, Is.SameAs(db1));
        Assert.That(provider.LastByteCount, Is.EqualTo(2));
        Assert.That(provider.LoadCount, Is.EqualTo(1));
        Assert.That(provider.LastLoadedAtUtc, Is.EqualTo(fixedTime));
        Assert.That(provider.LastError, Is.Null);
        Assert.That(loadCalls, Is.EqualTo(1));
        Assert.That(loadedEvents, Has.Count.EqualTo(1));
        Assert.That(loadedEvents[0].Key, Is.EqualTo("Game/Master"));
        Assert.That(isLoadedChanges, Is.EqualTo(_expectedTrue));

        var cachedTask = provider.LoadAsync();
        Assert.That(cachedTask.IsCompletedSuccessfully, Is.True);
        var db2 = await cachedTask;
        Assert.That(db2, Is.SameAs(db1));
        Assert.That(loadCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task LoadAsync_SharesInFlightLoadAndFirstCallerCancelDoesNotCancelSecondCaller()
    {
        var loadCalls = 0;
        var loaderCanceled = 0;
        var gate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var provider = MasterDataProvider
            .Create(ParseDb)
            .WithKey("Shared")
            .WithLoader(
                async (_, ct) =>
                {
                    Interlocked.Increment(ref loadCalls);
                    using var reg = ct.Register(() => Interlocked.Increment(ref loaderCanceled));
                    return await gate.Task.WaitAsync(ct);
                }
            )
            .Build();

        using var cts1 = new CancellationTokenSource();
        using var cts2 = new CancellationTokenSource();
        var waiter1 = provider.LoadAsync(cts1.Token).AsTask();
        var waiter2 = provider.LoadAsync(cts2.Token).AsTask();

        // 最初の呼び出し元をキャンセルしても、待機中の waiter2 のため共有ロード自体は継続する
        cts1.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(async () => await waiter1);
        Assert.That(Volatile.Read(ref loaderCanceled), Is.EqualTo(0));

        gate.SetResult(Encoding.UTF8.GetBytes("shared-payload"));
        var result = await waiter2;

        Assert.That(result.Content, Is.EqualTo("shared-payload"));
        Assert.That(loadCalls, Is.EqualTo(1));
        Assert.That(Volatile.Read(ref loaderCanceled), Is.EqualTo(0));
    }

    [Test]
    public async Task LoadedAndUnloaded_WhenSubscriberThrows_IsolatesExceptionAndContinuesNotification()
    {
        var secondLoadedCalled = false;
        var secondUnloadedCalled = false;
        var loadFailedCount = 0;
        var isLoadedChanges = new List<bool>();

        using var provider = MasterDataProvider.Create(ParseDb).WithBytes(Encoding.UTF8.GetBytes("payload")).Build();

        provider.Loaded += _ => throw new InvalidOperationException("loaded-subscriber-boom");
        provider.Loaded += _ => secondLoadedCalled = true;
        provider.Unloaded += () => throw new InvalidOperationException("unloaded-subscriber-boom");
        provider.Unloaded += () => secondUnloadedCalled = true;
        provider.LoadFailed += _ => loadFailedCount++;
        provider.IsLoadedChanged += v => isLoadedChanges.Add(v);

        var db = await provider.LoadAsync();
        Assert.That(db.Content, Is.EqualTo("payload"));
        Assert.That(secondLoadedCalled, Is.True);
        Assert.That(loadFailedCount, Is.EqualTo(0));
        Assert.That(provider.LastError, Is.Null);
        Assert.That(provider.IsLoaded, Is.True);
        Assert.That(isLoadedChanges, Is.EqualTo(_expectedTrue));

        Assert.DoesNotThrow(() => provider.Unload());
        Assert.That(secondUnloadedCalled, Is.True);
        Assert.That(provider.IsLoaded, Is.False);
        Assert.That(isLoadedChanges, Is.EqualTo(_expectedTrueFalse));
    }

    [Test]
    public async Task Dispose_WhileLoadInFlight_CancelsLoaderAndFaultsWaiterWithoutCommitting()
    {
        var loaderStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loaderCanceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);

        var provider = MasterDataProvider
            .Create(ParseDb)
            .WithKey("Disposing")
            .WithLoader(
                async (_, ct) =>
                {
                    loaderStarted.TrySetResult(true);
                    try
                    {
                        return await gate.Task.WaitAsync(ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        loaderCanceled.TrySetResult(true);
                        throw;
                    }
                }
            )
            .Build();

        var loadTask = provider.LoadAsync().AsTask();
        await loaderStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        provider.Dispose();

        Assert.That(await loaderCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5)), Is.True);
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await loadTask);
        Assert.That(provider.IsLoaded, Is.False);
        Assert.That(provider.LoadCount, Is.EqualTo(0));
    }

    [Test]
    public async Task Unload_WhileLoadInFlight_PreventsStaleLoadFromCommitting()
    {
        var gate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var provider = MasterDataProvider
            .Create(ParseDb)
            .WithKey("RaceUnload")
            .WithLoader(
                // 意図的に ct を無視し、Unload 後に古い結果が返るレースを再現する
                (_, _) => new ValueTask<byte[]>(gate.Task)
            )
            .Build();

        var loadTask = provider.LoadAsync().AsTask();
        provider.Unload();

        gate.SetResult(Encoding.UTF8.GetBytes("stale"));
        Assert.ThrowsAsync<TaskCanceledException>(async () => await loadTask);
        Assert.That(provider.IsLoaded, Is.False);
        Assert.That(provider.LoadCount, Is.EqualTo(0));
        Assert.That(provider.TryGetDatabase(out _), Is.False);
    }

    [Test]
    public async Task ConcurrentLoadReloadAndUnload_WithSynchronousLoader_CompletesWithoutException()
    {
        using var provider = MasterDataProvider
            .Create(ParseDb)
            .WithKey("ConcurrentSync")
            .WithBytes(Encoding.UTF8.GetBytes("sync-payload"))
            .Build();

        var tasks = new List<Task>();
        for (var i = 0; i < 4; i++)
        {
            tasks.Add(
                Task.Run(async () =>
                {
                    for (var j = 0; j < 50; j++)
                    {
                        var loaded = await provider.LoadAsync();
                        Assert.That(loaded.Content, Is.EqualTo("sync-payload"));
                        if ((j & 1) == 0)
                        {
                            var reloaded = await provider.ReloadAsync();
                            Assert.That(reloaded.Content, Is.EqualTo("sync-payload"));
                        }

                        provider.Unload();
                    }
                })
            );
        }

        await Task.WhenAll(tasks);
    }

    [Test]
    public void LoadAsync_NullBytesOrFactoryNullOrThrow_WrapsInMasterDataLoadException()
    {
        using var nullBytesProvider = MasterDataProvider
            .Create(ParseDb)
            .WithKey("NullBytes")
            .WithLoader((_, _) => new ValueTask<byte[]>((byte[])null!))
            .Build();
        Assert.ThrowsAsync<MasterDataLoadException>(async () => await nullBytesProvider.LoadAsync());

        using var nullFactoryProvider = MasterDataProvider
            .Create<FakeDatabase>(_ => null!)
            .WithBytes(Encoding.UTF8.GetBytes("ok"))
            .Build();
        Assert.ThrowsAsync<MasterDataLoadException>(async () => await nullFactoryProvider.LoadAsync());

        using var throwingFactoryProvider = MasterDataProvider
            .Create<FakeDatabase>(_ => throw new FormatException("bad-binary"))
            .WithBytes(Encoding.UTF8.GetBytes("ok"))
            .Build();
        var ex = Assert.ThrowsAsync<MasterDataLoadException>(async () => await throwingFactoryProvider.LoadAsync());
        Assert.That(ex!.InnerException, Is.TypeOf<FormatException>());
    }

    [Test]
    public async Task ReloadAsync_SwapsDatabaseAndPreservesPreviousOnFailure()
    {
        var version = 0;
        var shouldFail = false;
        var isLoadedChanges = new List<bool>();
        var failedEvents = new List<MasterDataLoadFailedEventArgs>();

        using var provider = MasterDataProvider
            .Create(ParseDb)
            .WithKey("Reloadable")
            .WithLoader(
                (_, _) =>
                {
                    if (shouldFail)
                    {
                        throw new InvalidOperationException("boom");
                    }

                    version++;
                    return new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"v{version}"));
                }
            )
            .Build();

        provider.IsLoadedChanged += v => isLoadedChanges.Add(v);
        provider.LoadFailed += e => failedEvents.Add(e);

        var db1 = await provider.LoadAsync();
        Assert.That(db1.Content, Is.EqualTo("v1"));

        var db2 = await provider.ReloadAsync();
        Assert.That(db2.Content, Is.EqualTo("v2"));
        Assert.That(provider.LoadCount, Is.EqualTo(2));
        Assert.That(isLoadedChanges, Is.EqualTo(_expectedTrue));

        shouldFail = true;
        Assert.ThrowsAsync<MasterDataLoadException>(async () => await provider.ReloadAsync());

        // 失敗しても既存データベースは保持され、LastError に記録される
        Assert.That(provider.IsLoaded, Is.True);
        Assert.That(provider.Database, Is.SameAs(db2));
        Assert.That(provider.LastError, Is.TypeOf<MasterDataLoadException>());
        Assert.That(failedEvents, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Unload_ClearsCacheAndFiresEvents()
    {
        var unloadedCount = 0;
        var isLoadedChanges = new List<bool>();

        using var provider = MasterDataProvider.Create(ParseDb).WithBytes(Encoding.UTF8.GetBytes("hello")).Build();

        provider.Unloaded += () => unloadedCount++;
        provider.IsLoadedChanged += v => isLoadedChanges.Add(v);

        await provider.LoadAsync();
        provider.Unload();
        provider.Unload(); // 2 回目は未ロードなので発火しない

        Assert.That(provider.IsLoaded, Is.False);
        Assert.That(provider.LastByteCount, Is.EqualTo(0));
        Assert.That(unloadedCount, Is.EqualTo(1));
        Assert.That(isLoadedChanges, Is.EqualTo(_expectedTrueFalse));

        // アンロード後の再ロードが可能
        var reloaded = await provider.LoadAsync();
        Assert.That(reloaded.Content, Is.EqualTo("hello"));
        Assert.That(isLoadedChanges, Is.EqualTo(_expectedTrueFalseTrue));
    }

    [Test]
    public async Task FileMasterDataBinaryLoader_LoadsFromDiskAndThrowsOnMissingFile()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"ms-test-{Guid.NewGuid():N}.bytes");
        try
        {
            var payload = Encoding.UTF8.GetBytes("disk-data-123");
            await File.WriteAllBytesAsync(tempFile, payload);

            using var provider = MasterDataProvider.Create(ParseDb).WithFile(tempFile).Build();
            var db = await provider.LoadAsync();
            Assert.That(db.Content, Is.EqualTo("disk-data-123"));
            Assert.That(provider.Key, Is.EqualTo(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }

        using var missingProvider = MasterDataProvider
            .Create(ParseDb)
            .WithFile(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.bytes"))
            .Build();

        Assert.ThrowsAsync<MasterDataLoadException>(async () => await missingProvider.LoadAsync());
    }

    [Test]
    public void Builder_WithoutLoader_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() => MasterDataProvider.Create(ParseDb).WithKey("K").Build());
    }

    [Test]
    public async Task Dispose_PreventsFurtherUseAndIsIdempotent()
    {
        var unloadedCount = 0;
        var provider = MasterDataProvider.Create(ParseDb).WithBytes(Encoding.UTF8.GetBytes("abc")).Build();
        provider.Unloaded += () => unloadedCount++;

        await provider.LoadAsync();
        provider.Dispose();
        provider.Dispose();

        Assert.That(unloadedCount, Is.EqualTo(1));
        Assert.That(provider.IsLoaded, Is.False);
        Assert.Throws<ObjectDisposedException>(() => _ = provider.Database);
        Assert.Throws<ObjectDisposedException>(() => provider.Unload());
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await provider.LoadAsync());
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await provider.ReloadAsync());
    }

    [Test]
    public async Task MasterSyncPipeline_RaisesEvents()
    {
        var synced = new List<TemplateSyncResult>();
        var validated = new List<ValidationReport>();
        var store = new StubStore();
        var schema = new MasterSchema(
            "Item",
            "Id",
            new[] { new MasterColumn("Id", MasterValueType.Int32, isPrimaryKey: true) }
        );

        var pipeline = new MasterSyncPipeline(store);
        pipeline.TemplateSynced += r => synced.Add(r);
        pipeline.ValidationCompleted += r => validated.Add(r);

        await pipeline.SyncTemplatesAsync(new[] { schema });
        await pipeline.ValidateAsync(new[] { schema });

        Assert.That(synced, Has.Count.EqualTo(1));
        Assert.That(synced[0].TableName, Is.EqualTo("Item"));
        Assert.That(validated, Has.Count.EqualTo(1));
        Assert.That(validated[0].IsValid, Is.True);
    }

    sealed class StubStore : IMasterTableStore
    {
        static readonly string[] _headers = { "Id" };

        public Task<TemplateSyncResult> SyncTemplateAsync(
            MasterSchema schema,
            TemplateSyncMode mode = TemplateSyncMode.SkipIfExists,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new TemplateSyncResult(schema.TableName, TemplateSyncAction.Created, "stub"));

        public Task<TableData> ReadTableAsync(MasterSchema schema, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TableData(schema.TableName, _headers, Array.Empty<TableRow>()));
    }
}
