using System;
using System.Threading;
using System.Threading.Tasks;

namespace MasterSheet.GoogleDrive;

public sealed class DriveLayoutManager
{
    readonly IDriveService driveService;

    public DriveLayoutManager(IDriveService driveService)
    {
        this.driveService = driveService ?? throw new ArgumentNullException(nameof(driveService));
    }

    public async Task<(
        string SpreadsheetId,
        bool WasNewlyCreated,
        bool WasRecreatedBecauseSourceMissing
    )> MigrateExistingSpreadsheetAsync(
        string rootFolderId,
        string version,
        string namespaceName,
        string existingSpreadsheetId,
        CancellationToken cancellationToken
    )
    {
        var versionFolderId = await EnsureFolderAsync(
            rootFolderId,
            VersionFolderName(version),
            cancellationToken
        );
        var namespaceFolderId = await EnsureFolderAsync(
            versionFolderId,
            namespaceName,
            cancellationToken
        );

        if (!await driveService.FileExistsAsync(existingSpreadsheetId, cancellationToken))
        {
            var recreatedSpreadsheetId = await driveService.CreateSpreadsheetAsync(
                namespaceFolderId,
                namespaceName,
                cancellationToken
            );
            return (recreatedSpreadsheetId, true, true);
        }

        if (
            await driveService.IsInFolderAsync(
                existingSpreadsheetId,
                namespaceFolderId,
                cancellationToken
            )
        )
        {
            return (existingSpreadsheetId, false, false);
        }

        var info = await driveService.GetFileInfoAsync(existingSpreadsheetId, cancellationToken);
        if (info.IsTrashed)
        {
            // ゴミ箱から戻そうとすると、編集権限がある人でも Forbidden が返ってくることがあるので
            // （実際に起きたことがあります）、元に戻すのではなく代わりを新しく作ります。
            var newSpreadsheetId = await driveService.CreateSpreadsheetAsync(
                namespaceFolderId,
                namespaceName,
                cancellationToken
            );
            return (newSpreadsheetId, true, false);
        }

        await driveService.MoveFileAsync(
            existingSpreadsheetId,
            namespaceFolderId,
            cancellationToken
        );

        if (
            await driveService.IsInFolderAsync(
                existingSpreadsheetId,
                namespaceFolderId,
                cancellationToken
            )
        )
        {
            return (existingSpreadsheetId, false, false);
        }

        var copiedFileId = await driveService.CopyFileAsync(
            existingSpreadsheetId,
            namespaceFolderId,
            namespaceName,
            cancellationToken
        );

        if (!await driveService.IsInFolderAsync(copiedFileId, namespaceFolderId, cancellationToken))
        {
            throw new InvalidOperationException(
                $"Could not place spreadsheet (ID: {existingSpreadsheetId}) into folder '{namespaceName}' "
                    + "via either move or copy. Check that the service account has at least "
                    + "'Content manager' access on the shared drive."
            );
        }

        return (copiedFileId, false, false);
    }

    public async Task<(string SpreadsheetId, bool WasNewlyCreated)> EnsureNamespaceSpreadsheetAsync(
        string rootFolderId,
        string version,
        string? previousVersion,
        string namespaceName,
        CancellationToken cancellationToken
    )
    {
        var versionFolderId = await EnsureFolderAsync(
            rootFolderId,
            VersionFolderName(version),
            cancellationToken
        );
        var namespaceFolderId = await EnsureFolderAsync(
            versionFolderId,
            namespaceName,
            cancellationToken
        );

        var existingFileId = await driveService.FindChildFileAsync(
            namespaceFolderId,
            namespaceName,
            cancellationToken
        );
        if (existingFileId != null)
        {
            return (existingFileId, false);
        }

        var previousFileId =
            previousVersion == null
                ? null
                : await FindNamespaceSpreadsheetAsync(
                    rootFolderId,
                    previousVersion,
                    namespaceName,
                    cancellationToken
                );

        if (previousFileId != null)
        {
            var copiedFileId = await driveService.CopyFileAsync(
                previousFileId,
                namespaceFolderId,
                namespaceName,
                cancellationToken
            );
            return (copiedFileId, false);
        }

        var newFileId = await driveService.CreateSpreadsheetAsync(
            namespaceFolderId,
            namespaceName,
            cancellationToken
        );
        return (newFileId, true);
    }

    async Task<string?> FindNamespaceSpreadsheetAsync(
        string rootFolderId,
        string version,
        string namespaceName,
        CancellationToken cancellationToken
    )
    {
        var versionFolderId = await driveService.FindChildFolderAsync(
            rootFolderId,
            VersionFolderName(version),
            cancellationToken
        );
        if (versionFolderId == null)
        {
            return null;
        }

        var namespaceFolderId = await driveService.FindChildFolderAsync(
            versionFolderId,
            namespaceName,
            cancellationToken
        );
        if (namespaceFolderId == null)
        {
            return null;
        }

        return await driveService.FindChildFileAsync(
            namespaceFolderId,
            namespaceName,
            cancellationToken
        );
    }

    async Task<string> EnsureFolderAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    )
    {
        var existing = await driveService.FindChildFolderAsync(
            parentFolderId,
            name,
            cancellationToken
        );
        if (existing != null)
        {
            return existing;
        }

        return await driveService.CreateFolderAsync(parentFolderId, name, cancellationToken);
    }

    public static string VersionFolderName(string version) => $"v{version}";
}
