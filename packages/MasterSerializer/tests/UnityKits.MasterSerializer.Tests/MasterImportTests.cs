using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using UnityKits.MasterSerializer.Schema;
using UnityKits.MasterSerializer.Tests.Tables;

namespace UnityKits.MasterSerializer.Tests;

public class MasterImportTests
{
    static readonly string[] _expectedTags = { "sword", "fire", "rare" };
    static readonly int[] _expectedLevels = { 1, 5, 10 };
    static readonly string[] _expectedRarities = { "Common", "Rare", "Epic" };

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

    [TestCase(MasterValueType.Single, "NaN", false)]
    [TestCase(MasterValueType.Single, "Infinity", false)]
    [TestCase(MasterValueType.Single, "-Infinity", false)]
    [TestCase(MasterValueType.Double, "NaN", false)]
    [TestCase(MasterValueType.Double, "Infinity", false)]
    [TestCase(MasterValueType.Double, "-Infinity", false)]
    [TestCase(MasterValueType.Single, "NaN", true)]
    [TestCase(MasterValueType.Double, "Infinity", true)]
    public void TryValidateCell_NonFiniteFloatingPoint_RejectedWithAndWithoutRange(
        MasterValueType valueType,
        string raw,
        bool withRange
    )
    {
        var constraints = withRange
            ? new MasterFieldConstraints(MinValue: 0, MaxValue: 100)
            : MasterFieldConstraints.None;
        var column = new MasterColumn("Rate", valueType, constraints: constraints);

        var ok = MasterCellParser.TryValidateCell(new CellValue(raw), column, out var errorCode, out _);

        Assert.That(ok, Is.False);
        Assert.That(errorCode, Is.EqualTo("TypeMismatch"));
    }

    [Test]
    public void Attributes_InvalidArguments_ThrowExpectedExceptions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MasterRangeAttribute(10, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MasterRangeAttribute(double.NaN, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new MasterRangeAttribute(0, double.NaN));
        Assert.Throws<ArgumentNullException>(() => _ = new MasterPatternAttribute(null!));
        Assert.Throws<ArgumentException>(() => _ = new MasterPatternAttribute(""));
    }

    [Test]
    public void TryValidateCell_OverflowBlankNonNullableAndAllBooleanLiterals_ValidateCorrectly()
    {
        var intCol = new MasterColumn("Count", MasterValueType.Int32);
        Assert.That(
            MasterCellParser.TryValidateCell(new CellValue("999999999999"), intCol, out var overflowCode, out _),
            Is.False
        );
        Assert.That(overflowCode, Is.EqualTo("TypeMismatch"));

        Assert.That(MasterCellParser.TryValidateCell(new CellValue(""), intCol, out var blankCode, out _), Is.False);
        Assert.That(blankCode, Is.EqualTo("TypeMismatch"));

        var boolCol = new MasterColumn("Flag", MasterValueType.Boolean);
        foreach (var valid in new[] { "true", "false", "True", "False", "1", "0" })
        {
            Assert.That(
                MasterCellParser.TryValidateCell(new CellValue(valid), boolCol, out _, out _),
                Is.True,
                $"Expected '{valid}' to be valid boolean"
            );
        }

        Assert.That(MasterCellParser.TryValidateCell(new CellValue("yes"), boolCol, out var boolErr, out _), Is.False);
        Assert.That(boolErr, Is.EqualTo("TypeMismatch"));
    }

    [Test]
    public void TryNormalizeKey_BooleanEnumDateTimeDecimal_NormalizesEquivalentRepresentations()
    {
        var boolCol = new MasterColumn("Flag", MasterValueType.Boolean);
        Assert.That(MasterCellParser.TryNormalizeKey(boolCol, "1", out var b1), Is.True);
        Assert.That(MasterCellParser.TryNormalizeKey(boolCol, "true", out var b2), Is.True);
        Assert.That(b1, Is.EqualTo(b2));

        var enumCol = new MasterColumn("Rarity", MasterValueType.Enum, enumValues: _expectedRarities);
        Assert.That(MasterCellParser.TryNormalizeKey(enumCol, "epic", out var e1), Is.True);
        Assert.That(MasterCellParser.TryNormalizeKey(enumCol, "EPIC", out var e2), Is.True);
        Assert.That(e1, Is.EqualTo("Epic"));
        Assert.That(e2, Is.EqualTo("Epic"));

        var dtCol = new MasterColumn("At", MasterValueType.DateTime);
        Assert.That(MasterCellParser.TryNormalizeKey(dtCol, "2026-01-15T12:30:00Z", out var d1), Is.True);
        Assert.That(MasterCellParser.TryNormalizeKey(dtCol, "2026-01-15T21:30:00+09:00", out var d2), Is.True);
        Assert.That(d1, Is.EqualTo(d2));

        var decCol = new MasterColumn("Price", MasterValueType.Decimal);
        Assert.That(MasterCellParser.TryNormalizeKey(decCol, "10.00", out var m1), Is.True);
        Assert.That(MasterCellParser.TryNormalizeKey(decCol, "10", out var m2), Is.True);
        Assert.That(m1, Is.EqualTo("10.00").Or.EqualTo(m2));
    }

    [Test]
    public void GeneratedTryParseRow_RejectsNumericEnumStringAndAcceptsCaseInsensitiveName()
    {
        var numericEnumRow = new TableRow(
            2,
            new[]
            {
                new CellValue("1"),
                new CellValue("AB-123"),
                new CellValue("Alpha"),
                new CellValue("0"),
                new CellValue("true"),
                new CellValue("1.5"),
                new CellValue("2026-01-15T12:30:00Z"),
                new CellValue(""),
                new CellValue("a"),
                new CellValue("1"),
            }
        );
        var problems = new List<ValidationProblem>();
        Assert.That(RichMasterTable.TryParseRow(in numericEnumRow, out _, problems), Is.False);
        Assert.That(
            problems,
            Has.Some.Matches<ValidationProblem>(p => p.ColumnName == "Rarity" && p.Code == "TypeMismatch")
        );

        var lowerEnumRow = new TableRow(
            3,
            new[]
            {
                new CellValue("2"),
                new CellValue("AB-123"),
                new CellValue("Alpha"),
                new CellValue("epic"),
                new CellValue("true"),
                new CellValue("1.5"),
                new CellValue("2026-01-15T12:30:00Z"),
                new CellValue(""),
                new CellValue("a"),
                new CellValue("1"),
            }
        );
        var okProblems = new List<ValidationProblem>();
        Assert.That(RichMasterTable.TryParseRow(in lowerEnumRow, out var parsed, okProblems), Is.True);
        Assert.That(okProblems, Is.Empty);
        Assert.That(parsed.Rarity, Is.EqualTo(ItemRarity.Epic));
    }
}
