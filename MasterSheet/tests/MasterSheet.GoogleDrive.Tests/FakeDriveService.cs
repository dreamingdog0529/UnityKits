using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.GoogleDrive;

namespace MasterSheet.GoogleDrive.Tests;

public sealed class FakeDriveService : IDriveService
{
    sealed record Node(
        string Id,
        string? ParentId,
        string Name,
        bool IsFolder,
        bool IsTrashed = false
    );

    readonly List<Node> _nodes = new();
    int _nextId = 1;

    public int CreateFolderCallCount { get; private set; }
    public int CreateSpreadsheetCallCount { get; private set; }
    public int CopyFileCallCount { get; private set; }
    public int MoveFileCallCount { get; private set; }

    // true にすると、MoveFileAsync が呼ばれた記録だけ残して、ノードの親は実際には変えません。
    // Drive の移動が、こっそり反映されない場合の再現です。
    public bool SimulateSilentMoveFailure { get; set; }

    // true にすると、CopyFileAsync が呼ばれた記録だけ残して、コピー先のノードは実際には追加しません。
    // Drive のコピーが、こっそり反映されない場合の再現です。
    public bool SimulateSilentCopyFailure { get; set; }

    public string SeedFolder(string? parentId, string name)
    {
        var id = NewId();
        _nodes.Add(new Node(id, parentId, name, true));
        return id;
    }

    public string SeedFile(string parentId, string name)
    {
        var id = NewId();
        _nodes.Add(new Node(id, parentId, name, false));
        return id;
    }

    public string SeedTrashedFile(string parentId, string name)
    {
        var id = NewId();
        _nodes.Add(new Node(id, parentId, name, false, IsTrashed: true));
        return id;
    }

    public string? ParentIdOf(string fileId) =>
        _nodes.FirstOrDefault(n => n.Id == fileId)?.ParentId;

    public Task<string?> FindChildFolderAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _nodes
                .FirstOrDefault(n => n.ParentId == parentFolderId && n.Name == name && n.IsFolder)
                ?.Id
        );

    public Task<string> CreateFolderAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    )
    {
        CreateFolderCallCount++;
        var id = NewId();
        _nodes.Add(new Node(id, parentFolderId, name, true));
        return Task.FromResult(id);
    }

    public Task<string?> FindChildFileAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _nodes
                .FirstOrDefault(n => n.ParentId == parentFolderId && n.Name == name && !n.IsFolder)
                ?.Id
        );

    public Task<string> CreateSpreadsheetAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    )
    {
        CreateSpreadsheetCallCount++;
        var id = NewId();
        _nodes.Add(new Node(id, parentFolderId, name, false));
        return Task.FromResult(id);
    }

    public Task<bool> FileExistsAsync(string fileId, CancellationToken cancellationToken) =>
        Task.FromResult(_nodes.Any(n => n.Id == fileId));

    public Task<bool> IsInFolderAsync(
        string fileId,
        string folderId,
        CancellationToken cancellationToken
    )
    {
        var node = _nodes.FirstOrDefault(n => n.Id == fileId);
        return Task.FromResult(node != null && !node.IsTrashed && node.ParentId == folderId);
    }

    public Task<DriveFileInfo> GetFileInfoAsync(string fileId, CancellationToken cancellationToken)
    {
        var node = _nodes.FirstOrDefault(n => n.Id == fileId);
        var parents =
            node?.ParentId != null ? new List<string> { node.ParentId } : new List<string>();
        return Task.FromResult(
            new DriveFileInfo(
                OwnerEmail: null,
                ParentIds: parents,
                SharedDriveId: null,
                IsTrashed: node?.IsTrashed ?? false
            )
        );
    }

    public Task MoveFileAsync(
        string fileId,
        string destinationFolderId,
        CancellationToken cancellationToken
    )
    {
        MoveFileCallCount++;
        if (SimulateSilentMoveFailure)
        {
            return Task.CompletedTask;
        }

        var index = _nodes.FindIndex(n => n.Id == fileId);
        _nodes[index] = _nodes[index] with { ParentId = destinationFolderId, IsTrashed = false };
        return Task.CompletedTask;
    }

    public Task<string> CopyFileAsync(
        string fileId,
        string destinationFolderId,
        string newName,
        CancellationToken cancellationToken
    )
    {
        CopyFileCallCount++;
        var id = NewId();
        if (!SimulateSilentCopyFailure)
        {
            _nodes.Add(new Node(id, destinationFolderId, newName, false));
        }

        return Task.FromResult(id);
    }

    string NewId() => "id" + _nextId++;
}
