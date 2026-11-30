using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Drive.v3;

namespace MasterSheet.GoogleDrive;

public sealed class GoogleDriveService : IDriveService
{
    readonly DriveService _driveService;

    internal GoogleDriveService(DriveService driveService)
    {
        this._driveService = driveService;
    }

    public static async Task<IDriveService> CreateAsync(
        GoogleAuthOptions options,
        CancellationToken cancellationToken
    ) =>
        new GoogleDriveService(
            await GoogleDriveAuth.CreateServiceAsync(options, cancellationToken)
        );

    public static IDriveService FromService(DriveService driveService) =>
        new GoogleDriveService(
            driveService ?? throw new System.ArgumentNullException(nameof(driveService))
        );

    public async Task<string?> FindChildFolderAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    ) => await FindChildAsync(parentFolderId, name, isFolder: true, cancellationToken);

    public async Task<string?> FindChildFileAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    ) => await FindChildAsync(parentFolderId, name, isFolder: false, cancellationToken);

    public async Task<string> CreateFolderAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    )
    {
        var fileMetadata = new Google.Apis.Drive.v3.Data.File
        {
            Name = name,
            MimeType = FolderMimeType,
            Parents = new List<string> { parentFolderId },
        };

        var request = _driveService.Files.Create(fileMetadata);
        request.Fields = "id";
        request.SupportsAllDrives = true;
        var created = await request.ExecuteAsync(cancellationToken);
        return created.Id;
    }

    public async Task<string> CreateSpreadsheetAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    )
    {
        var fileMetadata = new Google.Apis.Drive.v3.Data.File
        {
            Name = name,
            MimeType = SpreadsheetMimeType,
            Parents = new List<string> { parentFolderId },
        };

        var request = _driveService.Files.Create(fileMetadata);
        request.Fields = "id";
        request.SupportsAllDrives = true;
        var created = await request.ExecuteAsync(cancellationToken);
        return created.Id;
    }

    public async Task<bool> FileExistsAsync(string fileId, CancellationToken cancellationToken)
    {
        try
        {
            var getRequest = _driveService.Files.Get(fileId);
            getRequest.Fields = "id";
            getRequest.SupportsAllDrives = true;
            await getRequest.ExecuteAsync(cancellationToken);
            return true;
        }
        catch (Google.GoogleApiException ex)
            when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task<bool> IsInFolderAsync(
        string fileId,
        string folderId,
        CancellationToken cancellationToken
    )
    {
        var (parents, trashed) = await GetParentsAndTrashedAsync(fileId, cancellationToken);
        // ゴミ箱に入ったファイルは親フォルダの情報が残ったままですが、フォルダには表示されません。なのでここでは
        // 「置かれている」とは数えません。
        return !trashed && parents.Contains(folderId);
    }

    public async Task MoveFileAsync(
        string fileId,
        string destinationFolderId,
        CancellationToken cancellationToken
    )
    {
        var (parents, _) = await GetParentsAndTrashedAsync(fileId, cancellationToken);
        var previousParents = string.Join(",", parents);

        // ゴミ箱から戻す（Trashed=false にする）ことはしません。サービスアカウントにはその権限がない
        // かもしれないからです。ゴミ箱に入っているかどうかは、DriveLayoutManager が先に検出します。
        var updateRequest = _driveService.Files.Update(
            new Google.Apis.Drive.v3.Data.File(),
            fileId
        );
        updateRequest.AddParents = destinationFolderId;
        updateRequest.RemoveParents = previousParents;
        updateRequest.SupportsAllDrives = true;
        await updateRequest.ExecuteAsync(cancellationToken);
    }

    public async Task<DriveFileInfo> GetFileInfoAsync(
        string fileId,
        CancellationToken cancellationToken
    )
    {
        var getRequest = _driveService.Files.Get(fileId);
        getRequest.Fields = "owners,parents,driveId,trashed";
        getRequest.SupportsAllDrives = true;
        var file = await getRequest.ExecuteAsync(cancellationToken);
        var ownerEmail = file.Owners?.FirstOrDefault()?.EmailAddress;
        return new DriveFileInfo(
            ownerEmail,
            (file.Parents ?? new List<string>()).ToList(),
            file.DriveId,
            file.Trashed ?? false
        );
    }

    async Task<(IList<string> Parents, bool Trashed)> GetParentsAndTrashedAsync(
        string fileId,
        CancellationToken cancellationToken
    )
    {
        var getRequest = _driveService.Files.Get(fileId);
        getRequest.Fields = "parents,trashed";
        getRequest.SupportsAllDrives = true;
        var file = await getRequest.ExecuteAsync(cancellationToken);
        return (file.Parents ?? new List<string>(), file.Trashed ?? false);
    }

    public async Task<string> CopyFileAsync(
        string fileId,
        string destinationFolderId,
        string newName,
        CancellationToken cancellationToken
    )
    {
        var copyMetadata = new Google.Apis.Drive.v3.Data.File
        {
            Name = newName,
            Parents = new List<string> { destinationFolderId },
        };

        var request = _driveService.Files.Copy(copyMetadata, fileId);
        request.Fields = "id";
        request.SupportsAllDrives = true;
        var copied = await request.ExecuteAsync(cancellationToken);
        return copied.Id;
    }

    async Task<string?> FindChildAsync(
        string parentFolderId,
        string name,
        bool isFolder,
        CancellationToken cancellationToken
    )
    {
        var mimeTypeClause = isFolder ? "= " : "!= ";
        var request = _driveService.Files.List();
        request.Q =
            $"'{parentFolderId}' in parents and name = '{EscapeQueryValue(name)}' and mimeType {mimeTypeClause}'{FolderMimeType}' and trashed = false";
        request.Fields = "files(id)";
        request.SupportsAllDrives = true;
        request.IncludeItemsFromAllDrives = true;
        var result = await request.ExecuteAsync(cancellationToken);
        return result.Files is { Count: > 0 } ? result.Files[0].Id : null;
    }

    static string EscapeQueryValue(string value) => value.Replace("\\", "\\\\").Replace("'", "\\'");

    const string FolderMimeType = "application/vnd.google-apps.folder";
    const string SpreadsheetMimeType = "application/vnd.google-apps.spreadsheet";
}
