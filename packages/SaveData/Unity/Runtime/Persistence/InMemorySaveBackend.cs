using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

/// <summary>
/// メモリ上にスナップショットを保持するバックエンド。テスト・プロトタイピング・一時セッション向け。
/// </summary>
public sealed class InMemorySaveBackend : IVersionedSaveBackend
{
    private readonly object _gate = new();
    private SaveBundle? _stored;
    private long _generation;

    public bool HasData
    {
        get
        {
            lock (_gate)
                return _stored is not null;
        }
    }

    public long CurrentGeneration
    {
        get
        {
            lock (_gate)
                return _generation;
        }
    }

    public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return new ValueTask<SaveBundle?>(_stored is null ? null : CloneBundle(_stored));
        }
    }

    public ValueTask<SaveReadResult> ReadDetailedAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_stored is null)
                return new ValueTask<SaveReadResult>(SaveReadResult.NotFound);

            var stamp = new SaveStamp(slot: null, generation: _generation, legacy: false, isSealed: false);
            return new ValueTask<SaveReadResult>(SaveReadResult.Loaded(CloneBundle(_stored), stamp));
        }
    }

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        var task = WriteConditionalAsync(bundle, expectedGeneration: null, cancellationToken);
        return task.IsCompletedSuccessfully ? default : AwaitWriteAsync(task);
    }

    public ValueTask<SaveWriteResult> WriteConditionalAsync(
        SaveBundle bundle,
        long? expectedGeneration,
        CancellationToken cancellationToken = default
    )
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));
        cancellationToken.ThrowIfCancellationRequested();

        var copy = CloneBundle(bundle);
        lock (_gate)
        {
            var actual = _stored is null ? 0 : _generation;
            if (expectedGeneration.HasValue && expectedGeneration.Value != actual)
                throw new SaveGenerationConflictException(expectedGeneration.Value, actual);

            if (_generation == long.MaxValue)
                throw new OverflowException("Save generation number has reached long.MaxValue.");

            _generation = checked(_generation + 1);
            _stored = copy;
            var stamp = new SaveStamp(slot: null, generation: _generation, legacy: false, isSealed: false);
            return new ValueTask<SaveWriteResult>(new SaveWriteResult(stamp));
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _stored = null;
            _generation = 0;
        }
    }

    public bool TryGetBundle(out SaveBundle? bundle)
    {
        lock (_gate)
        {
            if (_stored is null)
            {
                bundle = null;
                return false;
            }

            bundle = CloneBundle(_stored);
            return true;
        }
    }

    private static async ValueTask AwaitWriteAsync(ValueTask<SaveWriteResult> task) => await task.ConfigureAwait(false);

    private static SaveBundle CloneBundle(SaveBundle source)
    {
        var docs = new Dictionary<string, byte[]>(source.Documents.Count, StringComparer.Ordinal);
        foreach (var pair in source.Documents)
        {
            var copy = new byte[pair.Value.Length];
            Buffer.BlockCopy(pair.Value, 0, copy, 0, pair.Value.Length);
            docs[pair.Key] = copy;
        }
        return new SaveBundle(source.FormatVersion, docs);
    }
}
