using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

internal sealed class FakeDriveService : IDriveService
{
    sealed record Node(string Id, string? ParentId, string Name, bool IsFolder, bool IsTrashed = false);

    readonly List<Node> _nodes = new();
    int _nextId = 1;

    public int CreateFolderCallCount { get; private set; }
    public int CreateSpreadsheetCallCount { get; private set; }
    public int CopyFileCallCount { get; private set; }
    public int MoveFileCallCount { get; private set; }
    public bool SimulateSilentMoveFailure { get; set; }
    public bool SimulateSilentCopyFailure { get; set; }
    public bool Disposed { get; private set; }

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

    public string? ParentIdOf(string fileId) => _nodes.FirstOrDefault(n => n.Id == fileId)?.ParentId;

    public Task<string?> FindChildFolderAsync(
        string parentFolderId,
        string name,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _nodes.FirstOrDefault(n => n.IsFolder && !n.IsTrashed && n.ParentId == parentFolderId && n.Name == name)?.Id
        );

    public Task<string> CreateFolderAsync(string parentFolderId, string name, CancellationToken cancellationToken)
    {
        CreateFolderCallCount++;
        var id = NewId();
        _nodes.Add(new Node(id, parentFolderId, name, true));
        return Task.FromResult(id);
    }

    public Task<string?> FindChildFileAsync(string parentFolderId, string name, CancellationToken cancellationToken) =>
        Task.FromResult(
            _nodes
                .FirstOrDefault(n => !n.IsFolder && !n.IsTrashed && n.ParentId == parentFolderId && n.Name == name)
                ?.Id
        );

    public Task<string> CreateSpreadsheetAsync(string parentFolderId, string name, CancellationToken cancellationToken)
    {
        CreateSpreadsheetCallCount++;
        var id = NewId();
        _nodes.Add(new Node(id, parentFolderId, name, false));
        return Task.FromResult(id);
    }

    public Task<bool> FileExistsAsync(string fileId, CancellationToken cancellationToken) =>
        Task.FromResult(_nodes.Any(n => n.Id == fileId));

    public Task<bool> IsInFolderAsync(string fileId, string folderId, CancellationToken cancellationToken) =>
        Task.FromResult(_nodes.Any(n => n.Id == fileId && !n.IsTrashed && n.ParentId == folderId));

    public Task<DriveFileInfo> GetFileInfoAsync(string fileId, CancellationToken cancellationToken)
    {
        var node = _nodes.First(n => n.Id == fileId);
        var parents = node.ParentId == null ? new List<string>() : new List<string> { node.ParentId };
        return Task.FromResult(new DriveFileInfo("owner@example.com", parents, null, node.IsTrashed));
    }

    public Task MoveFileAsync(string fileId, string destinationFolderId, CancellationToken cancellationToken)
    {
        MoveFileCallCount++;
        if (SimulateSilentMoveFailure)
        {
            return Task.CompletedTask;
        }

        var idx = _nodes.FindIndex(n => n.Id == fileId);
        if (idx >= 0)
        {
            _nodes[idx] = _nodes[idx] with { ParentId = destinationFolderId };
        }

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
        var parentId = SimulateSilentCopyFailure ? "somewhere-else" : destinationFolderId;
        _nodes.Add(new Node(id, parentId, newName, false));
        return Task.FromResult(id);
    }

    public void Dispose() => Disposed = true;

    string NewId() => "id_" + _nextId++;
}
