using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Unity;

public sealed class UnitySaveBackend : IVersionedGenerationBackend
{
    private readonly IVersionedGenerationBackend _inner;
    private readonly ILogger<DirectorySaveBackend>? _logger;

    public UnitySaveBackend(
        string relativeFolder = "PlayerData",
        int? slot = null,
        ILogger<DirectorySaveBackend>? logger = null
    )
    {
        if (string.IsNullOrWhiteSpace(relativeFolder))
            throw new ArgumentException("relativeFolder must be non-empty.", nameof(relativeFolder));
        if (Path.IsPathRooted(relativeFolder))
            throw new ArgumentException("relativeFolder must be a relative path.", nameof(relativeFolder));

        var basePath = Path.GetFullPath(Application.persistentDataPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedBase = basePath + Path.DirectorySeparatorChar;
        var fullTarget = Path.GetFullPath(Path.Combine(basePath, relativeFolder));
        var comparison =
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        if (!fullTarget.StartsWith(normalizedBase, comparison))
            throw new ArgumentException(
                "relativeFolder must resolve within Application.persistentDataPath.",
                nameof(relativeFolder)
            );

        RelativeFolder = relativeFolder;
        RootDirectory = fullTarget;
        Slot = slot;
        _logger = logger;
        _inner = slot is int s
            ? new SlotSaveBackend(RootDirectory, s, logger)
            : new DirectorySaveBackend(RootDirectory, logger);
    }

    public string RelativeFolder { get; }

    public string RootDirectory { get; }

    public int? Slot { get; }

    public static UnitySaveBackend Create(
        string relativeFolder = "PlayerData",
        ILogger<DirectorySaveBackend>? logger = null
    ) => new(relativeFolder, slot: null, logger: logger);

    public UnitySaveBackend WithSlot(int slot) => new(RelativeFolder, slot, _logger);

    public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
        _inner.ReadAsync(cancellationToken);

    public ValueTask<SaveReadResult> ReadDetailedAsync(CancellationToken cancellationToken = default) =>
        _inner.ReadDetailedAsync(cancellationToken);

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) =>
        _inner.WriteAsync(bundle, cancellationToken);

    public ValueTask<SaveWriteResult> WriteConditionalAsync(
        SaveBundle bundle,
        long? expectedGeneration,
        CancellationToken cancellationToken = default
    ) => _inner.WriteConditionalAsync(bundle, expectedGeneration, cancellationToken);

    public ValueTask<SaveBundle?> ReadVerifiedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        return _inner.ReadVerifiedAsync(verify, cancellationToken);
    }

    public ValueTask<SaveReadResult> ReadVerifiedDetailedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        return _inner.ReadVerifiedDetailedAsync(verify, cancellationToken);
    }

    public ValueTask WritePreparedAsync(
        bool seal,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (prepare is null)
            throw new ArgumentNullException(nameof(prepare));
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        return _inner.WritePreparedAsync(seal, prepare, verify, cancellationToken);
    }

    public ValueTask<SaveWriteResult> WritePreparedConditionalAsync(
        bool seal,
        long? expectedGeneration,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (prepare is null)
            throw new ArgumentNullException(nameof(prepare));
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        return _inner.WritePreparedConditionalAsync(seal, expectedGeneration, prepare, verify, cancellationToken);
    }
}
