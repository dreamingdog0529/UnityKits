using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

public class DriveLayoutManagerTests
{
    const string Root = "root";

    [Test]
    public async Task EnsureNamespaceSpreadsheetAsync_NoExistingSegments_CreatesFoldersAndSpreadsheet()
    {
        var drive = new FakeDriveService();
        var manager = new DriveLayoutManager(drive);

        var (fileId, wasNewlyCreated) = await manager.EnsureNamespaceSpreadsheetAsync(
            Root,
            "1.0.0",
            previousVersion: null,
            "Card",
            CancellationToken.None
        );

        Assert.That(drive.CreateFolderCallCount, Is.EqualTo(2));
        Assert.That(drive.CreateSpreadsheetCallCount, Is.EqualTo(1));
        Assert.That(wasNewlyCreated, Is.True);

        var versionFolderId = await drive.FindChildFolderAsync(Root, "v1.0.0", CancellationToken.None);
        var namespaceFolderId = await drive.FindChildFolderAsync(versionFolderId!, "Card", CancellationToken.None);
        Assert.That(drive.ParentIdOf(fileId), Is.EqualTo(namespaceFolderId));
    }

    [Test]
    public async Task EnsureNamespaceSpreadsheetAsync_PreviousVersionExists_CopiesIntoNewVersion()
    {
        var drive = new FakeDriveService();
        var v1 = drive.SeedFolder(Root, "v1.0.0");
        var ns1 = drive.SeedFolder(v1, "Card");
        drive.SeedFile(ns1, "Card");
        var manager = new DriveLayoutManager(drive);

        var (fileId, wasNewlyCreated) = await manager.EnsureNamespaceSpreadsheetAsync(
            Root,
            "1.1.0",
            previousVersion: "1.0.0",
            "Card",
            CancellationToken.None
        );

        Assert.That(drive.CopyFileCallCount, Is.EqualTo(1));
        Assert.That(wasNewlyCreated, Is.False);
        Assert.That(fileId, Is.Not.Empty);
    }

    [Test]
    public async Task MigrateExistingSpreadsheetAsync_TrashedSource_CreatesReplacement()
    {
        var drive = new FakeDriveService();
        var oldFolder = drive.SeedFolder(Root, "legacy");
        var trashedId = drive.SeedTrashedFile(oldFolder, "Card");
        var manager = new DriveLayoutManager(drive);

        var (fileId, wasNewlyCreated, wasRecreated) = await manager.MigrateExistingSpreadsheetAsync(
            Root,
            "1.0.0",
            "Card",
            trashedId,
            CancellationToken.None
        );

        Assert.That(fileId, Is.Not.EqualTo(trashedId));
        Assert.That(wasNewlyCreated, Is.True);
        Assert.That(wasRecreated, Is.False);
    }

    [Test]
    public void MigrateExistingSpreadsheetAsync_MoveAndCopyBothFail_Throws()
    {
        var drive = new FakeDriveService { SimulateSilentMoveFailure = true, SimulateSilentCopyFailure = true };
        var oldFolder = drive.SeedFolder(Root, "legacy");
        var existingId = drive.SeedFile(oldFolder, "Card");
        var manager = new DriveLayoutManager(drive);

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            manager.MigrateExistingSpreadsheetAsync(Root, "1.0.0", "Card", existingId, CancellationToken.None)
        );
    }
}
