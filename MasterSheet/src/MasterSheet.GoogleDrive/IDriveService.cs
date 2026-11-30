using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MasterSheet.GoogleDrive;

public sealed record DriveFileInfo(
    string? OwnerEmail,
    IReadOnlyList<string> ParentIds,
    string? SharedDriveId,
    bool IsTrashed
);

public interface IDriveService
{
    Task<string?> FindChildFolderAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    );

    Task<string> CreateFolderAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    );

    Task<string?> FindChildFileAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    );

    Task<string> CreateSpreadsheetAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    );

    Task<bool> FileExistsAsync(string fileId, CancellationToken cancellationToken);

    Task<bool> IsInFolderAsync(string fileId, string folderId, CancellationToken cancellationToken);

    // 調べもの用です。ファイルがゴミ箱に入っている間も親の情報は変わらないので、呼び出し側はこれで
    // 「親は合っているのにフォルダに見えない」状態と、本当の移動とを見分けられます。
    Task<DriveFileInfo> GetFileInfoAsync(string fileId, CancellationToken cancellationToken);

    Task MoveFileAsync(
        string fileId,
        string destinationFolderId,
        CancellationToken cancellationToken
    );

    Task<string> CopyFileAsync(
        string fileId,
        string destinationFolderId,
        string newName,
        CancellationToken cancellationToken
    );
}
