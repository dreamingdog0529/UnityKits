using System;
using System.IO.Compression;
using System.Threading.Tasks;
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

    /// <summary>
    /// 指定したバックエンドを圧縮デコレータで包む。
    /// 書込時は外側のデコレータから順に適用され、読取時は内側のバックエンドから順に検証・展開される。
    /// 暗号化と併用する新規構成では、認証先行と圧縮効率のため <see cref="WithCompressionAndEncryption(ISaveBackend, byte[], CompressionLevel)"/> を推奨する。
    /// </summary>
    public static CompressedSaveBackend WithCompression(
        this ISaveBackend inner,
        CompressionLevel compressionLevel = CompressionLevel.Fastest
    )
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new CompressedSaveBackend(inner, compressionLevel);
    }

    /// <summary>
    /// 指定したバックエンドを暗号化デコレータで包む。
    /// 世代束縛を無言で落とさないため、組込みの <see cref="InMemorySaveBackend"/> を除き <see cref="IGenerationBackend"/> 実装を要求する。
    /// 単独ドメインを明示的に許可する場合は <see cref="WithStandaloneEncryption(ISaveBackend, byte[])"/> を使用する。
    /// </summary>
    public static EncryptedSaveBackend WithEncryption(this ISaveBackend inner, byte[] key)
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new EncryptedSaveBackend(inner, key);
    }

    /// <summary>
    /// 指定したバックエンドをパスフレーズ方式の暗号化デコレータで包む。
    /// 世代束縛を無言で落とさないため、組込みの <see cref="InMemorySaveBackend"/> を除き <see cref="IGenerationBackend"/> 実装を要求する。
    /// 単独ドメインを明示的に許可する場合は <see cref="WithStandaloneEncryption(ISaveBackend, string)"/> を使用する。
    /// </summary>
    public static EncryptedSaveBackend WithEncryption(this ISaveBackend inner, string passphrase)
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new EncryptedSaveBackend(inner, passphrase);
    }

    /// <summary>
    /// 非世代バックエンドに対して単独ドメインの暗号化を明示的に許可して包む。
    /// </summary>
    public static EncryptedSaveBackend WithStandaloneEncryption(this ISaveBackend inner, byte[] key)
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new EncryptedSaveBackend(inner, key, allowStandalone: true);
    }

    /// <summary>
    /// 非世代バックエンドに対して単独ドメインのパスフレーズ暗号化を明示的に許可して包む。
    /// </summary>
    public static EncryptedSaveBackend WithStandaloneEncryption(this ISaveBackend inner, string passphrase)
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new EncryptedSaveBackend(inner, passphrase, allowStandalone: true);
    }

    /// <summary>
    /// 平文を圧縮してから暗号化する推奨パイプラインを構成する。
    /// 読取時は認証と復号を先に行い、検証済みのデータのみを展開する。
    /// </summary>
    public static CompressedSaveBackend WithCompressionAndEncryption(
        this ISaveBackend inner,
        byte[] key,
        CompressionLevel compressionLevel = CompressionLevel.Fastest
    )
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new CompressedSaveBackend(new EncryptedSaveBackend(inner, key), compressionLevel);
    }

    /// <summary>
    /// 平文を圧縮してからパスフレーズ方式で暗号化する推奨パイプラインを構成する。
    /// 読取時は認証と復号を先に行い、検証済みのデータのみを展開する。
    /// </summary>
    public static CompressedSaveBackend WithCompressionAndEncryption(
        this ISaveBackend inner,
        string passphrase,
        CompressionLevel compressionLevel = CompressionLevel.Fastest
    )
    {
        if (inner is null)
            throw new ArgumentNullException(nameof(inner));
        return new CompressedSaveBackend(new EncryptedSaveBackend(inner, passphrase), compressionLevel);
    }
}

internal interface ISaveBackendCapabilities
{
    bool SupportsGeneration { get; }

    bool SupportsVersioning { get; }

    bool RequiresSealedWrites { get; }

    ISaveBackend? InnerBackend { get; }
}

internal static class SaveBackendCapabilities
{
    public static bool SupportsGeneration(ISaveBackend backend) =>
        backend is ISaveBackendCapabilities capabilities
            ? capabilities.SupportsGeneration
            : backend is IGenerationBackend;

    public static bool SupportsVersioning(ISaveBackend backend) =>
        backend is ISaveBackendCapabilities capabilities
            ? capabilities.SupportsVersioning
            : backend is IVersionedSaveBackend;

    public static bool RequiresSealedWrites(ISaveBackend backend) =>
        backend is ISaveBackendCapabilities capabilities && capabilities.RequiresSealedWrites;

