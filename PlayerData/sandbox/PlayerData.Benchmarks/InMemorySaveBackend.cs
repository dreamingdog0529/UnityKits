using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.PlayerData.Persistence;
using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.Benchmarks;

internal sealed class InMemorySaveBackend : ISaveBackend
{
    private SaveBundle? _bundle;

    public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (_bundle is null)
            return new((SaveBundle?)null);

        var documents = new Dictionary<string, byte[]>(_bundle.Documents.Count);
        foreach (var pair in _bundle.Documents)
        {
            var copy = new byte[pair.Value.Length];
            Buffer.BlockCopy(pair.Value, 0, copy, 0, pair.Value.Length);
            documents[pair.Key] = copy;
        }
        return new ValueTask<SaveBundle?>(new SaveBundle(_bundle.FormatVersion, documents));
    }

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        var documents = new Dictionary<string, byte[]>(bundle.Documents.Count);
        foreach (var pair in bundle.Documents)
            documents[pair.Key] = pair.Value;
        _bundle = new SaveBundle(bundle.FormatVersion, documents);
        return default;
    }
}
