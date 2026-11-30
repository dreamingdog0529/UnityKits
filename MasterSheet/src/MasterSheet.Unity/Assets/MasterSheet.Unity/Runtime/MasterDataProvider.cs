using System;
using MasterMemory;

namespace MasterSheet.Unity
{
    public sealed class MasterDataProvider<TDatabase> : IMasterDataProvider<TDatabase>
        where TDatabase : MemoryDatabaseBase
    {
        TDatabase? _database;

        public TDatabase Database =>
            _database
            ?? throw new InvalidOperationException(
                $"{nameof(MasterDataProvider<TDatabase>)} has not been initialized yet."
            );

        public void Initialize(TDatabase database)
        {
            _database = database;
        }
    }
}
