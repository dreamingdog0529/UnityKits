using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 3, iterationCount: 5)]
public class SaveBackendPipelineBenchmarks : IDisposable
{
    public void Dispose()
    {
        _encryptedWrite.Dispose();
        _encryptedRead.Dispose();
    }

    private const int DocumentCount = 4;
    private const int PayloadSize = 4096;

    private EncryptedSaveBackend _encryptedWrite = null!;
    private EncryptedSaveBackend _encryptedRead = null!;
    private SaveBundle _plainBundle = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        var documents = new Dictionary<string, byte[]>(DocumentCount);
        var seed = 12345;
        for (var i = 0; i < DocumentCount; i++)
        {
            var payload = new byte[PayloadSize];
            for (var j = 0; j < payload.Length; j++)
                payload[j] = (byte)(seed = unchecked(seed * 31 + j));
            documents["doc" + i] = payload;
        }
        _plainBundle = new SaveBundle(1, documents);

        var key = new byte[32];
        for (var i = 0; i < key.Length; i++)
            key[i] = (byte)(i * 7 + 3);

        _encryptedWrite = new EncryptedSaveBackend(new NullSaveBackend(), key);

        var encryptedCapture = new CaptureSaveBackend();
        using (var protector = new EncryptedSaveBackend(encryptedCapture, key))
            protector.WriteAsync(_plainBundle).AsTask().GetAwaiter().GetResult();
        _encryptedRead = new EncryptedSaveBackend(new FreshCloneReadBackend(encryptedCapture.Bundle!), key);
    }

    // BenchmarkDotNet はベンチマークインスタンスの Dispose を呼ばないため、後片付けは GlobalCleanup から行う
    [GlobalCleanup]
    public void GlobalCleanup() => Dispose();

    [Benchmark]
    public async Task Encrypted_WriteAsync()
    {
        await _encryptedWrite.WriteAsync(_plainBundle);
    }

    [Benchmark]
    public async Task<SaveBundle?> Encrypted_ReadAsync()
    {
        return await _encryptedRead.ReadAsync();
    }

    private sealed class CaptureSaveBackend : ISaveBackend
    {
        public SaveBundle? Bundle { get; private set; }

        public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) => new(Bundle);

        public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
        {
            Bundle = DeepClone(bundle);
            return default;
        }
    }

    private sealed class FreshCloneReadBackend : ISaveBackend
    {
        private readonly SaveBundle _template;

        public FreshCloneReadBackend(SaveBundle template) => _template = template;

        public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
            new(DeepClone(_template));

        public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) => default;
    }

    private static SaveBundle DeepClone(SaveBundle bundle)
    {
        var documents = new Dictionary<string, byte[]>(bundle.Documents.Count);
        foreach (var pair in bundle.Documents)
        {
            var copy = new byte[pair.Value.Length];
            Buffer.BlockCopy(pair.Value, 0, copy, 0, pair.Value.Length);
            documents[pair.Key] = copy;
        }
        return new SaveBundle(bundle.FormatVersion, documents);
    }
}
