using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal sealed record DriveFileInfo(
    string? OwnerEmail,
    IReadOnlyList<string> ParentIds,
    string? SharedDriveId,
    bool IsTrashed
);

internal interface IDriveService : IDisposable
{
    Task<string?> FindChildFolderAsync(string parentFolderId, string name, CancellationToken cancellationToken);

    Task<string> CreateFolderAsync(string parentFolderId, string name, CancellationToken cancellationToken);

    Task<string?> FindChildFileAsync(string parentFolderId, string name, CancellationToken cancellationToken);

    Task<string> CreateSpreadsheetAsync(string parentFolderId, string name, CancellationToken cancellationToken);

    Task<bool> FileExistsAsync(string fileId, CancellationToken cancellationToken);

    Task<bool> IsInFolderAsync(string fileId, string folderId, CancellationToken cancellationToken);

    Task<DriveFileInfo> GetFileInfoAsync(string fileId, CancellationToken cancellationToken);

    Task MoveFileAsync(string fileId, string destinationFolderId, CancellationToken cancellationToken);

    Task<string> CopyFileAsync(
        string fileId,
        string destinationFolderId,
        string newName,
        CancellationToken cancellationToken
    );
}
