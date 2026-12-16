using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityKits.SaveData.Migrations;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Unity;
using UnityKits.SaveData.Validation;
using VContainer;

namespace UnityKits.SaveData.VContainer;

public interface ISaveDataSessionScope : IAsyncDisposable, IDisposable
{
    ISaveSession Session { get; }

    bool IsDisposed { get; }

    Task? DisposeTask { get; }
}

public sealed class SaveDataRegistrationBuilder<TSession>
    where TSession : class, ISaveSession
{
    private readonly SaveDataRegistrationConfig _config;

    internal SaveDataRegistrationBuilder(SaveDataRegistrationConfig config)
    {
        _config = config;
    }

    public SaveDataRegistrationBuilder<TSession> WithRelativeFolder(string relativeFolder)
    {
        if (string.IsNullOrWhiteSpace(relativeFolder))
            throw new ArgumentException("relativeFolder must be non-empty.", nameof(relativeFolder));
        _config.RelativeFolder = relativeFolder;
        _config.BackendFactory = null;
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithSlot(int slot)
    {
        if (slot < 0)
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "Slot must be non-negative.");
        _config.Slot = slot;
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithInMemoryBackend()
    {
        _config.BackendFactory = static _ => SaveBackend.InMemory();
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithBackend(ISaveBackend backend)
    {
        if (backend is null)
            throw new ArgumentNullException(nameof(backend));
        _config.BackendFactory = _ => backend;
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithBackend(Func<IObjectResolver, ISaveBackend> factory)
    {
        _config.BackendFactory = factory ?? throw new ArgumentNullException(nameof(factory));
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithCompression(
        CompressionLevel compressionLevel = CompressionLevel.Fastest
    )
    {
        _config.Wrappers.Add(inner => inner.WithCompression(compressionLevel));
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithEncryption(byte[] key)
    {
        if (key is null)
            throw new ArgumentNullException(nameof(key));
        if (key.Length == 0)
            throw new ArgumentException("Key must not be empty.", nameof(key));
        var copy = (byte[])key.Clone();
        _config.Wrappers.Add(inner => inner.WithEncryption(copy));
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithEncryption(string passphrase)
    {
        if (passphrase is null)
            throw new ArgumentNullException(nameof(passphrase));
        if (passphrase.Length == 0)
            throw new ArgumentException("Passphrase must not be empty.", nameof(passphrase));
        _config.Wrappers.Add(inner => inner.WithEncryption(passphrase));
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WrapBackend(Func<ISaveBackend, ISaveBackend> wrapper)
    {
        if (wrapper is null)
            throw new ArgumentNullException(nameof(wrapper));
        _config.Wrappers.Add(wrapper);
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithMigration(ISaveMigration migration)
    {
        if (migration is null)
            throw new ArgumentNullException(nameof(migration));
        _config.Migrations.Add(migration);
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithMigrations(IEnumerable<ISaveMigration> migrations)
    {
        if (migrations is null)
            throw new ArgumentNullException(nameof(migrations));
        foreach (var m in migrations)
        {
            if (m is null)
                throw new ArgumentNullException(nameof(migrations), "Migrations sequence must not contain null.");
            _config.Migrations.Add(m);
        }
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithValidator(ISaveValidator validator)
    {
        if (validator is null)
            throw new ArgumentNullException(nameof(validator));
        _config.Validators.Add(session => session.AddValidator(validator));
        return this;
    }

    public SaveDataRegistrationBuilder<TSession> WithValidator(Action<ISaveSession> validate)
    {
        if (validate is null)
            throw new ArgumentNullException(nameof(validate));
        _config.Validators.Add(session => session.AddValidator(validate));
        return this;
    }
}

internal sealed class SaveDataRegistrationConfig
{
    public string RelativeFolder = "PlayerData";
    public int? Slot;
    public Func<IObjectResolver, ISaveBackend>? BackendFactory;
    public readonly List<Func<ISaveBackend, ISaveBackend>> Wrappers = new();
    public readonly List<ISaveMigration> Migrations = new();
    public readonly List<Action<ISaveSession>> Validators = new();
}

public sealed class SaveDataSessionScope<TSession> : ISaveDataSessionScope
    where TSession : class, ISaveSession
{
    private readonly ISaveBackend _backend;
    private readonly object _disposeLock = new();
    private Task? _disposeTask;
    private int _isDisposed;
    private int _syncDisposeCalled;
    private int _asyncDisposeObserved;
    private int _unobservedObserverAttached;

    internal SaveDataSessionScope(TSession session, ISaveBackend backend)
    {
        Session = session;
        _backend = backend;
    }

    public TSession Session { get; }

    ISaveSession ISaveDataSessionScope.Session => Session;

    public bool IsDisposed => Volatile.Read(ref _isDisposed) != 0;

    public Task? DisposeTask => Volatile.Read(ref _disposeTask);

    internal Task? PendingDispose => Volatile.Read(ref _disposeTask);

    public ValueTask DisposeAsync()
    {
        Volatile.Write(ref _asyncDisposeObserved, 1);
        var task = GetOrStartDisposeTask();
        return new ValueTask(task);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _syncDisposeCalled, 1) != 0)
            return;

        var task = GetOrStartDisposeTask();
        if (task.IsCompleted)
        {
            if (Volatile.Read(ref _asyncDisposeObserved) == 0)
                task.GetAwaiter().GetResult();
            return;
        }

        // Avoid blocking the Unity main thread while still surfacing unobserved faults to diagnostics.
        if (Interlocked.Exchange(ref _unobservedObserverAttached, 1) == 0)
            _ = ObserveSyncDisposeFaultAsync(task);
    }

    private Task GetOrStartDisposeTask()
    {
        var existing = Volatile.Read(ref _disposeTask);
        if (existing is not null)
            return existing;

        lock (_disposeLock)
        {
            if (_disposeTask is not null)
                return _disposeTask;

            _disposeTask = DisposeCoreAsync();
            return _disposeTask;
        }
    }

    private async Task DisposeCoreAsync()
    {
        List<Exception>? failures = null;
        try
        {
            await Session.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failures ??= new List<Exception>();
            failures.Add(ex);
        }

        try
        {
            await DisposeBackendAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failures ??= new List<Exception>();
            failures.Add(ex);
        }
        finally
        {
            Volatile.Write(ref _isDisposed, 1);
        }

        if (failures is not null)
        {
            if (failures.Count == 1)
                ExceptionDispatchInfo.Capture(failures[0]).Throw();
            throw new AggregateException(failures);
        }
    }

    private async ValueTask DisposeBackendAsync()
    {
        if (_backend is IAsyncDisposable asyncBackend)
        {
            await asyncBackend.DisposeAsync().ConfigureAwait(false);
            return;
        }

        if (_backend is IDisposable syncBackend)
            syncBackend.Dispose();
    }

    private static async Task ObserveSyncDisposeFaultAsync(Task disposeTask)
    {
        try
        {
            await disposeTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Trace.TraceError($"[SaveData] Async session scope dispose failed: {ex}");
        }
    }
}

public static class SaveDataVContainerExtensions
{
    public static SaveDataRegistrationBuilder<TSession> RegisterSaveData<TSession>(
        this IContainerBuilder builder,
        Lifetime lifetime = Lifetime.Singleton
    )
        where TSession : class, ISaveSession
    {
        if (builder is null)
            throw new ArgumentNullException(nameof(builder));

        var config = new SaveDataRegistrationConfig();

        builder
            .Register(
                resolver =>
                {
                    var backend = CreateBackend(resolver, config);
                    IEnumerable<ISaveMigration>? migrations = config.Migrations.Count > 0 ? config.Migrations : null;
                    var session = (TSession)Activator.CreateInstance(typeof(TSession), backend, migrations)!;

                    for (var i = 0; i < config.Validators.Count; i++)
                        config.Validators[i](session);

                    return new SaveDataSessionScope<TSession>(session, backend);
                },
                lifetime
            )
            .AsSelf()
            .As<ISaveDataSessionScope>();

        builder
            .Register(resolver => resolver.Resolve<SaveDataSessionScope<TSession>>().Session, lifetime)
            .AsSelf()
            .AsImplementedInterfaces();

        return new SaveDataRegistrationBuilder<TSession>(config);
    }

    private static ISaveBackend CreateBackend(IObjectResolver resolver, SaveDataRegistrationConfig config)
    {
        ISaveBackend backend;
        if (config.BackendFactory is not null)
        {
            backend = config.BackendFactory(resolver);
        }
        else
        {
            ILogger<DirectorySaveBackend>? logger = null;
            if (
                resolver.TryResolve(typeof(ILogger<DirectorySaveBackend>), out var directLogger)
                && directLogger is ILogger<DirectorySaveBackend> typedLogger
            )
            {
                logger = typedLogger;
            }
            else if (
                resolver.TryResolve(typeof(ILoggerFactory), out var resolvedFactory)
                && resolvedFactory is ILoggerFactory loggerFactory
            )
            {
                logger = loggerFactory.CreateLogger<DirectorySaveBackend>();
            }

            backend = new UnitySaveBackend(config.RelativeFolder, config.Slot, logger);
        }

        for (var i = 0; i < config.Wrappers.Count; i++)
            backend = config.Wrappers[i](backend);

        return backend;
    }
}
