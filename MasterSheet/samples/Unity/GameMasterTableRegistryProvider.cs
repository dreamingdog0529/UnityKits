using System.Collections.Generic;
using MasterMemory;
using MasterMemory.Validation;
using MasterSheet.Core;
using MasterSheet.Unity.Editor;
using YourGame.Master;

namespace YourGame.Master.Editor;

sealed class GameMasterTableRegistryProvider : IMasterTableRegistryProvider
{
    public IReadOnlyDictionary<string, MasterRegistry> GetRegistriesByNamespace() =>
        new Dictionary<string, MasterRegistry>
        {
            ["Game"] = MasterRegistry
                .CreateBuilder()
                .Add(
                    ItemMasterSheet.CreateBinding(
                        (builder, rows) => ((DatabaseBuilder)builder).Append(rows)
                    )
                )
                .Build(),
        };

    public DatabaseBuilderBase CreateBuilder() => new DatabaseBuilder();

    public ValidateResult Validate(byte[] binary) => new MemoryDatabase(binary).Validate();
}
