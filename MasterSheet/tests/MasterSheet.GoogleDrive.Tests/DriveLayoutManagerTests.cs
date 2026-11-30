using System;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.GoogleDrive;
using NUnit.Framework;

namespace MasterSheet.GoogleDrive.Tests;

public class DriveLayoutManagerTests
{
    const string Root = "root";

    [Test]
    public async Task EnsureNamespaceSpreadsheetAsync_NoExistingSegments_CreatesVersionAndNamespaceFoldersAndSpreadsheet()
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

        Assert.That(
            drive.CreateFolderCallCount,
            Is.EqualTo(2),
            "Should create both the v1.0.0 folder and the Card folder."
        );
        Assert.That(drive.CreateSpreadsheetCallCount, Is.EqualTo(1));
        Assert.That(drive.CopyFileCallCount, Is.EqualTo(0));
        Assert.That(wasNewlyCreated, Is.True, "Should create an empty spreadsheet.");

        var versionFolderId = await drive.FindChildFolderAsync(
            Root,
            "v1.0.0",
            CancellationToken.None
        );
        Assert.That(versionFolderId, Is.Not.Null);
        var namespaceFolderId = await drive.FindChildFolderAsync(
            versionFolderId!,
            "Card",
            CancellationToken.None
        );
        Assert.That(namespaceFolderId, Is.Not.Null);
        Assert.That(drive.ParentIdOf(fileId), Is.EqualTo(namespaceFolderId));
    }

    [Test]
    public async Task EnsureNamespaceSpreadsheetAsync_VersionFolderAlreadyExists_ReusesItInsteadOfCreatingDuplicate()
    {
        var drive = new FakeDriveService();
        var existingVersionFolderId = drive.SeedFolder(Root, "v1.0.0");
        var manager = new DriveLayoutManager(drive);

        var (fileId, wasNewlyCreated) = await manager.EnsureNamespaceSpreadsheetAsync(
            Root,
            "1.0.0",
            previousVersion: null,
            "Enemy",
            CancellationToken.None
        );

        Assert.That(
            drive.CreateFolderCallCount,
            Is.EqualTo(1),
            "Should reuse the existing v1.0.0 folder and only create the Enemy folder."
        );
        Assert.That(wasNewlyCreated, Is.True, "Should create an empty spreadsheet.");
        var namespaceFolderId = await drive.FindChildFolderAsync(
            existingVersionFolderId,
            "Enemy",
            CancellationToken.None
        );
        Assert.That(namespaceFolderId, Is.Not.Null);
        Assert.That(drive.ParentIdOf(fileId), Is.EqualTo(namespaceFolderId));
    }

    [Test]
    public async Task EnsureNamespaceSpreadsheetAsync_PreviousVersionHasSpreadsheet_CopiesItIntoNewVersionFolder()
    {
        var drive = new FakeDriveService();
        var previousVersionFolderId = drive.SeedFolder(Root, "v1.0.0");
        var previousNamespaceFolderId = drive.SeedFolder(previousVersionFolderId, "Card");
        var previousFileId = drive.SeedFile(previousNamespaceFolderId, "Card");
        var manager = new DriveLayoutManager(drive);

        var (fileId, wasNewlyCreated) = await manager.EnsureNamespaceSpreadsheetAsync(
            Root,
            "1.1.0",
            previousVersion: "1.0.0",
            "Card",
            CancellationToken.None
        );

        Assert.That(drive.CopyFileCallCount, Is.EqualTo(1));
        Assert.That(
            drive.CreateSpreadsheetCallCount,
            Is.EqualTo(0),
            "Should not create an empty spreadsheet when a copy source was found."
        );
        Assert.That(
            fileId,
            Is.Not.EqualTo(previousFileId),
            "Should get a new ID distinct from the previous version's file since this is a copy."
        );
        Assert.That(
            wasNewlyCreated,
            Is.False,
            "Should be a copy of an existing spreadsheet, not a fresh empty one."
        );

        var newVersionFolderId = await drive.FindChildFolderAsync(
            Root,
            "v1.1.0",
            CancellationToken.None
        );
        var newNamespaceFolderId = await drive.FindChildFolderAsync(
            newVersionFolderId!,
            "Card",
            CancellationToken.None
        );
        Assert.That(drive.ParentIdOf(fileId), Is.EqualTo(newNamespaceFolderId));
    }

    [Test]
    public async Task EnsureNamespaceSpreadsheetAsync_NoPreviousVersion_FallsBackToCreatingNewSpreadsheet()
    {
        var drive = new FakeDriveService();
        var manager = new DriveLayoutManager(drive);

        var (fileId, wasNewlyCreated) = await manager.EnsureNamespaceSpreadsheetAsync(
            Root,
            "1.0.0",
            previousVersion: "0.9.0",
            "Card",
            CancellationToken.None
        );

        Assert.That(
            drive.CopyFileCallCount,
            Is.EqualTo(0),
            "Should not copy since the specified previous version's folder doesn't exist."
        );
        Assert.That(drive.CreateSpreadsheetCallCount, Is.EqualTo(1));
        Assert.That(fileId, Is.Not.Null);
        Assert.That(
            wasNewlyCreated,
            Is.True,
            "Should create an empty spreadsheet since there was no copy source."
        );
    }

    [Test]
    public async Task EnsureNamespaceSpreadsheetAsync_AlreadyPlacedInTargetVersion_IsIdempotentAndDoesNotRecreateOrCopy()
    {
        var drive = new FakeDriveService();
        var manager = new DriveLayoutManager(drive);
        var (firstFileId, firstWasNewlyCreated) = await manager.EnsureNamespaceSpreadsheetAsync(
            Root,
            "1.0.0",
            previousVersion: null,
            "Card",
            CancellationToken.None
        );

        var (secondFileId, secondWasNewlyCreated) = await manager.EnsureNamespaceSpreadsheetAsync(
            Root,
            "1.0.0",
            previousVersion: null,
            "Card",
            CancellationToken.None
        );

        Assert.That(secondFileId, Is.EqualTo(firstFileId));
        Assert.That(
            drive.CreateFolderCallCount,
            Is.EqualTo(2),
            "Should not create duplicate folders on the second call."
        );
        Assert.That(
            drive.CreateSpreadsheetCallCount,
            Is.EqualTo(1),
            "Should not create a duplicate spreadsheet on the second call."
        );
        Assert.That(drive.CopyFileCallCount, Is.EqualTo(0));
        Assert.That(firstWasNewlyCreated, Is.True, "The first call should be a fresh creation.");
        Assert.That(
            secondWasNewlyCreated,
            Is.False,
            "The second call should reuse the existing one, not create a new one."
        );
    }

    [Test]
    public async Task MigrateExistingSpreadsheetAsync_NotYetPlaced_MovesExistingSpreadsheetIntoTargetFolder()
    {
        var drive = new FakeDriveService();
        var legacySpreadsheetId = drive.SeedFile("some-legacy-folder", "CardMaster(legacy)");
        var manager = new DriveLayoutManager(drive);

        var (fileId, wasNewlyCreated, wasRecreatedBecauseSourceMissing) =
            await manager.MigrateExistingSpreadsheetAsync(
                Root,
                "1.0.0",
                "Card",
                legacySpreadsheetId,
                CancellationToken.None
            );

        Assert.That(
            fileId,
            Is.EqualTo(legacySpreadsheetId),
            "Should keep the original file ID since this is a move."
        );
        Assert.That(drive.MoveFileCallCount, Is.EqualTo(1));
        Assert.That(drive.CreateSpreadsheetCallCount, Is.EqualTo(0));
        Assert.That(drive.CopyFileCallCount, Is.EqualTo(0));
        Assert.That(
            wasNewlyCreated,
            Is.False,
            "Should be a move of an existing file, not a fresh creation."
        );
        Assert.That(wasRecreatedBecauseSourceMissing, Is.False);

        var versionFolderId = await drive.FindChildFolderAsync(
            Root,
            "v1.0.0",
            CancellationToken.None
        );
        var namespaceFolderId = await drive.FindChildFolderAsync(
            versionFolderId!,
            "Card",
            CancellationToken.None
        );
        Assert.That(drive.ParentIdOf(legacySpreadsheetId), Is.EqualTo(namespaceFolderId));
    }

    [Test]
    public async Task MigrateExistingSpreadsheetAsync_AlreadyPlaced_IsIdempotentAndDoesNotMoveAgain()
    {
        var drive = new FakeDriveService();
        var legacySpreadsheetId = drive.SeedFile("some-legacy-folder", "CardMaster(legacy)");
        var manager = new DriveLayoutManager(drive);
        var (firstResult, _, _) = await manager.MigrateExistingSpreadsheetAsync(
            Root,
            "1.0.0",
            "Card",
            legacySpreadsheetId,
            CancellationToken.None
        );

        var (secondResult, _, _) = await manager.MigrateExistingSpreadsheetAsync(
            Root,
            "1.0.0",
            "Card",
            legacySpreadsheetId,
            CancellationToken.None
        );

        Assert.That(secondResult, Is.EqualTo(firstResult));
        Assert.That(
            drive.MoveFileCallCount,
            Is.EqualTo(1),
            "Should not move again on the second call."
        );
    }

    [Test]
    public async Task MigrateExistingSpreadsheetAsync_MoveDoesNotActuallyTakeEffect_FallsBackToCopyingIntoTargetFolder()
    {
        var drive = new FakeDriveService { SimulateSilentMoveFailure = true };
        var legacySpreadsheetId = drive.SeedFile("some-legacy-folder", "CardMaster(legacy)");
        var manager = new DriveLayoutManager(drive);

        var (resultFileId, wasNewlyCreated, wasRecreatedBecauseSourceMissing) =
            await manager.MigrateExistingSpreadsheetAsync(
                Root,
                "1.0.0",
                "Card",
                legacySpreadsheetId,
                CancellationToken.None
            );

        Assert.That(drive.MoveFileCallCount, Is.EqualTo(1));
        Assert.That(drive.CopyFileCallCount, Is.EqualTo(1));
        Assert.That(
            resultFileId,
            Is.Not.EqualTo(legacySpreadsheetId),
            "Should return the new ID of the copy when the move didn't take effect."
        );
        Assert.That(
            wasNewlyCreated,
            Is.False,
            "Should be a copy of an existing file, not a fresh empty one."
        );
        Assert.That(wasRecreatedBecauseSourceMissing, Is.False);

        var versionFolderId = await drive.FindChildFolderAsync(
            Root,
            "v1.0.0",
            CancellationToken.None
        );
        var namespaceFolderId = await drive.FindChildFolderAsync(
            versionFolderId!,
            "Card",
            CancellationToken.None
        );
        Assert.That(drive.ParentIdOf(resultFileId), Is.EqualTo(namespaceFolderId));
        Assert.That(
            drive.ParentIdOf(legacySpreadsheetId),
            Is.EqualTo("some-legacy-folder"),
            "The original personally-owned file should stay where it was."
        );
    }

    [Test]
    public void MigrateExistingSpreadsheetAsync_MoveAndCopyBothDoNotTakeEffect_Throws()
    {
        var drive = new FakeDriveService
        {
            SimulateSilentMoveFailure = true,
            SimulateSilentCopyFailure = true,
        };
        var legacySpreadsheetId = drive.SeedFile("some-legacy-folder", "CardMaster(legacy)");
        var manager = new DriveLayoutManager(drive);

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            manager.MigrateExistingSpreadsheetAsync(
                Root,
                "1.0.0",
                "Card",
                legacySpreadsheetId,
                CancellationToken.None
            )
        );
    }

    [Test]
    public async Task MigrateExistingSpreadsheetAsync_FileTrashedInTargetFolder_CreatesNewSpreadsheetInsteadOfRestoring()
    {
        var drive = new FakeDriveService();
        var versionFolderId = drive.SeedFolder(Root, "v1.0.0");
        var namespaceFolderId = drive.SeedFolder(versionFolderId, "Card");
        var trashedFileId = drive.SeedTrashedFile(namespaceFolderId, "Card");
        var manager = new DriveLayoutManager(drive);

        var (resultFileId, wasNewlyCreated, wasRecreatedBecauseSourceMissing) =
            await manager.MigrateExistingSpreadsheetAsync(
                Root,
                "1.0.0",
                "Card",
                trashedFileId,
                CancellationToken.None
            );

        Assert.That(
            drive.MoveFileCallCount,
            Is.EqualTo(0),
            "Should not attempt to restore since the authenticated user may lack untrash permission."
        );
        Assert.That(drive.CreateSpreadsheetCallCount, Is.EqualTo(1));
        Assert.That(
            resultFileId,
            Is.Not.EqualTo(trashedFileId),
            "Should return a new ID distinct from the trashed original."
        );
        Assert.That(
            wasNewlyCreated,
            Is.True,
            "Should create an empty spreadsheet since the trashed file can't be restored."
        );
        Assert.That(
            wasRecreatedBecauseSourceMissing,
            Is.False,
            "The file is trashed, not fully deleted."
        );
        Assert.That(drive.ParentIdOf(resultFileId), Is.EqualTo(namespaceFolderId));

        var trashedInfo = await drive.GetFileInfoAsync(trashedFileId, CancellationToken.None);
        Assert.That(
            trashedInfo.IsTrashed,
            Is.True,
            "The original trashed file should be left as-is (no restore attempt)."
        );
    }

    [Test]
    public async Task MigrateExistingSpreadsheetAsync_SourceFileNotFound_RecreatesSpreadsheetAndReportsSourceMissing()
    {
        var drive = new FakeDriveService();
        const string missingSpreadsheetId = "does-not-exist";
        var manager = new DriveLayoutManager(drive);

        var (resultFileId, wasNewlyCreated, wasRecreatedBecauseSourceMissing) =
            await manager.MigrateExistingSpreadsheetAsync(
                Root,
                "1.0.0",
                "Card",
                missingSpreadsheetId,
                CancellationToken.None
            );

        Assert.That(
            drive.MoveFileCallCount,
            Is.EqualTo(0),
            "Should not attempt to move a file that doesn't exist."
        );
        Assert.That(
            drive.CopyFileCallCount,
            Is.EqualTo(0),
            "Should not attempt to copy a file that doesn't exist."
        );
        Assert.That(drive.CreateSpreadsheetCallCount, Is.EqualTo(1));
        Assert.That(resultFileId, Is.Not.EqualTo(missingSpreadsheetId));
        Assert.That(wasNewlyCreated, Is.True);
        Assert.That(
            wasRecreatedBecauseSourceMissing,
            Is.True,
            "The flag should indicate this was a recreation due to a fully missing file."
        );

        var versionFolderId = await drive.FindChildFolderAsync(
            Root,
            "v1.0.0",
            CancellationToken.None
        );
        var namespaceFolderId = await drive.FindChildFolderAsync(
            versionFolderId!,
            "Card",
            CancellationToken.None
        );
        Assert.That(drive.ParentIdOf(resultFileId), Is.EqualTo(namespaceFolderId));
    }

    [Test]
    public async Task EnsureNamespaceSpreadsheetAsync_UnrelatedSiblingFoldersAndFiles_AreLeftUntouched()
    {
        var drive = new FakeDriveService();
        var unrelatedVersionFolderId = drive.SeedFolder(Root, "v9.9.9");
        var unrelatedNamespaceFolderId = drive.SeedFolder(unrelatedVersionFolderId, "Enemy");
        var unrelatedFileId = drive.SeedFile(unrelatedNamespaceFolderId, "Enemy");
        var manager = new DriveLayoutManager(drive);

        await manager.EnsureNamespaceSpreadsheetAsync(
            Root,
            "1.0.0",
            previousVersion: null,
            "Card",
            CancellationToken.None
        );

        Assert.That(
            drive.MoveFileCallCount,
            Is.EqualTo(0),
            "Ensure operations should never call MoveFile."
        );
        Assert.That(
            await drive.FindChildFolderAsync(Root, "v9.9.9", CancellationToken.None),
            Is.EqualTo(unrelatedVersionFolderId)
        );
        Assert.That(
            await drive.FindChildFolderAsync(
                unrelatedVersionFolderId,
                "Enemy",
                CancellationToken.None
            ),
            Is.EqualTo(unrelatedNamespaceFolderId)
        );
        Assert.That(
            drive.ParentIdOf(unrelatedFileId),
            Is.EqualTo(unrelatedNamespaceFolderId),
            "An unrelated existing file's parent folder should not change."
        );
    }
}
