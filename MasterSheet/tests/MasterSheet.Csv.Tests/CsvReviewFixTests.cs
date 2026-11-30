using System.Collections.Generic;
using System.IO;
using MasterSheet.Core;
using NUnit.Framework;

namespace MasterSheet.Csv.Tests;

public class CsvReviewFixTests
{
    string tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        tempDir = Path.Combine(
            Path.GetTempPath(),
            "mastersheet-csv-review-" + Path.GetRandomFileName()
        );
        Directory.CreateDirectory(tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void WriteRead_MultilineAndQuotedFields_RoundTrip()
    {
        var table = SheetTable.FromRawRows(
            "t",
            new List<IList<object>>
            {
                new List<object> { "Id", "Text" },
                new List<object> { "1", "line1\nline2 \"quoted\"" },
                new List<object> { "2", "plain" },
            }
        );

        var path = Path.Combine(tempDir, "t.csv");
        CsvIO.WriteTable(path, table);
        var read = CsvIO.ReadFile(path, "t");

        Assert.That(read.Rows.Count, Is.EqualTo(2));
        Assert.That(read.Rows[0][1].Text, Is.EqualTo("line1\nline2 \"quoted\""));
        Assert.That(read.Rows[1][1].Text, Is.EqualTo("plain"));
    }

    [Test]
    public void ParseLines_QuotedMultilineField_StaysOneRecord()
    {
        var lines = new List<string> { "Id,Text", "1,\"line1", "line2\"", "2,plain" };

        var table = CsvIO.ParseLines("t", lines);

        Assert.That(table.Rows.Count, Is.EqualTo(2));
        Assert.That(table.Rows[0][1].Text, Is.EqualTo("line1\nline2"));
        Assert.That(table.Rows[1][0].Text, Is.EqualTo("2"));
    }
}
