using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.Csv.Tests;

public class CsvMasterSheetStoreTests
{
    private static readonly string[] _expected2 = new[] { "1", "Hello, World", "3" };
    private static readonly string[] _expected = new[] { "Id", "Name", "Value" };
    string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "mastersheet-csv-tests-" + Path.GetRandomFileName());
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public async Task PrepareTemplate_Create_WritesHeaderOnly()
    {
        var store = new CsvMasterSheetStore(_tempDir);
        var schema = SampleMasterSheet.Schema;

        await store.PrepareTemplateAsync(schema);

        var path = store.GetPath(schema);
        Assert.That(File.Exists(path), Is.True);
        var text = File.ReadAllText(path);
        Assert.That(text.Trim(), Is.EqualTo("Id,Name,Value"));
    }

    [Test]
    public async Task AppendMissingColumns_AppendsTrailingColumn()
    {
        var path = Path.Combine(_tempDir, "sample_master.csv");
        File.WriteAllText(path, "Id,Name\n1,Alpha\n");

        var store = new CsvMasterSheetStore(_tempDir);
        var msg = await store.PrepareTemplateAsync(SampleMasterSheet.Schema, PrepareTemplateOptions.AppendMissing);

        Assert.That(msg, Does.Contain("Value"));
        var table = await store.DownloadAsync(SampleMasterSheet.Schema);
        Assert.That(table.Headers, Is.EqualTo(_expected));
        Assert.That(table.Rows.Count, Is.EqualTo(1));
        Assert.That(table.Rows[0][0].Text, Is.EqualTo("1"));
        Assert.That(table.Rows[0][1].Text, Is.EqualTo("Alpha"));
        Assert.That(table.Rows[0][2].IsBlank, Is.True);
    }

    [Test]
    public async Task Download_And_GeneratedParseAll_RoundTrip()
    {
        var path = Path.Combine(_tempDir, "sample_master.csv");
        File.WriteAllText(path, "Id,Name,Value\n1,Alpha,10\n2,Bravo,20\n");

        var store = new CsvMasterSheetStore(_tempDir);
        var table = await store.DownloadAsync(SampleMasterSheet.Schema);
        var records = SampleMasterSheet.ParseAll(table);

        Assert.That(records.Count, Is.EqualTo(2));
        Assert.That(records[0].Name, Is.EqualTo("Alpha"));
        Assert.That(records[1].Value, Is.EqualTo(20));
    }

    [Test]
    public async Task Rebuild_RemapsByColumnName()
    {
        var path = Path.Combine(_tempDir, "sample_master.csv");
        File.WriteAllText(path, "Name,Id,Value\nAlpha,1,10\n");

        var store = new CsvMasterSheetStore(_tempDir);
        await store.PrepareTemplateAsync(SampleMasterSheet.Schema, PrepareTemplateOptions.Rebuild);

        var table = await store.DownloadAsync(SampleMasterSheet.Schema);
        Assert.That(table.Headers, Is.EqualTo(_expected));
        var records = SampleMasterSheet.ParseAll(table);
        Assert.That(records[0].Id, Is.EqualTo(1));
        Assert.That(records[0].Name, Is.EqualTo("Alpha"));
    }

    [Test]
    public void CsvIO_EscapesQuotedFields()
    {
        var line = CsvIO.ParseLine("1,\"Hello, World\",3");
        Assert.That(line, Is.EqualTo(_expected2));
        Assert.That(CsvIO.Escape("a,b"), Is.EqualTo("\"a,b\""));
    }
}
