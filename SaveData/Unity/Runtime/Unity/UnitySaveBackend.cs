using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Unity;

public sealed class UnitySaveBackend : ISaveBackend
{
    private readonly ISaveBackend _inner;
    private readonly ILogger<DirectorySaveBackend>? _logger;

    public UnitySaveBackend(
        string relativeFolder = "PlayerData",
        int? slot = null,
        ILogger<DirectorySaveBackend>? logger = null
    )
    {
        if (string.IsNullOrWhiteSpace(relativeFolder))
            throw new ArgumentException("relativeFolder must be non-empty.", nameof(relativeFolder));

        RelativeFolder = relativeFolder;
        RootDirectory = Path.Combine(Application.persistentDataPath, relativeFolder);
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

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) =>
        _inner.WriteAsync(bundle, cancellationToken);
}
