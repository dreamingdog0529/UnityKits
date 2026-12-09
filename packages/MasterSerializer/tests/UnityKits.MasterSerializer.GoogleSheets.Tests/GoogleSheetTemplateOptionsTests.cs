using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.MasterSerializer.GoogleSheets.Tests.Tables;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

public class GoogleSheetTemplateOptionsTests
{
    [Test]
    public void Default_HasExpectedFlagsAndRowCount()
    {
        var opts = GoogleSheetTemplateOptions.Default;

        Assert.That(opts.NormalizedDataRowCount, Is.EqualTo(100));
        Assert.That(opts.EndDataRowIndexExclusive, Is.EqualTo(101));
        Assert.That(opts.FreezeHeaderRow, Is.True);
        Assert.That(opts.ApplyDataValidation, Is.True);
        Assert.That(opts.ApplyConditionalFormatting, Is.True);
        Assert.That(opts.ApplyHeaderNotes, Is.True);
    }

    [Test]
    public void InvalidDataRowCount_FallsBackToDefault()
    {
        var opts = new GoogleSheetTemplateOptions(DataRowCount: 0);
        Assert.That(opts.NormalizedDataRowCount, Is.EqualTo(GoogleSheetTemplateOptions.DefaultDataRowCount));
    }

    [Test]
    public async Task CreateSheetAsync_RespectsTemplateOptionFlags()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1");

        var opts = new GoogleSheetTemplateOptions(
            DataRowCount: 50,
            FreezeHeaderRow: false,
            ApplyDataValidation: false,
            ApplyConditionalFormatting: false,
            ApplyHeaderNotes: false
        );

        await SheetTemplateService.CreateSheetAsync(
            fake,
            "ss1",
            SampleMasterTable.Schema,
            opts,
            CancellationToken.None
        );

        var addSheet = fake.RecordedBatchUpdates.SelectMany(b => b.Requests).Single(r => r.AddSheet != null).AddSheet;
        Assert.That(addSheet.Properties.GridProperties, Is.Not.Null);
        Assert.That(addSheet.Properties.GridProperties.FrozenRowCount, Is.Null);
        Assert.That(addSheet.Properties.GridProperties.ColumnCount, Is.GreaterThanOrEqualTo(26));
        Assert.That(addSheet.Properties.GridProperties.RowCount, Is.GreaterThanOrEqualTo(1000));
        Assert.That(
            fake.RecordedBatchUpdates.SelectMany(b => b.Requests).Any(r => r.SetDataValidation != null),
            Is.False
        );
        Assert.That(
            fake.RecordedBatchUpdates.SelectMany(b => b.Requests).Any(r => r.AddConditionalFormatRule != null),
            Is.False
        );
    }

    [Test]
    public async Task CreateSheetAsync_WideColumnsAndLargeRowCount_ExpandsGridProperties()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1");

        var columns = new List<MasterColumn> { new("Id", MasterValueType.Int32, isPrimaryKey: true) };
        for (var i = 1; i < 30; i++)
        {
            columns.Add(new MasterColumn($"Col{i}", MasterValueType.String));
        }

        var wideSchema = new MasterSchema("WideMaster", "Id", columns);
        var opts = new GoogleSheetTemplateOptions(DataRowCount: 1500);

        await SheetTemplateService.CreateSheetAsync(fake, "ss1", wideSchema, opts, CancellationToken.None);

        var addSheet = fake.RecordedBatchUpdates.SelectMany(b => b.Requests).Single(r => r.AddSheet != null).AddSheet;
        Assert.That(addSheet.Properties.GridProperties.ColumnCount, Is.EqualTo(30));
        Assert.That(addSheet.Properties.GridProperties.RowCount, Is.EqualTo(1501));
    }

    [Test]
    public void SheetFormulaBuilder_OneSidedRangesColumnLettersAndQuotedTitle_ProduceValidFormulas()
    {
        Assert.That(SheetFormulaBuilder.ToColumnLetters(0), Is.EqualTo("A"));
        Assert.That(SheetFormulaBuilder.ToColumnLetters(25), Is.EqualTo("Z"));
        Assert.That(SheetFormulaBuilder.ToColumnLetters(26), Is.EqualTo("AA"));
        Assert.That(SheetFormulaBuilder.ToColumnLetters(51), Is.EqualTo("AZ"));
        Assert.That(SheetFormulaBuilder.ToColumnLetters(52), Is.EqualTo("BA"));
        Assert.That(SheetFormulaBuilder.QuoteSheetTitle("Hero's Table"), Is.EqualTo("'Hero''s Table'"));

        var minOnly = new MasterColumn(
            "MinCol",
            MasterValueType.Int32,
            constraints: new MasterFieldConstraints(MinValue: 10)
        );
        var minFormula = SheetFormulaBuilder.BuildViolationFormula(minOnly, 1, 1, 101, 0);
        Assert.That(minFormula, Is.Not.Null);
        Assert.That(minFormula, Does.Contain("B2>=10"));
        Assert.That(minFormula, Does.Not.Contain("Infinity"));

        var maxOnly = new MasterColumn(
            "MaxCol",
            MasterValueType.Int32,
            constraints: new MasterFieldConstraints(MaxValue: 50)
        );
        var maxFormula = SheetFormulaBuilder.BuildViolationFormula(maxOnly, 2, 1, 101, 0);
        Assert.That(maxFormula, Is.Not.Null);
        Assert.That(maxFormula, Does.Contain("C2<=50"));
        Assert.That(maxFormula, Does.Not.Contain("Infinity"));

        var refTarget = new MasterSchema(
            "Hero's Table",
            "Id",
            new[] { new MasterColumn("Id", MasterValueType.Int32, isPrimaryKey: true) }
        );
        var refCol = new MasterColumn(
            "HeroId",
            MasterValueType.Int32,
            constraints: new MasterFieldConstraints(ReferenceTable: "Hero's Table")
        );
        var refFormula = SheetFormulaBuilder.BuildViolationFormula(
            refCol,
            1,
            1,
            101,
            0,
            new Dictionary<string, MasterSchema> { ["Hero's Table"] = refTarget }
        );
        Assert.That(refFormula, Does.Contain("'Hero''s Table'!$A$2:$A$101"));
    }

    [Test]
    public void BuildHeaderNote_IncludesFieldDescriptionExampleKeyAndType()
    {
        var idNote = SheetHeaderNoteBuilder.BuildHeaderNote(SampleMasterTable.Schema["Id"]);
        Assert.That(idNote, Does.Contain("Field: Id"));
        Assert.That(idNote, Does.Contain("Description: Unique identifier for the sample"));
        Assert.That(idNote, Does.Contain("Example: 1"));
        Assert.That(idNote, Does.Contain("Key: Primary"));
        Assert.That(idNote, Does.Contain("Type: int"));

        var enumNote = SheetHeaderNoteBuilder.BuildHeaderNote(SampleMasterTable.Schema["Type"]);
        Assert.That(enumNote, Does.Contain("Type: Enum (Unit/Magic)"));
    }
}
