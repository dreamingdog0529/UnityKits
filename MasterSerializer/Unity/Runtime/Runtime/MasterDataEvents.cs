using System;

namespace UnityKits.MasterSerializer
{
    public readonly record struct MasterDataLoadedEventArgs<TDatabase>(
        TDatabase Database,
        string Key,
        int ByteCount,
        int LoadCount,
        DateTimeOffset LoadedAtUtc
    )
        where TDatabase : class;

    public readonly record struct MasterDataLoadFailedEventArgs(
        string Key,
        Exception Exception,
        DateTimeOffset FailedAtUtc
    );
}
