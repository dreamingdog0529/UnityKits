using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.MasterSerializer
{
    /// <summary>
    /// 型に依存しないマスタデータプロバイダの観測・制御契約。
    /// </summary>
    public interface IMasterDataProvider : IDisposable
    {
        string Key { get; }

        bool IsLoaded { get; }

        int LastByteCount { get; }

        int LoadCount { get; }

        DateTimeOffset? LastLoadedAtUtc { get; }

        Exception? LastError { get; }

        event Action<bool>? IsLoadedChanged;

        event Action<MasterDataLoadFailedEventArgs>? LoadFailed;

        event Action? Unloaded;

        ValueTask ReloadUntypedAsync(CancellationToken cancellationToken = default);

        void Unload();
    }

    /// <summary>
    /// 型付きマスタデータプロバイダの契約。
    /// </summary>
    public interface IMasterDataProvider<TDatabase> : IMasterDataProvider
        where TDatabase : class
    {
        TDatabase Database { get; }

        event Action<MasterDataLoadedEventArgs<TDatabase>>? Loaded;

        bool TryGetDatabase([NotNullWhen(true)] out TDatabase? database);

        ValueTask<TDatabase> LoadAsync(CancellationToken cancellationToken = default);

        ValueTask<TDatabase> ReloadAsync(CancellationToken cancellationToken = default);
    }
}
