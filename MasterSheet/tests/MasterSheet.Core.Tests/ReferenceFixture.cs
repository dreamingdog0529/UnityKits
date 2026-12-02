using MasterMemory;
using MessagePack;

namespace UnityKits.MasterSheet.Core.Tests;

[MemoryTable("ref_parent_master"), MessagePackObject(true)]
public record RefParentMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;
}

[MemoryTable("ref_child_master"), MessagePackObject(true)]
public record RefChildMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterReference(typeof(RefParentMaster))]
    public int ParentId { get; init; }
}
