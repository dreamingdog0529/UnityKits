using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.MasterSerializer.GoogleSheets.Tests.Tables;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

public class GoogleSheetsTableStoreTests
{
    static readonly string[] _expectedSampleHeaders = { "Id", "Name", "Type", "Cost" };
    static readonly string[] _gameNamespaces = { "Game" };

    [Test]
    public async Task SyncTemplateAsync_CreateSkipAppendRebuild_ReturnsTypedResults()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1");
        using var store = new GoogleSheetsTableStore(fake, "ss1");

        var created = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.CreateOnly);
        Assert.That(created.Action, Is.EqualTo(TemplateSyncAction.Created));
        Assert.That(created.AddedColumnCount, Is.EqualTo(4));
        Assert.That(created.Location, Does.Contain("spreadsheets/d/ss1"));

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.CreateOnly)
        );

        var skipped = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.SkipIfExists);
        Assert.That(skipped.Action, Is.EqualTo(TemplateSyncAction.Skipped));

        var upToDate = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.AppendMissing);
        Assert.That(upToDate.Action, Is.EqualTo(TemplateSyncAction.UpToDate));
    }

    [Test]
    public async Task SyncTemplateAsync_AppendMissing_AppendsTrailingColumns()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", SampleMasterTable.TableName);
        fake.SeedSheetValues(
            "ss1",
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name" },
                new List<object> { "1", "Slime" },
            }
        );

        using var store = new GoogleSheetsTableStore(fake, "ss1");
        var result = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.AppendMissing);

        Assert.That(result.Action, Is.EqualTo(TemplateSyncAction.ColumnsAppended));
        Assert.That(result.AddedColumnCount, Is.EqualTo(2));

        var table = await store.ReadTableAsync(SampleMasterTable.Schema);
        Assert.That(table.Headers, Is.EqualTo(_expectedSampleHeaders));
    }

    [Test]
    public async Task SyncTemplateAsync_Rebuild_RemapsColumnsAndPreservesRows()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", SampleMasterTable.TableName);
        fake.SeedSheetValues(
            "ss1",
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Name", "Id", "OldCol", "Cost", "Type" },
                new List<object> { "Slime", "1", "ignored", "10", "Unit" },
            }
        );

        using var store = new GoogleSheetsTableStore(fake, "ss1");
        var result = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.Rebuild);

        Assert.That(result.Action, Is.EqualTo(TemplateSyncAction.Rebuilt));
        var table = await store.ReadTableAsync(SampleMasterTable.Schema);
        Assert.That(table.Headers, Is.EqualTo(_expectedSampleHeaders));
        Assert.That(table.Rows.Count, Is.EqualTo(1));
        Assert.That(table.Rows[0][0].RawText, Is.EqualTo("1"));
        Assert.That(table.Rows[0][1].RawText, Is.EqualTo("Slime"));
        Assert.That(table.Rows[0][2].RawText, Is.EqualTo("Unit"));
        Assert.That(table.Rows[0][3].RawText, Is.EqualTo("10"));
    }

    [Test]
    public async Task ReadTableAsync_ConvertsOADateSerialNumbersForDateTimeColumns()
    {
        var expectedDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", EventMasterTable.TableName);
        fake.SeedSheetValues(
            "ss1",
            EventMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "StartAt" },
                new List<object> { 1, expectedDate.ToOADate() },
            }
        );

        using var store = new GoogleSheetsTableStore(fake, "ss1");
        var table = await store.ReadTableAsync(EventMasterTable.Schema);

        Assert.That(table.Rows.Count, Is.EqualTo(1));
        var parsed = DateTime.Parse(
            table.Rows[0][1].RawText,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind
        );
        Assert.That(parsed.Year, Is.EqualTo(2026));
        Assert.That(parsed.Month, Is.EqualTo(5));
        Assert.That(parsed.Day, Is.EqualTo(1));
    }

    [Test]
    public async Task Workspace_EnsureNamespaceOpenStoreAndMigrateVersion_WorksAndDisposes()
    {
        var drive = new FakeDriveService();
        var sheets = new FakeSheetsService();
        var v1 = drive.SeedFolder("root", "v1.0.0");
        var ns1 = drive.SeedFolder(v1, "Game");
        drive.SeedFile(ns1, "Game");

        var workspace = new GoogleSheetsWorkspace(
            new GoogleWorkspaceOptions("root", "2.0.0"),
            drive,
            sheets,
            ownsServices: true
        );

        var migrated = await workspace.MigrateVersionAsync("1.0.0", _gameNamespaces);
        Assert.That(migrated.Count, Is.EqualTo(1));
        Assert.That(migrated[0].Namespace, Is.EqualTo("Game"));
        Assert.That(migrated[0].SpreadsheetUrl, Does.Contain(migrated[0].SpreadsheetId));
        Assert.That(drive.CopyFileCallCount, Is.EqualTo(1));

        var ensured = await workspace.EnsureNamespaceAsync("Audio");
        Assert.That(ensured.Namespace, Is.EqualTo("Audio"));

        using var store = workspace.OpenStore(ensured.SpreadsheetId);
        Assert.That(store.SpreadsheetId, Is.EqualTo(ensured.SpreadsheetId));

        workspace.Dispose();
        Assert.That(drive.Disposed, Is.True);
        Assert.That(sheets.Disposed, Is.True);
        Assert.Throws<ObjectDisposedException>(() => workspace.OpenStore(ensured.SpreadsheetId));
    }
}
