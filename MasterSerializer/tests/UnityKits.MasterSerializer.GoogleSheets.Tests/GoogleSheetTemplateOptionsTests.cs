using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.MasterSerializer.GoogleSheets.Tests.Tables;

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
        Assert.That(addSheet.Properties.GridProperties, Is.Null);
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
