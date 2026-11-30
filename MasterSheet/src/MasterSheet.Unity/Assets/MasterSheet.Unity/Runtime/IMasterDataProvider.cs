using MasterMemory;

namespace MasterSheet.Unity
{
    public interface IMasterDataProvider<TDatabase>
        where TDatabase : MemoryDatabaseBase
    {
        TDatabase Database { get; }
    }
}
