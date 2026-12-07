using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using UnityKits.MasterSerializer.Tests.Tables;

namespace UnityKits.MasterSerializer.Tests;

public class MasterImportTests
{
    static readonly string[] _expectedTags = { "sword", "fire", "rare" };
    static readonly int[] _expectedLevels = { 1, 5, 10 };

    [Test]
    public void TryParseRow_ValidPositionalRecordWithAllTypes_ParsesCleanly()
    {
        var row = new TableRow(
            2,
            new[]
            {
                new CellValue("42"),
                new CellValue("AB-123"),
                new CellValue("Beta"),
                new CellValue("Epic"),
                new CellValue("1"),
                new CellValue("19.95"),
                new CellValue("2026-01-15T12:30:00Z"),
                new CellValue(""),
                new CellValue("sword, fire, rare"),
                new CellValue("1, 5, 10"),
            }
        );

        var problems = new List<ValidationProblem>();
        var ok = RichMasterTable.TryParseRow(in row, out var parsed, problems);

        Assert.That(ok, Is.True);
        Assert.That(problems, Is.Empty);
        Assert.That(parsed.Id, Is.EqualTo(42));
        Assert.That(parsed.Code, Is.EqualTo("AB-123"));
        Assert.That(parsed.Category, Is.EqualTo("Beta"));
        Assert.That(parsed.Rarity, Is.EqualTo(ItemRarity.Epic));
        Assert.That(parsed.IsEnabled, Is.True);
        Assert.That(parsed.Price, Is.EqualTo(19.95m));
        Assert.That(
            parsed.ReleasedAt.ToUniversalTime(),
            Is.EqualTo(
                DateTime.Parse("2026-01-15T12:30:00Z", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal)
            )
        );
        Assert.That(parsed.OptionalBonus, Is.Null);
        Assert.That(parsed.Tags, Is.EqualTo(_expectedTags));
        Assert.That(parsed.Levels, Is.EqualTo(_expectedLevels));
    }

    [Test]
    public void TryParseRow_ConstraintViolations_CollectsAllProblems()
    {
        var row = new TableRow(
            3,
            new[]
            {
                new CellValue("not-an-int"),
                new CellValue("bad-code"),
                new CellValue("Unknown"),
                new CellValue("Legendary"),
                new CellValue("maybe"),
                new CellValue("10"),
                new CellValue("not-a-date"),
                new CellValue("abc"),
                new CellValue(""),
                new CellValue("1,x"),
            }
        );

        var problems = new List<ValidationProblem>();
        var ok = RichMasterTable.TryParseRow(in row, out _, problems);

        Assert.That(ok, Is.False);
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "Id" && p.Code == "TypeMismatch")
        );
        Assert.That(problems, Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "Code" && p.Code == "Pattern"));
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "Category" && p.Code == "Choices")
        );
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "Rarity" && p.Code == "TypeMismatch")
        );
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "IsEnabled" && p.Code == "TypeMismatch")
        );
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "ReleasedAt" && p.Code == "TypeMismatch")
        );
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "OptionalBonus" && p.Code == "TypeMismatch")
        );
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "Levels" && p.Code == "TypeMismatch")
        );
    }

    [Test]
    public void TryParseRow_RangeAndRequiredViolations_ReportsExpectedCodes()
    {
        var row = new TableRow(2, new[] { new CellValue("1"), new CellValue("   "), new CellValue("5000") });
        var problems = new List<ValidationProblem>();

        var ok = SampleMasterTable.TryParseRow(in row, out _, problems);

        Assert.That(ok, Is.False);
        Assert.That(problems, Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "Name" && p.Code == "Required"));
        Assert.That(problems, Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "Value" && p.Code == "Range"));
    }

    [Test]
    public void ValidateSchemaOnly_EquivalentNumericPrimaryKeys_ReportsUnique()
    {
        var table = TableData.FromRawRows(
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "01", "Alpha", "10" },
                new List<object> { "1", "Bravo", "20" },
            }
        );

        var problems = new List<ValidationProblem>();
        MasterImport.ValidateSchemaOnly(SampleMasterTable.Schema, table, problems);

        Assert.That(problems, Has.Some.Matches<ValidationProblem>(p => p.Code == "Unique" && p.RowNumber == 3));
    }
}
