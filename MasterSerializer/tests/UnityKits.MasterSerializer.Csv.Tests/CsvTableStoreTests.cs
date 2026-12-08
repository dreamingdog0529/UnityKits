using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MessagePack.Resolvers;
using NUnit.Framework;
using UnityKits.MasterSerializer.Csv.Tests.Tables;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.Csv.Tests;

public class CsvTableStoreTests
{
    static readonly string[] _expectedHeaders = { "Id", "Name", "Value" };

    string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "masterserializer-csv-tests-" + Path.GetRandomFileName());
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
    public async Task SyncTemplate_Create_WritesHeaderOnlyAndReturnsCreated()
    {
        var store = new CsvTableStore(_tempDir);
        var result = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.CreateOnly);

        Assert.That(result.Action, Is.EqualTo(TemplateSyncAction.Created));
        Assert.That(result.AddedColumnCount, Is.EqualTo(3));
        var path = store.GetTablePath(SampleMasterTable.TableName);
        Assert.That(File.Exists(path), Is.True);
        Assert.That(File.ReadAllText(path).Trim(), Is.EqualTo("Id,Name,Value"));

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.CreateOnly)
        );
    }

    [Test]
    public async Task SyncTemplate_SkipIfExists_DoesNotModifyExistingFile()
    {
        var store = new CsvTableStore(_tempDir);
        var path = store.GetTablePath(SampleMasterTable.TableName);
        File.WriteAllText(path, "Id,Name\n1,Alpha\n");

        var result = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.SkipIfExists);

        Assert.That(result.Action, Is.EqualTo(TemplateSyncAction.Skipped));
        Assert.That(File.ReadAllText(path), Is.EqualTo("Id,Name\n1,Alpha\n"));
    }

    [Test]
    public async Task SyncTemplate_AppendMissing_AppendsTrailingColumnAndReturnsUpToDateNextTime()
    {
        var store = new CsvTableStore(_tempDir);
        var path = store.GetTablePath(SampleMasterTable.TableName);
        File.WriteAllText(path, "Id,Name\n1,Alpha\n");

        var appended = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.AppendMissing);
        Assert.That(appended.Action, Is.EqualTo(TemplateSyncAction.ColumnsAppended));
        Assert.That(appended.AddedColumnCount, Is.EqualTo(1));

        var table = await store.ReadTableAsync(SampleMasterTable.Schema);
        Assert.That(table.Headers, Is.EqualTo(_expectedHeaders));
        Assert.That(table.Rows.Count, Is.EqualTo(1));
        Assert.That(table.Rows[0][0].RawText, Is.EqualTo("1"));
        Assert.That(table.Rows[0][1].RawText, Is.EqualTo("Alpha"));
        Assert.That(table.Rows[0][2].IsBlank, Is.True);

        var second = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.AppendMissing);
        Assert.That(second.Action, Is.EqualTo(TemplateSyncAction.UpToDate));
    }

    [Test]
    public async Task SyncTemplate_Rebuild_RemapsByColumnName()
    {
        var store = new CsvTableStore(_tempDir);
        var path = store.GetTablePath(SampleMasterTable.TableName);
        File.WriteAllText(path, "Name,Id,Extra,Value\nAlpha,1,drop,10\n");

        var result = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.Rebuild);

        Assert.That(result.Action, Is.EqualTo(TemplateSyncAction.Rebuilt));
        var table = await store.ReadTableAsync(SampleMasterTable.Schema);
        Assert.That(table.Headers, Is.EqualTo(_expectedHeaders));
        Assert.That(table.Rows[0][0].RawText, Is.EqualTo("1"));
        Assert.That(table.Rows[0][1].RawText, Is.EqualTo("Alpha"));
        Assert.That(table.Rows[0][2].RawText, Is.EqualTo("10"));
    }

    [Test]
    public async Task WriteTableAndReadTable_MultilineAndQuotedFields_RoundTrip()
    {
        var store = new CsvTableStore(new CsvStoreOptions(_tempDir, newLine: "\n"));
        var table = TableData.FromRawRows(
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Value" },
                new List<object> { "1", "line1\nline2 \"quoted\", comma", "10" },
                new List<object> { "2", "plain", "20" },
            }
        );

        await store.WriteTableAsync(table);
        var read = await store.ReadTableAsync(SampleMasterTable.Schema);

        Assert.That(read.Rows.Count, Is.EqualTo(2));
        Assert.That(read.Rows[0][1].RawText, Is.EqualTo("line1\nline2 \"quoted\", comma"));
        Assert.That(read.Rows[1][1].RawText, Is.EqualTo("plain"));
    }

    [Test]
    public async Task CsvStore_WithPipeline_BuildsValidMemoryDatabase()
    {
        var store = new CsvTableStore(_tempDir);
        File.WriteAllText(store.GetTablePath(SampleMasterTable.TableName), "Id,Name,Value\n1,Alpha,10\n2,Bravo,20\n");

        var resolver = CompositeResolver.Create(MasterMemoryResolver.Instance, StandardResolver.Instance);
        var registry = MasterRegistry
            .CreateBuilder<DatabaseBuilder>("CsvTest")
            .Add(SampleMasterTable.Definition, static (b, rows) => b.Append(rows))
            .Build();
        var pipeline = new MasterSyncPipeline(store);

        var result = await pipeline.BuildAsync(registry, () => new DatabaseBuilder(resolver));
        Assert.That(result.IsSuccess, Is.True);

        var db = new MemoryDatabase(
            result.GetBinaryOrThrow().ToArray(),
            internString: true,
            formatterResolver: resolver
        );
        Assert.That(db.SampleMasterTable.FindById(1).Name, Is.EqualTo("Alpha"));
        Assert.That(db.SampleMasterTable.FindById(2).Value, Is.EqualTo(20));
    }

    [TestCase("../evil")]
    [TestCase("/tmp/evil")]
    [TestCase("a/b")]
    [TestCase(@"a\b")]
    [TestCase("..")]
    [TestCase("")]
    [TestCase("   ")]
    public void GetTablePath_PathTraversalOrInvalidTableName_ThrowsArgumentException(string tableName)
    {
        var store = new CsvTableStore(_tempDir);
        Assert.Throws<ArgumentException>(() => store.GetTablePath(tableName));
    }

    [TestCase("Name,Id,Value\nAlpha,1,10\n")]
    [TestCase("Id,Name,Value,Extra\n1,Alpha,10,x\n")]
    [TestCase("Id,Value\n1,10\n")]
    public void SyncTemplate_AppendMissing_WhenNotTrailingMissingColumns_ThrowsInvalidOperationException(string csv)
    {
        var store = new CsvTableStore(_tempDir);
        File.WriteAllText(store.GetTablePath(SampleMasterTable.TableName), csv);

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.AppendMissing)
        );
    }

    [Test]
    public void ReadTableAsync_MissingFileAndCanceledToken_ThrowExpectedExceptions()
    {
        var store = new CsvTableStore(_tempDir);
        Assert.ThrowsAsync<FileNotFoundException>(() => store.ReadTableAsync(SampleMasterTable.Schema));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(() =>
            store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.CreateOnly, cts.Token)
        );
        Assert.ThrowsAsync<OperationCanceledException>(() => store.ReadTableAsync(SampleMasterTable.Schema, cts.Token));
    }

    [Test]
    public async Task ReadTableAsync_PreservesPhysicalRowNumbersAfterBlankLinesAndHandlesSingleColumnAndBom()
    {
        var store = new CsvTableStore(_tempDir);
        var path = store.GetTablePath(SampleMasterTable.TableName);

        // UTF-8 with BOM + blank line before row 4
        var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        File.WriteAllText(path, "Id,Name,Value\n1,Alpha,10\n\n2,Bravo,20\n", utf8Bom);

        var table = await store.ReadTableAsync(SampleMasterTable.Schema);
        Assert.That(table.Headers, Is.EqualTo(_expectedHeaders));
        Assert.That(table.Rows, Has.Count.EqualTo(2));
        Assert.That(table.Rows[0].RowNumber, Is.EqualTo(2));
        Assert.That(table.Rows[1].RowNumber, Is.EqualTo(4));

        // Single-column table with blank/whitespace values
        var singleColSchema = new MasterSchema(
            "single_col",
            "Id",
            new[] { new MasterColumn("Id", MasterValueType.String, isPrimaryKey: true) }
        );
        File.WriteAllText(store.GetTablePath("single_col"), "Id\nA\n\nB\n");
        var singleTable = await store.ReadTableAsync(singleColSchema);
        Assert.That(singleTable.Rows, Has.Count.EqualTo(2));
        Assert.That(singleTable.Rows[0].RowNumber, Is.EqualTo(2));
        Assert.That(singleTable.Rows[0][0].RawText, Is.EqualTo("A"));
        Assert.That(singleTable.Rows[1].RowNumber, Is.EqualTo(4));
        Assert.That(singleTable.Rows[1][0].RawText, Is.EqualTo("B"));
    }
}
