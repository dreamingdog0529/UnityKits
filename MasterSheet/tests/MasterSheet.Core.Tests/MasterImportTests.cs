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
    public void FromRecordType_SampleMaster_BuildsSchemaWithMemoryTableNameAndColumns()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();

        Assert.That(schema.TableName, Is.EqualTo("sample_master"));
        Assert.That(schema.ColumnNames, Is.EqualTo(_expected));
        Assert.That(schema.HeaderLabels, Is.EqualTo(_expected));
        Assert.That(schema.Columns[0].IsPrimaryKey, Is.True);
        Assert.That(schema.Fingerprint, Is.Not.Empty);
    }

    [Test]
    public void FromRecordType_WithDescriptions_HeaderLabelsUseDescriptionAndImportMatchesThem()
    {
        var schema = MasterSchemaFactory.FromRecordType<DescribedMaster>();

        Assert.That(schema.ColumnNames, Is.EqualTo(_expected2));
        Assert.That(schema.HeaderLabels, Is.EqualTo(_expected3));

        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Unique id", "Display name" },
                new List<object> { "1", "Alpha" },
            }
        );

        var records = MasterImport.ParseAll<DescribedMaster>(schema, table);
        Assert.That(records.Count, Is.EqualTo(1));
        Assert.That(records[0].Id, Is.EqualTo(1));
        Assert.That(records[0].Name, Is.EqualTo("Alpha"));
    }

    [Test]
    public void FromRecordType_DuplicateDescriptions_Throws()
    {
        Assert.Throws<System.ArgumentException>(() => MasterSchemaFactory.FromRecordType<DuplicateDescriptionMaster>());
    }

    [Test]
    public void ParseAll_ValidRows_ReturnsRecords()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "Alpha", "10" },
                new List<object> { "2", "Bravo", "20" },
            }
        );

        var records = MasterImport.ParseAll<SampleMaster>(schema, table);

        Assert.That(records.Count, Is.EqualTo(2));
        Assert.That(records[0].Id, Is.EqualTo(1));
        Assert.That(records[0].Name, Is.EqualTo("Alpha"));
        Assert.That(records[0].Value, Is.EqualTo(10));
        Assert.That(records[1].Name, Is.EqualTo("Bravo"));
    }

    [Test]
    public void TryParseAll_InvalidNumber_ReportsTypeMismatch()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "x", "Alpha", "10" },
            }
        );

        var result = MasterImport.TryParseAll<SampleMaster>(schema, table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Report.Problems[0].Code, Is.EqualTo("TypeMismatch"));
        Assert.That(result.Report.Problems[0].Column, Is.EqualTo("Id"));
        Assert.That(result.Report.Problems[0].Row, Is.EqualTo(2));
    }

    [Test]
    public void TryParseAll_DuplicatePrimaryKey_ReportsUnique()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "Alpha", "10" },
                new List<object> { "1", "Bravo", "20" },
            }
        );

        var result = MasterImport.TryParseAll<SampleMaster>(schema, table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Report.Problems, Has.Some.Matches<ValidationProblem>(p => p.Code == "Unique"));
    }

    [Test]
    public void EnsureHeadersMatch_WrongHeader_Throws()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Title", "Value" },
            }
        );

        Assert.Throws<System.InvalidOperationException>(() => table.EnsureHeadersMatch(schema));
    }

    [Test]
    public void EnsureHeadersMatch_ExtraColumn_Throws()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value", "Extra" },
            }
        );

        Assert.Throws<System.InvalidOperationException>(() => table.EnsureHeadersMatch(schema));
    }

    [Test]
    public void TryParseAll_ExtraHeader_ReportsHeaderExtra()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value", "Extra" },
                new List<object> { "1", "Alpha", "10", "x" },
            }
        );

        var result = MasterImport.TryParseAll<SampleMaster>(schema, table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Records, Is.Empty);
        Assert.That(result.Report.Problems[0].Code, Is.EqualTo("HeaderExtra"));
    }

    [Test]
    public void TryParseAll_MissingHeader_ReportsHeaderMissing()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "1", "Alpha" },
            }
        );

        var result = MasterImport.TryParseAll<SampleMaster>(schema, table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Report.Problems[0].Code, Is.EqualTo("HeaderMissing"));
    }

    [Test]
    public void TryParseAll_RenamedHeader_ReportsHeaderMismatch()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Title", "Value" },
                new List<object> { "1", "Alpha", "10" },
            }
        );

        var result = MasterImport.TryParseAll<SampleMaster>(schema, table);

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
    public void GeneratedSchema_IsStaticAndMatchesFactoryFingerprint()
    {
        var generated = SampleMasterSheet.Schema;
        var reflected = MasterSchemaFactory.FromRecordType<SampleMaster>(columnNames: SampleMasterSheet.ColumnNames);

        Assert.That(generated.TableName, Is.EqualTo(reflected.TableName));
        Assert.That(generated.ColumnNames, Is.EqualTo(reflected.ColumnNames));
        Assert.That(generated.Columns[0].IsPrimaryKey, Is.True);
        Assert.That(generated.Fingerprint, Is.EqualTo(reflected.Fingerprint));

        var namespaced = SampleMasterSheet.CreateSchema("Card");
        Assert.That(namespaced.NamespaceName, Is.EqualTo("Card"));
        Assert.That(namespaced.Fingerprint, Is.EqualTo(generated.Fingerprint));
    }

    [Test]
    public void Fingerprint_ChangesWhenColumnOrValidationChanges()
    {
        var baseSchema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var otherOrder = MasterSchemaFactory.FromRecordType<SampleMaster>(columnNames: _namespaceName);

        Assert.That(otherOrder.Fingerprint, Is.Not.EqualTo(baseSchema.Fingerprint));
        Assert.That(baseSchema.Fingerprint, Is.EqualTo(MasterSchemaFactory.FromRecordType<SampleMaster>().Fingerprint));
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
