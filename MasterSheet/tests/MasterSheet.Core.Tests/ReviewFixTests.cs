using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using MasterMemory;
using MessagePack;
using NUnit.Framework;

namespace MasterSheet.Core.Tests;

public enum ReviewStatus
{
    Active,
    Inactive,
}

[MemoryTable("nullable_enum_master"), MessagePackObject(true)]
public record NullableEnumMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    public ReviewStatus? Status { get; init; }
}

[MemoryTable("pattern_master"), MessagePackObject(true)]
public record PatternMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterPattern("(a+)+$")]
    public string Code { get; init; } = string.Empty;
}

public class ReviewFixTests
{
    [Test]
    public void TryParseAll_EquivalentNumericKeys_ReportsUnique()
    {
        var schema = MasterSchemaFactory.FromRecordType<SampleMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "01", "Alpha", "10" },
                new List<object> { "1", "Bravo", "20" },
            }
        );

        var result = MasterImport.TryParseAll<SampleMaster>(schema, table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(
            result.Report.Problems,
            Has.Some.Matches<ValidationProblem>(p => p.Code == "Unique")
        );
    }

    [Test]
    public void ReferenceValidator_EquivalentNumericNotation_ReturnsNoProblems()
    {
        var registry = MasterRegistry
            .CreateBuilder()
            .Add(
                MasterTableBinding.CreateWithReflection<RefParentMaster>(null, (builder, rows) =>
                    ((DatabaseBuilder)builder).Append(rows)
                )
            )
            .Add(
                MasterTableBinding.CreateWithReflection<RefChildMaster>(null, (builder, rows) =>
                    ((DatabaseBuilder)builder).Append(rows)
                )
            )
            .Build();

        var tables = new Dictionary<string, SheetTable>
        {
            ["ref_parent_master"] = SheetTable.FromRawRows(
                "ref_parent_master",
                new List<IList<object>>
                {
                    new List<object> { "Id", "Name" },
                    new List<object> { "01", "Alpha" },
                }
            ),
            ["ref_child_master"] = SheetTable.FromRawRows(
                "ref_child_master",
                new List<IList<object>>
                {
                    new List<object> { "Id", "ParentId" },
                    new List<object> { "10", "1" },
                }
            ),
        };

        var problems = MasterReferenceValidator.Validate(registry, tables);

        Assert.That(problems, Is.Empty);
    }

    [Test]
    public void Extract_NullableEnum_ReturnsOneOfListValidation()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(NullableEnumMaster),
            new[] { nameof(NullableEnumMaster.Status) }
        );

        Assert.That(result[0].Validation, Is.Not.Null);
        Assert.That(
            result[0].Validation!.Sources,
            Has.Some.Matches<MasterFieldValidationSource>(s =>
                s.Kind == MasterFieldValidationKind.OneOfList
            )
        );
        Assert.That(result[0].TypeLabel, Does.Contain("ReviewStatus"));
    }

    [Test]
    public void Extract_NullableBoolAndDateTime_ReturnTypeDrivenValidation()
    {
        var result = MasterFieldMetadataExtractor.Extract(
            typeof(NullableScalarMaster),
            new[] { nameof(NullableScalarMaster.Flag), nameof(NullableScalarMaster.At) }
        );

        Assert.That(
            result[0].Validation!.Sources,
            Has.Some.Matches<MasterFieldValidationSource>(s =>
                s.Kind == MasterFieldValidationKind.Boolean
            )
        );
        Assert.That(
            result[1].Validation!.Sources,
            Has.Some.Matches<MasterFieldValidationSource>(s =>
                s.Kind == MasterFieldValidationKind.DateIsValid
            )
        );
    }

    [Test]
    public void TryParseAll_NullableEnumUndefinedNumeric_IsRejected()
    {
        var schema = MasterSchemaFactory.FromRecordType<NullableEnumMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Status" },
                new List<object> { "1", "999" },
            }
        );

        var result = MasterImport.TryParseAll<NullableEnumMaster>(schema, table);

        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void TryParseAll_CatastrophicRegex_TimesOutAsPatternProblem()
    {
        var schema = MasterSchemaFactory.FromRecordType<PatternMaster>();
        var table = SheetTable.FromRawRows(
            schema.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Code" },
                new List<object> { "1", new string('a', 40) + "!" },
            }
        );

        var result = MasterImport.TryParseAll<PatternMaster>(schema, table);

        Assert.That(result.IsValid, Is.False);
        Assert.That(
            result.Report.Problems,
            Has.Some.Matches<ValidationProblem>(p => p.Code == "Pattern")
        );
    }

    [Test]
    public void FromRawRows_NumericCell_UsesInvariantText()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            var table = SheetTable.FromRawRows(
                "t",
                new List<IList<object>>
                {
                    new List<object> { "Id", "Price" },
                    new List<object> { 1.0d, 1234.5d },
                }
            );

            Assert.That(table.Rows[0][1].Text, Is.EqualTo("1234.5"));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    public class NullableScalarMaster
    {
        public bool? Flag { get; init; }

        public DateTime? At { get; init; }
    }
}
