using System.Collections.Generic;
using MasterMemory;
using MessagePack;
using NUnit.Framework;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.SourceGenerator.IntegrationTests;

[MemoryTable("pack_sample"), MessagePackObject(true)]
public record PackSampleMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterRequired]
    public string Name { get; init; } = string.Empty;
}

public class GeneratedSheetFromPackageTests
{
    [Test]
    public void PackedAnalyzer_GeneratesSheetHelperAndParses()
    {
        Assert.That(PackSampleMasterSheet.TableName, Is.EqualTo("pack_sample"));
        Assert.That(PackSampleMasterSheet.Schema.Columns.Count, Is.EqualTo(2));
        Assert.That(PackSampleMasterSheet.Schema.Columns[0].IsPrimaryKey, Is.True);

        var table = SheetTable.FromRawRows(
            PackSampleMasterSheet.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "3", "FromPackage" },
            }
        );

        var rows = PackSampleMasterSheet.ParseAll(table);
        Assert.That(rows.Count, Is.EqualTo(1));
        Assert.That(rows[0].Name, Is.EqualTo("FromPackage"));
    }
}
