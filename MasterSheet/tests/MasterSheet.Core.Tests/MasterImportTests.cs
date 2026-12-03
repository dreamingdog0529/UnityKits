using System.Collections.Generic;
using MasterMemory;
using MessagePack;
using NUnit.Framework;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.Core.Tests;

public class MasterImportTests
{
    private static readonly string[] _namespaceName = new[] { "Id", "Value", "Name" };
    private static readonly string[] _expected3 = new[] { "Unique id", "Display name" };
    private static readonly string[] _expected2 = new[] { "Id", "Name" };
    private static readonly string[] _expected = new[] { "Id", "Name", "Value" };

    [Test]
    public void GeneratedSchema_SampleMaster_BuildsSchemaWithMemoryTableNameAndColumns()
    {
        var schema = SampleMasterSheet.Schema;

        Assert.That(schema.TableName, Is.EqualTo("sample_master"));
        Assert.That(schema.ColumnNames, Is.EqualTo(_expected));
        Assert.That(schema.Columns[0].IsPrimaryKey, Is.True);
        Assert.That(schema.Fingerprint, Is.Not.Empty);
    }

    [Test]
    public void GeneratedSchema_WithDescriptions_HeadersUsePropertyNamesAndImportMatchesThem()
    {
        var schema = DescribedMasterSheet.Schema;

        Assert.That(schema.ColumnNames, Is.EqualTo(_expected2));

        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "1", "Alpha" },
            }
        );

        var records = DescribedMasterSheet.ParseAll(table);
        Assert.That(records.Count, Is.EqualTo(1));
        Assert.That(records[0].Id, Is.EqualTo(1));
        Assert.That(records[0].Name, Is.EqualTo("Alpha"));
    }

    [Test]
    public void GeneratedSchema_DuplicateDescriptions_BuildsWithPropertyNameHeaders()
    {
        var schema = DuplicateDescriptionMasterSheet.Schema;

        Assert.That(schema.ColumnNames, Is.EqualTo(_expected2));
        Assert.That(schema.Columns[0].Description, Is.EqualTo("Same label"));
        Assert.That(schema.Columns[1].Description, Is.EqualTo("Same label"));
    }

    [Test]
    public void ParseAll_ValidRows_ReturnsRecords()
    {
        var schema = SampleMasterSheet.Schema;
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "Alpha", "10" },
                new List<object> { "2", "Bravo", "20" },
            }
        );

        var records = SampleMasterSheet.ParseAll(table);

        Assert.That(records.Count, Is.EqualTo(2));
        Assert.That(records[0].Id, Is.EqualTo(1));
        Assert.That(records[0].Name, Is.EqualTo("Alpha"));
        Assert.That(records[0].Value, Is.EqualTo(10));
        Assert.That(records[1].Name, Is.EqualTo("Bravo"));
    }

    [Test]
    public void TryParseAll_InvalidNumber_ReportsTypeMismatch()
    {
        var schema = SampleMasterSheet.Schema;
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "x", "Alpha", "10" },
            }
        );

        var result = SampleMasterSheet.TryParseAll(table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Report.Problems[0].Code, Is.EqualTo("TypeMismatch"));
        Assert.That(result.Report.Problems[0].Column, Is.EqualTo("Id"));
        Assert.That(result.Report.Problems[0].Row, Is.EqualTo(2));
    }

    [Test]
    public void TryParseAll_DuplicatePrimaryKey_ReportsUnique()
    {
        var schema = SampleMasterSheet.Schema;
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "Alpha", "10" },
                new List<object> { "1", "Bravo", "20" },
            }
        );

        var result = SampleMasterSheet.TryParseAll(table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Report.Problems, Has.Some.Matches<ValidationProblem>(p => p.Code == "Unique"));
    }

    [Test]
    public void ValidateHeadersMatch_WrongHeader_Throws()
    {
        var schema = SampleMasterSheet.Schema;
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Title", "Value" },
            }
        );

        Assert.Throws<System.InvalidOperationException>(() => table.ValidateHeadersMatch(schema));
    }

    [Test]
    public void ValidateHeadersMatch_ExtraColumn_Throws()
    {
        var schema = SampleMasterSheet.Schema;
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value", "Extra" },
            }
        );

        Assert.Throws<System.InvalidOperationException>(() => table.ValidateHeadersMatch(schema));
    }

    [Test]
    public void TryParseAll_ExtraHeader_ReportsHeaderExtra()
    {
        var schema = SampleMasterSheet.Schema;
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value", "Extra" },
                new List<object> { "1", "Alpha", "10", "x" },
            }
        );

        var result = SampleMasterSheet.TryParseAll(table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Records, Is.Empty);
        Assert.That(result.Report.Problems[0].Code, Is.EqualTo("HeaderExtra"));
    }

    [Test]
    public void TryParseAll_MissingHeader_ReportsHeaderMissing()
    {
        var schema = SampleMasterSheet.Schema;
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "1", "Alpha" },
            }
        );

        var result = SampleMasterSheet.TryParseAll(table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Report.Problems[0].Code, Is.EqualTo("HeaderMissing"));
    }

    [Test]
    public void TryParseAll_RenamedHeader_ReportsHeaderMismatch()
    {
        var schema = SampleMasterSheet.Schema;
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Title", "Value" },
                new List<object> { "1", "Alpha", "10" },
            }
        );

        var result = SampleMasterSheet.TryParseAll(table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Report.Problems[0].Code, Is.EqualTo("HeaderMismatch"));
    }

    [Test]
    public void GeneratedSheetHelper_ExposesSchemaAndParseAll()
    {
        Assert.That(SampleMasterSheet.TableName, Is.EqualTo("sample_master"));
        Assert.That(SampleMasterSheet.ColumnNames, Is.EqualTo(_expected));

        var table = SheetTable.FromRawRows(
            SampleMasterSheet.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "7", "Generated", "70" },
            }
        );

        var records = SampleMasterSheet.ParseAll(table);
        Assert.That(records.Count, Is.EqualTo(1));
        Assert.That(records[0].Name, Is.EqualTo("Generated"));
    }

    [Test]
    public void GeneratedSchema_IsStaticAndMatchesNamespacedFingerprint()
    {
        var generated = SampleMasterSheet.Schema;

        Assert.That(generated.TableName, Is.EqualTo("sample_master"));
        Assert.That(generated.ColumnNames, Is.EqualTo(SampleMasterSheet.ColumnNames));
        Assert.That(generated.Columns[0].IsPrimaryKey, Is.True);

        var namespaced = SampleMasterSheet.CreateSchema("Card");
        Assert.That(namespaced.NamespaceName, Is.EqualTo("Card"));
        Assert.That(namespaced.Fingerprint, Is.EqualTo(generated.Fingerprint));
    }

    [Test]
    public void Fingerprint_ChangesWhenColumnOrValidationChanges()
    {
        var baseSchema = SampleMasterSheet.Schema;
        var reorderedColumns = new[] { baseSchema.Columns[1], baseSchema.Columns[0], baseSchema.Columns[2] };
        var otherOrder = new MasterSchema(baseSchema.TableName, null, typeof(SampleMaster), reorderedColumns);

        Assert.That(otherOrder.Fingerprint, Is.Not.EqualTo(baseSchema.Fingerprint));
        Assert.That(baseSchema.Fingerprint, Is.EqualTo(SampleMasterSheet.Schema.Fingerprint));
    }
}

[MemoryTable("described_master"), MessagePackObject(true)]
public record DescribedMaster
{
    [PrimaryKey]
    [MasterDescription("Unique id", Example = "1")]
    public int Id { get; init; }

    [MasterDescription("Display name", Example = "Alpha")]
    public string Name { get; init; } = string.Empty;
}

[MemoryTable("dup_desc_master"), MessagePackObject(true)]
public record DuplicateDescriptionMaster
{
    [PrimaryKey]
    [MasterDescription("Same label")]
    public int Id { get; init; }

    [MasterDescription("Same label")]
    public string Name { get; init; } = string.Empty;
}
