using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

/// <summary>
/// メモリ上にスナップショットを保持するバックエンド。テスト・プロトタイピング・一時セッション向け。
/// </summary>
public sealed class InMemorySaveBackend : ISaveBackend
{
    private readonly object _gate = new();
    private SaveBundle? _stored;

    public bool HasData
    {
        get
        {
            lock (_gate)
                return _stored is not null;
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

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));
        cancellationToken.ThrowIfCancellationRequested();

        var copy = CloneBundle(bundle);
        lock (_gate)
        {
            _stored = copy;
        }
        return default;
    }

    public void Clear()
    {
        lock (_gate)
        {
            _stored = null;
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
