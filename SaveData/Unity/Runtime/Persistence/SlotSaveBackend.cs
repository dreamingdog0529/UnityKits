using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace UnityKits.SaveData.Persistence;

public sealed class SlotSaveBackend : ISaveBackend
{
    private readonly DirectorySaveBackend _inner;

    public SlotSaveBackend(string rootDirectory, int slot, ILogger<DirectorySaveBackend>? logger = null)
    {
        if (rootDirectory is null)
            throw new ArgumentNullException(nameof(rootDirectory));
        if (string.IsNullOrWhiteSpace(rootDirectory))
            throw new ArgumentException("Root directory must not be empty or whitespace.", nameof(rootDirectory));
        if (slot < 0)
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "Slot must be non-negative.");
        Slot = slot;
        RootDirectory = Path.Combine(rootDirectory, "slot_" + slot.ToString(CultureInfo.InvariantCulture));
        _inner = new DirectorySaveBackend(RootDirectory, logger);
    }

    public int Slot { get; }

    public string RootDirectory { get; }

    public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
        _inner.ReadAsync(cancellationToken);

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) =>
        _inner.WriteAsync(bundle, cancellationToken);
}
