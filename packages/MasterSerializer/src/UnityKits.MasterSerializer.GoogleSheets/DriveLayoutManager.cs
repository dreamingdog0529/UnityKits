using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal sealed class DriveLayoutManager
{
    readonly IDriveService _driveService;

    public DriveLayoutManager(IDriveService driveService)
    {
        _driveService = driveService ?? throw new ArgumentNullException(nameof(driveService));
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
        var versionFolderId = await EnsureFolderAsync(rootFolderId, VersionFolderName(version), cancellationToken)
            .ConfigureAwait(false);
        var namespaceFolderId = await EnsureFolderAsync(versionFolderId, namespaceName, cancellationToken)
            .ConfigureAwait(false);

        if (!await _driveService.FileExistsAsync(existingSpreadsheetId, cancellationToken).ConfigureAwait(false))
        {
            var recreatedSpreadsheetId = await _driveService
                .CreateSpreadsheetAsync(namespaceFolderId, namespaceName, cancellationToken)
                .ConfigureAwait(false);
            return (recreatedSpreadsheetId, true, true);
        }

        if (
            await _driveService
                .IsInFolderAsync(existingSpreadsheetId, namespaceFolderId, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            return (existingSpreadsheetId, false, false);
        }

        var info = await _driveService.GetFileInfoAsync(existingSpreadsheetId, cancellationToken).ConfigureAwait(false);
        if (info.IsTrashed)
        {
            // Untrashing can return Forbidden even for editors; create a replacement spreadsheet instead.
            var newSpreadsheetId = await _driveService
                .CreateSpreadsheetAsync(namespaceFolderId, namespaceName, cancellationToken)
                .ConfigureAwait(false);
            return (newSpreadsheetId, true, false);
        }

        await _driveService
            .MoveFileAsync(existingSpreadsheetId, namespaceFolderId, cancellationToken)
            .ConfigureAwait(false);

        if (
            await _driveService
                .IsInFolderAsync(existingSpreadsheetId, namespaceFolderId, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            return (existingSpreadsheetId, false, false);
        }

        var copiedFileId = await _driveService
            .CopyFileAsync(existingSpreadsheetId, namespaceFolderId, namespaceName, cancellationToken)
            .ConfigureAwait(false);

        if (
            !await _driveService
                .IsInFolderAsync(copiedFileId, namespaceFolderId, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            throw new InvalidOperationException(
                $"Could not place spreadsheet (ID: {existingSpreadsheetId}) into folder '{namespaceName}' via either move or copy."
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
        var versionFolderId = await EnsureFolderAsync(rootFolderId, VersionFolderName(version), cancellationToken)
            .ConfigureAwait(false);
        var namespaceFolderId = await EnsureFolderAsync(versionFolderId, namespaceName, cancellationToken)
            .ConfigureAwait(false);

        var existingFileId = await _driveService
            .FindChildFileAsync(namespaceFolderId, namespaceName, cancellationToken)
            .ConfigureAwait(false);
        if (existingFileId != null)
        {
            return (existingFileId, false);
        }

        var previousFileId =
            previousVersion == null
                ? null
                : await FindNamespaceSpreadsheetAsync(rootFolderId, previousVersion, namespaceName, cancellationToken)
                    .ConfigureAwait(false);

        if (previousFileId != null)
        {
            var copiedFileId = await _driveService
                .CopyFileAsync(previousFileId, namespaceFolderId, namespaceName, cancellationToken)
                .ConfigureAwait(false);
            return (copiedFileId, false);
        }

        var newFileId = await _driveService
            .CreateSpreadsheetAsync(namespaceFolderId, namespaceName, cancellationToken)
            .ConfigureAwait(false);
        return (newFileId, true);
    }

    async Task<string?> FindNamespaceSpreadsheetAsync(
        string rootFolderId,
        string version,
        string namespaceName,
        CancellationToken cancellationToken
    )
    {
        var versionFolderId = await _driveService
            .FindChildFolderAsync(rootFolderId, VersionFolderName(version), cancellationToken)
            .ConfigureAwait(false);
        if (versionFolderId == null)
        {
            return null;
        }

        var namespaceFolderId = await _driveService
            .FindChildFolderAsync(versionFolderId, namespaceName, cancellationToken)
            .ConfigureAwait(false);
        if (namespaceFolderId == null)
        {
            return null;
        }

        return await _driveService
            .FindChildFileAsync(namespaceFolderId, namespaceName, cancellationToken)
            .ConfigureAwait(false);
    }

    async Task<string> EnsureFolderAsync(string parentFolderId, string name, CancellationToken cancellationToken)
    {
        var existingId = await _driveService
            .FindChildFolderAsync(parentFolderId, name, cancellationToken)
            .ConfigureAwait(false);
        if (existingId != null)
        {
            return existingId;
        }

        return await _driveService.CreateFolderAsync(parentFolderId, name, cancellationToken).ConfigureAwait(false);
    }

    static string VersionFolderName(string version) =>
        version.StartsWith("v", StringComparison.Ordinal) ? version : "v" + version;
}
