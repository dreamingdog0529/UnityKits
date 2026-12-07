using System;
using System.IO.Compression;
using Microsoft.Extensions.Logging;

namespace UnityKits.SaveData.Persistence;

/// <summary>
/// <see cref="ISaveBackend"/> の生成および Fluent デコレータ連鎖を提供するエントリポイント。
/// </summary>
public static class SaveBackend
{
    public static DirectorySaveBackend Directory(string rootDirectory, ILogger<DirectorySaveBackend>? logger = null) =>
        new(rootDirectory, logger);

    public static SlotSaveBackend Slot(string rootDirectory, int slot, ILogger<DirectorySaveBackend>? logger = null) =>
        new(rootDirectory, slot, logger);

    public static InMemorySaveBackend InMemory() => new();

    public static SlotSaveBackend WithSlot(this DirectorySaveBackend backend, int slot)
    {
        if (backend is null)
            throw new ArgumentNullException(nameof(backend));
        return new SlotSaveBackend(backend.RootDirectory, slot, backend.Logger);
    }

    public static CompressedSaveBackend WithCompression(
        this ISaveBackend inner,
        CompressionLevel compressionLevel = CompressionLevel.Fastest
    )
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new CompressedSaveBackend(inner, compressionLevel);
    }

    public static EncryptedSaveBackend WithEncryption(this ISaveBackend inner, byte[] key)
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new EncryptedSaveBackend(inner, key);
    }

    public static EncryptedSaveBackend WithEncryption(this ISaveBackend inner, string passphrase)
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new EncryptedSaveBackend(inner, passphrase);
    }
}
