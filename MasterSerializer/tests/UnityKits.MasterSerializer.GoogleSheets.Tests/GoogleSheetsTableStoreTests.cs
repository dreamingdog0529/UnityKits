using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.MasterSerializer.GoogleSheets.Tests.Tables;
using UnityKits.MasterSerializer.Schema;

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

    [Test]
    public async Task ReadTableAsync_PreservesExtraColumnsWithoutClampingAndHandlesOutOfRangeOADateAndEmptySheets()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", EventMasterTable.TableName);
        fake.SeedSheetValues(
            "ss1",
            EventMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "StartAt", "ExtraCol" },
                new List<object> { 1, 99999999d, "extra-val" },
            }
        );

        using var store = new GoogleSheetsTableStore(fake, "ss1");
        var table = await store.ReadTableAsync(EventMasterTable.Schema);

        var diff = SchemaHeaderDiff.Compare(table, EventMasterTable.Schema);
        Assert.That(diff.Kind, Is.EqualTo(HeaderDiffKind.ExtraColumns));
        Assert.That(table.Headers, Has.Count.EqualTo(3));
        Assert.That(table.Rows[0][1].RawText, Is.EqualTo("99999999"));
        Assert.That(table.Rows[0][2].RawText, Is.EqualTo("extra-val"));

        // Empty sheet
        fake.SeedSpreadsheet("ss2", EventMasterTable.TableName);
        using var emptyStore = new GoogleSheetsTableStore(fake, "ss2");
        var emptyTable = await emptyStore.ReadTableAsync(EventMasterTable.Schema);
        Assert.That(emptyTable.Headers, Is.Empty);
        Assert.That(emptyTable.Rows, Is.Empty);

        // Header-only sheet
        fake.SeedSheetValues(
            "ss2",
            EventMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "StartAt" },
            }
        );
        var headerOnly = await emptyStore.ReadTableAsync(EventMasterTable.Schema);
        Assert.That(headerOnly.Headers, Has.Count.EqualTo(2));
        Assert.That(headerOnly.Rows, Is.Empty);
    }

    [Test]
    public async Task SyncTemplateAsync_WithRelatedSchemas_GeneratesReferenceValidationAndConditionalFormatting()
    {
        var parentSchema = new MasterSchema(
            "ParentMaster",
            "Id",
            new[] { new MasterColumn("Id", MasterValueType.Int32, isPrimaryKey: true) }
        );
        var childSchema = new MasterSchema(
            "ChildMaster",
            "Id",
            new[]
            {
                new MasterColumn("Id", MasterValueType.Int32, isPrimaryKey: true),
                new MasterColumn(
                    "ParentId",
                    MasterValueType.Int32,
                    constraints: new MasterFieldConstraints(ReferenceTable: "ParentMaster")
                ),
            }
        );

        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1");
        var relatedMap = GoogleSheetsTableStore.BuildRelatedSchemasMap(new[] { parentSchema, childSchema });
        using var store = new GoogleSheetsTableStore(fake, "ss1", relatedSchemas: relatedMap);

        var result = await store.SyncTemplateAsync(childSchema, TemplateSyncMode.CreateOnly);
        Assert.That(result.Action, Is.EqualTo(TemplateSyncAction.Created));

        var allRequests = fake.RecordedBatchUpdates.SelectMany(b => b.Requests).ToList();
        var oneOfRange = allRequests
            .Where(r => r.SetDataValidation != null)
            .Select(r => r.SetDataValidation.Rule.Condition)
            .FirstOrDefault(c => c.Type == "ONE_OF_RANGE");
        Assert.That(oneOfRange, Is.Not.Null);
        Assert.That(oneOfRange!.Values[0].UserEnteredValue, Does.Contain("='ParentMaster'!A2:A101"));

        var refFormat = allRequests
            .Where(r => r.AddConditionalFormatRule != null)
            .Select(r => r.AddConditionalFormatRule.Rule.BooleanRule.Condition.Values[0].UserEnteredValue)
            .FirstOrDefault(f => f.Contains("COUNTIF('ParentMaster'!", StringComparison.Ordinal));
        Assert.That(refFormat, Is.Not.Null);
    }

    [Test]
    public async Task SyncTemplateAsync_TwoPhaseRebuildOnSingleSheet_CreatesTempBeforeDeletingOld()
    {
        var fake = new FakeSheetsService();
        fake.SeedSpreadsheet("ss1", SampleMasterTable.TableName);
        fake.SeedSheetValues(
            "ss1",
            SampleMasterTable.TableName,
            new List<IList<object>>
            {
                new List<object> { "Id", "Name", "Type", "Cost" },
                new List<object> { "7", "Goblin", "Unit", "5" },
            }
        );

        using var store = new GoogleSheetsTableStore(fake, "ss1");
        var result = await store.SyncTemplateAsync(SampleMasterTable.Schema, TemplateSyncMode.Rebuild);

        Assert.That(result.Action, Is.EqualTo(TemplateSyncAction.Rebuilt));
        var flatRequests = fake.RecordedBatchUpdates.SelectMany(b => b.Requests).ToList();
        var addIndex = flatRequests.FindIndex(r => r.AddSheet != null);
        var deleteIndex = flatRequests.FindIndex(r => r.DeleteSheet != null);
        var renameIndex = flatRequests.FindIndex(r =>
            r.UpdateSheetProperties?.Properties?.Title == SampleMasterTable.TableName
        );
        Assert.That(addIndex, Is.GreaterThanOrEqualTo(0));
        Assert.That(deleteIndex, Is.GreaterThan(addIndex));
        Assert.That(renameIndex, Is.GreaterThan(deleteIndex));

        var table = await store.ReadTableAsync(SampleMasterTable.Schema);
        Assert.That(table.Rows, Has.Count.EqualTo(1));
        Assert.That(table.Rows[0][0].RawText, Is.EqualTo("7"));
        Assert.That(table.Rows[0][1].RawText, Is.EqualTo("Goblin"));
    }
}