    public static bool IsKnownStandaloneBackend(ISaveBackend backend)
    {
        var current = backend;
        while (current is ISaveBackendCapabilities capabilities && capabilities.InnerBackend is not null)
            current = capabilities.InnerBackend;

        return current is InMemorySaveBackend;
    }
}

// 装飾バックエンド間で終了要求・進行中操作の排出・終了結果の共有を一元化する。
internal sealed class DecoratorLifecycle
{
    private readonly string _ownerName;
    private readonly ISaveBackend _inner;
    private readonly Action? _onBeforeDispose;
    private readonly object _gate = new();
    private int _activeOperations;
    private bool _disposeRequested;
    private bool _cleanupStarted;
    private TaskCompletionSource<bool>? _completionTcs;

    public DecoratorLifecycle(string ownerName, ISaveBackend inner, Action? onBeforeDispose)
    {
        _ownerName = ownerName;
        _inner = inner;
        _onBeforeDispose = onBeforeDispose;
    }

    public void EnterOperation()
    {
        lock (_gate)
        {
            if (_disposeRequested)
                throw new ObjectDisposedException(_ownerName);
            _activeOperations++;
        }
    }

    public void ExitOperationSync()
    {
        var shouldCleanup = false;
        TaskCompletionSource<bool>? completionTcs = null;

        lock (_gate)
        {
            _activeOperations--;
            if (_activeOperations == 0 && _disposeRequested && !_cleanupStarted)
            {
                _cleanupStarted = true;
                shouldCleanup = true;
                completionTcs = _completionTcs ??= CreateCompletionSource();
            }
        }

        if (shouldCleanup)
            RunCleanupSync(completionTcs!, rethrow: false);
    }

    public ValueTask ExitOperationAsync()
    {
        var shouldCleanup = false;
        TaskCompletionSource<bool>? completionTcs = null;

        lock (_gate)
        {
            _activeOperations--;
            if (_activeOperations == 0 && _disposeRequested && !_cleanupStarted)
            {
                _cleanupStarted = true;
                shouldCleanup = true;
                completionTcs = _completionTcs ??= CreateCompletionSource();
            }
        }

        return shouldCleanup ? RunCleanupAsync(completionTcs!, rethrow: false) : default;
    }

    public void Dispose()
    {
        var shouldCleanup = false;
        TaskCompletionSource<bool> completionTcs;

        lock (_gate)
        {
            _disposeRequested = true;
            completionTcs = _completionTcs ??= CreateCompletionSource();
            if (!_cleanupStarted && _activeOperations == 0)
            {
                _cleanupStarted = true;
                shouldCleanup = true;
            }
        }

        if (shouldCleanup)
            RunCleanupSync(completionTcs, rethrow: true);
    }

    public ValueTask DisposeAsync()
    {
        var shouldCleanup = false;
        TaskCompletionSource<bool> completionTcs;

        lock (_gate)
        {
            _disposeRequested = true;
            completionTcs = _completionTcs ??= CreateCompletionSource();
            if (!_cleanupStarted && _activeOperations == 0)
            {
                _cleanupStarted = true;
                shouldCleanup = true;
            }
        }

        if (shouldCleanup)
            return RunCleanupAsync(completionTcs, rethrow: true);

        return new ValueTask(completionTcs.Task);
    }

    private void RunCleanupSync(TaskCompletionSource<bool> completionTcs, bool rethrow)
    {
        try
        {
            try
            {
                _onBeforeDispose?.Invoke();
            }
            finally
            {
                (_inner as IDisposable)?.Dispose();
            }
        }
        catch (Exception ex)
        {
            completionTcs.TrySetException(ex);
            // 同期 Dispose のみが呼ばれた場合に未観測タスク例外とならないよう観測済みにしておく。
            _ = completionTcs.Task.Exception;
            if (rethrow)
                throw;
            return;
        }

        completionTcs.TrySetResult(true);
    }

    private async ValueTask RunCleanupAsync(TaskCompletionSource<bool> completionTcs, bool rethrow)
    {
        try
        {
            try
            {
                _onBeforeDispose?.Invoke();
            }
            finally
            {
                if (_inner is IAsyncDisposable asyncInner)
                    await asyncInner.DisposeAsync().ConfigureAwait(false);
                else
                    (_inner as IDisposable)?.Dispose();
            }
        }
        catch (Exception ex)
        {
            completionTcs.TrySetException(ex);
            _ = completionTcs.Task.Exception;
            if (rethrow)
                throw;
            return;
        }

        completionTcs.TrySetResult(true);
    }

    private static TaskCompletionSource<bool> CreateCompletionSource() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
