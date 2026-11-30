using MasterSheet.Core;
using NUnit.Framework;

namespace MasterSheet.GoogleSync.Tests;

public class SheetTemplateOptionsTests
{
    [Test]
    public void Default_Uses100DataRows()
    {
        Assert.That(SheetTemplateOptions.Default.NormalizedDataRowCount, Is.EqualTo(100));
        Assert.That(SheetTemplateOptions.Default.EndDataRowIndexExclusive, Is.EqualTo(101));
    }

    [Test]
    public void CustomDataRowCount_NormalizesEndIndex()
    {
        var options = new SheetTemplateOptions { DataRowCount = 500 };
        Assert.That(options.NormalizedDataRowCount, Is.EqualTo(500));
        Assert.That(options.EndDataRowIndexExclusive, Is.EqualTo(501));
    }

    [Test]
    public void InvalidDataRowCount_FallsBackToDefault()
    {
        var options = new SheetTemplateOptions { DataRowCount = 0 };
        Assert.That(
            options.NormalizedDataRowCount,
            Is.EqualTo(SheetTemplateOptions.DefaultDataRowCount)
        );
    }

    [Test]
    public void BuildDataValidationRequests_HonorsCustomEndRow()
    {
        var requests = MasterSheetTemplateGenerator.BuildDataValidationRequests(
            MasterSchemaFactory.FromRecordType<SampleMaster>(),
            sheetId: 1,
            endDataRowIndexExclusive: 51
        );

        Assert.That(requests, Is.Not.Empty);
        var range = requests[0].SetDataValidation.Range;
        Assert.That(range.EndRowIndex, Is.EqualTo(51));
    }
}
