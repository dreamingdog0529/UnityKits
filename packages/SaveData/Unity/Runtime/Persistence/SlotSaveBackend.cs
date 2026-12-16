using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace UnityKits.SaveData.Persistence;

public sealed class SlotSaveBackend : IVersionedGenerationBackend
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

    public async ValueTask<SaveReadResult> ReadDetailedAsync(CancellationToken cancellationToken = default)
    {
        var result = await _inner.ReadDetailedAsync(cancellationToken).ConfigureAwait(false);
        return AttachSlot(result, Slot);
    }

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) =>
        _inner.WriteAsync(bundle, cancellationToken);

    public async ValueTask<SaveWriteResult> WriteConditionalAsync(
        SaveBundle bundle,
        long? expectedGeneration,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _inner
            .WriteConditionalAsync(bundle, expectedGeneration, cancellationToken)
            .ConfigureAwait(false);
        return new SaveWriteResult(WithSlot(result.Stamp, Slot));
    }

    public ValueTask<SaveBundle?> ReadVerifiedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        var slot = Slot;
        return _inner.ReadVerifiedAsync((stamp, bundle) => verify(WithSlot(stamp, slot), bundle), cancellationToken);
    }

    public async ValueTask<SaveReadResult> ReadVerifiedDetailedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        var slot = Slot;
        var result = await _inner
            .ReadVerifiedDetailedAsync((stamp, bundle) => verify(WithSlot(stamp, slot), bundle), cancellationToken)
            .ConfigureAwait(false);
        return AttachSlot(result, slot);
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

        var slot = Slot;
        return _inner.WritePreparedAsync(
            seal,
            stamp => prepare(WithSlot(stamp, slot)),
            (stamp, bundle) => verify(WithSlot(stamp, slot), bundle),
            cancellationToken
        );
    }

    public async ValueTask<SaveWriteResult> WritePreparedConditionalAsync(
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

        var slot = Slot;
        var result = await _inner
            .WritePreparedConditionalAsync(
                seal,
                expectedGeneration,
                stamp => prepare(WithSlot(stamp, slot)),
                (stamp, bundle) => verify(WithSlot(stamp, slot), bundle),
                cancellationToken
            )
            .ConfigureAwait(false);
        return new SaveWriteResult(WithSlot(result.Stamp, slot));
    }

    private static SaveStamp WithSlot(SaveStamp stamp, int slot) =>
        new(slot, stamp.Generation, stamp.Legacy, stamp.Sealed);

    private static SaveReadResult AttachSlot(SaveReadResult result, int slot)
    {
        if (result.Metadata is null)
            return result;

        var metadata = new SaveGenerationMetadata(
            WithSlot(result.Metadata.Stamp, slot),
            result.Metadata.FellBack,
            result.Metadata.SkippedGenerations
        );
        return new SaveReadResult(result.Outcome, result.Bundle, metadata);
    }
}
