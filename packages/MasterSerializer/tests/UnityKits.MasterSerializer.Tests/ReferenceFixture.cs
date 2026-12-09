using MasterMemory;

namespace UnityKits.MasterSerializer.Tests;

[MemoryTable("ref_parent_master")]
public sealed partial record RefParentMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterRequired]
    public string Code { get; init; } = string.Empty;
}

[MemoryTable("ref_child_master")]
public sealed partial record RefChildMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterReference(typeof(RefParentMaster))]
    public int? ParentId { get; init; }

    [MasterReference(typeof(RefParentMaster), nameof(RefParentMaster.Code))]
    public string? ParentCode { get; init; }
}
