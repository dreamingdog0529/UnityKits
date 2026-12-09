using System;
using System.Collections.Generic;
using MasterMemory;
using MessagePack;
using MessagePack.Resolvers;
using UnityKits.MasterSerializer;
using UnityKits.MasterSerializer.Editor;
using YourGame.Master.Tables;

namespace YourGame.Master.Editor;

sealed class GameMasterTableRegistryProvider : IMasterTableRegistryProvider
{
    static readonly IFormatterResolver _resolver = CompositeResolver.Create(
        MasterMemoryResolver.Instance,
        StandardResolver.Instance
    );

    public IReadOnlyList<IMasterRegistry> GetRegistries() =>
        new IMasterRegistry[]
        {
            MasterRegistry
                .CreateBuilder<DatabaseBuilder>("Game")
                .Add(ItemMasterTable.Definition, static (b, rows) => b.Append(rows))
                .Build(),
        };

    public DatabaseBuilderBase CreateDatabaseBuilder() => new DatabaseBuilder(_resolver);

    public void ValidateBinary(ReadOnlyMemory<byte> binary) =>
        _ = new MemoryDatabase(binary.ToArray(), internString: true, formatterResolver: _resolver);
}
