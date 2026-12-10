using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Google;
using Google.Apis.Drive.v3.Data;
using NUnit.Framework;
using UnityKits.MasterSerializer.GoogleSheets.Tests.StandIns;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

public sealed class GoogleDriveServiceTests
{
    private const string FolderMimeType = "application/vnd.google-apps.folder";
    private const string SpreadsheetMimeType = "application/vnd.google-apps.spreadsheet";
    private static readonly string[] _expectedParentIds = { "p1", "p2" };

    [Test]
    public async Task FindChildFolderAsync_BuildsEscapedFolderQuery_AndHandlesFoundAndEmpty()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(new FileList { Files = new List<File> { new() { Id = "folder-42" } } });
        standIn.EnqueueJson(new FileList { Files = new List<File>() });

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        var found = await drive.FindChildFolderAsync(@"parent\id'1", @"Hero's\Folder", CancellationToken.None);
        var missing = await drive.FindChildFolderAsync("root", "Missing", CancellationToken.None);

        Assert.That(found, Is.EqualTo("folder-42"));
        Assert.That(missing, Is.Null);
        Assert.That(standIn.Requests, Has.Count.EqualTo(2));

        var first = standIn.Requests[0];
        Assert.That(first.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(first.Path, Is.EqualTo("/drive/v3/files"));
        Assert.That(first.UnescapedQuery, Does.Contain(@"'parent\\id\'1' in parents"));
        Assert.That(first.UnescapedQuery, Does.Contain(@"name = 'Hero\'s\\Folder'"));
        Assert.That(first.UnescapedQuery, Does.Contain($"mimeType = '{FolderMimeType}'"));
        Assert.That(first.UnescapedQuery, Does.Contain("trashed = false"));
        Assert.That(first.UnescapedQuery, Does.Contain("fields=files(id)"));
        Assert.That(first.UnescapedQuery, Does.Contain("supportsAllDrives=true"));
        Assert.That(first.UnescapedQuery, Does.Contain("includeItemsFromAllDrives=true"));
    }

    [Test]
    public async Task FindChildFileAsync_UsesNonFolderMimeTypeQuery_AndHandlesFoundAndEmpty()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(new FileList { Files = new List<File> { new() { Id = "file-99" } } });
        standIn.EnqueueJson(new FileList { Files = new List<File>() });

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        var found = await drive.FindChildFileAsync("folder-1", "Card", CancellationToken.None);
        var missing = await drive.FindChildFileAsync("folder-1", "Other", CancellationToken.None);

        Assert.That(found, Is.EqualTo("file-99"));
        Assert.That(missing, Is.Null);
        Assert.That(standIn.Requests[0].UnescapedQuery, Does.Contain($"mimeType != '{FolderMimeType}'"));
    }

    [Test]
    public async Task CreateFolderAsync_PostsMetadataWithSupportsAllDrivesAndFields_ReturnsCreatedId()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(new File { Id = "created-folder-1" });

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        var createdId = await drive.CreateFolderAsync("root-folder", "v1.0.0", CancellationToken.None);

        Assert.That(createdId, Is.EqualTo("created-folder-1"));
        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
        var req = standIn.Requests[0];
        Assert.That(req.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(req.Path, Is.EqualTo("/drive/v3/files"));
        Assert.That(req.UnescapedQuery, Does.Contain("supportsAllDrives=true"));
        Assert.That(req.UnescapedQuery, Does.Contain("fields=id"));
        Assert.That(req.Body, Is.Not.Null);

        using var doc = JsonDocument.Parse(req.Body!);
        Assert.That(doc.RootElement.GetProperty("name").GetString(), Is.EqualTo("v1.0.0"));
        Assert.That(doc.RootElement.GetProperty("mimeType").GetString(), Is.EqualTo(FolderMimeType));
        Assert.That(doc.RootElement.GetProperty("parents")[0].GetString(), Is.EqualTo("root-folder"));
    }

    [Test]
    public async Task CreateSpreadsheetAsync_PostsSpreadsheetMetadata_ReturnsCreatedId()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(new File { Id = "created-sheet-1" });

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        var createdId = await drive.CreateSpreadsheetAsync("ns-folder", "Card", CancellationToken.None);

        Assert.That(createdId, Is.EqualTo("created-sheet-1"));
        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
        var req = standIn.Requests[0];
        Assert.That(req.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(req.Path, Is.EqualTo("/drive/v3/files"));
        Assert.That(req.UnescapedQuery, Does.Contain("supportsAllDrives=true"));
        Assert.That(req.UnescapedQuery, Does.Contain("fields=id"));
        Assert.That(req.Body, Is.Not.Null);

        using var doc = JsonDocument.Parse(req.Body!);
        Assert.That(doc.RootElement.GetProperty("name").GetString(), Is.EqualTo("Card"));
        Assert.That(doc.RootElement.GetProperty("mimeType").GetString(), Is.EqualTo(SpreadsheetMimeType));
        Assert.That(doc.RootElement.GetProperty("parents")[0].GetString(), Is.EqualTo("ns-folder"));
    }

    [Test]
    public async Task FileExistsAsync_ReturnsTrueOn200_FalseOn404_AndThrowsOn500()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(new File { Id = "file-ok" });
        standIn.EnqueueGoogleApiError(HttpStatusCode.NotFound, "File not found", "notFound");
        standIn.EnqueueGoogleApiError(HttpStatusCode.InternalServerError, "Backend error", "backendError");

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        Assert.That(await drive.FileExistsAsync("file-ok", CancellationToken.None), Is.True);
        Assert.That(await drive.FileExistsAsync("file-missing", CancellationToken.None), Is.False);

        var ex = Assert.ThrowsAsync<GoogleApiException>(() =>
            drive.FileExistsAsync("file-error", CancellationToken.None)
        );
        Assert.That(ex, Is.Not.Null);
        Assert.That(ex!.HttpStatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
    }

    [Test]
    public async Task IsInFolderAsync_ChecksParentsAndTrashedState()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(
            new File
            {
                Parents = new List<string> { "target-folder" },
                Trashed = false,
            }
        );
        standIn.EnqueueJson(
            new File
            {
                Parents = new List<string> { "target-folder" },
                Trashed = true,
            }
        );
        standIn.EnqueueJson(
            new File
            {
                Parents = new List<string> { "other-folder" },
                Trashed = false,
            }
        );

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        Assert.That(await drive.IsInFolderAsync("f1", "target-folder", CancellationToken.None), Is.True);
        Assert.That(await drive.IsInFolderAsync("f2", "target-folder", CancellationToken.None), Is.False);
        Assert.That(await drive.IsInFolderAsync("f3", "target-folder", CancellationToken.None), Is.False);
    }

    [Test]
    public async Task MoveFileAsync_FetchesExistingParentsAndPatchesWithAddAndRemoveParents()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(
            new File
            {
                Parents = new List<string> { "old-1", "old-2" },
                Trashed = false,
            }
        );
        standIn.EnqueueJson(new File { Id = "file-move" });

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        await drive.MoveFileAsync("file-move", "dest-folder", CancellationToken.None);

        Assert.That(standIn.Requests, Has.Count.EqualTo(2));
        var getReq = standIn.Requests[0];
        Assert.That(getReq.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(getReq.Path, Is.EqualTo("/drive/v3/files/file-move"));
        Assert.That(getReq.UnescapedQuery, Does.Contain("fields=parents,trashed"));
        Assert.That(getReq.UnescapedQuery, Does.Contain("supportsAllDrives=true"));

        var patchReq = standIn.Requests[1];
        Assert.That(patchReq.Method, Is.EqualTo(HttpMethod.Patch));
        Assert.That(patchReq.Path, Is.EqualTo("/drive/v3/files/file-move"));
        Assert.That(patchReq.UnescapedQuery, Does.Contain("addParents=dest-folder"));
        Assert.That(patchReq.UnescapedQuery, Does.Contain("removeParents=old-1,old-2"));
        Assert.That(patchReq.UnescapedQuery, Does.Contain("supportsAllDrives=true"));
    }

    [Test]
    public async Task GetFileInfoAsync_MapsOwnersParentsDriveIdAndTrashed()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(
            new File
            {
                Owners = new List<User> { new() { EmailAddress = "owner@example.com" } },
                Parents = new List<string> { "p1", "p2" },
                DriveId = "shared-drive-9",
                Trashed = true,
            }
        );

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        var info = await drive.GetFileInfoAsync("file-info", CancellationToken.None);

        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
        Assert.That(standIn.Requests[0].UnescapedQuery, Does.Contain("fields=owners,parents,driveId,trashed"));
        Assert.That(standIn.Requests[0].UnescapedQuery, Does.Contain("supportsAllDrives=true"));

        Assert.That(info.OwnerEmail, Is.EqualTo("owner@example.com"));
        Assert.That(info.ParentIds, Is.EqualTo(_expectedParentIds));
        Assert.That(info.SharedDriveId, Is.EqualTo("shared-drive-9"));
        Assert.That(info.IsTrashed, Is.True);
    }

    [Test]
    public async Task CopyFileAsync_PostsToCopyPathWithNameAndParents_ReturnsCopiedId()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(new File { Id = "copied-file-1" });

        using var drive = new GoogleDriveService(standIn.CreateDriveService());

        var copiedId = await drive.CopyFileAsync("src-file", "dest-folder", "Card", CancellationToken.None);

        Assert.That(copiedId, Is.EqualTo("copied-file-1"));
        Assert.That(standIn.Requests, Has.Count.EqualTo(1));
        var req = standIn.Requests[0];
        Assert.That(req.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(req.Path, Is.EqualTo("/drive/v3/files/src-file/copy"));
        Assert.That(req.UnescapedQuery, Does.Contain("fields=id"));
        Assert.That(req.UnescapedQuery, Does.Contain("supportsAllDrives=true"));
        Assert.That(req.Body, Is.Not.Null);

        using var doc = JsonDocument.Parse(req.Body!);
        Assert.That(doc.RootElement.GetProperty("name").GetString(), Is.EqualTo("Card"));
        Assert.That(doc.RootElement.GetProperty("parents")[0].GetString(), Is.EqualTo("dest-folder"));
    }

    [Test]
    public async Task NullMetadataFallback_DisposeAndCancellation_BehaveDeterministically()
    {
        using var standIn = new GoogleApiHttpStandIn();
        standIn.EnqueueJson(new File { Id = "file-nulls" });
        standIn.EnqueueJson(new File { Id = "file-nulls" });

        var drive = new GoogleDriveService(standIn.CreateDriveService());
        try
        {
            var info = await drive.GetFileInfoAsync("file-nulls", CancellationToken.None);
            Assert.That(info.OwnerEmail, Is.Null);
            Assert.That(info.ParentIds, Is.Empty);
            Assert.That(info.SharedDriveId, Is.Null);
            Assert.That(info.IsTrashed, Is.False);

            var inFolder = await drive.IsInFolderAsync("file-nulls", "folder-1", CancellationToken.None);
            Assert.That(inFolder, Is.False);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.CatchAsync<OperationCanceledException>(() => drive.FileExistsAsync("file-nulls", cts.Token));
        }
        finally
        {
            drive.Dispose();
        }

        Assert.That(standIn.DisposedHandlerCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DriveLayoutManager_EndToEndEnsureNamespaceSpreadsheet_WorksThroughHttpStandIn()
    {
        var backend = new InMemoryDriveHttpBackend();
        using var standIn = new GoogleApiHttpStandIn(backend.Handle);
        using var drive = new GoogleDriveService(standIn.CreateDriveService());
        var layoutManager = new DriveLayoutManager(drive);

        // 1. First version creates v1.0.0 -> Card -> Card spreadsheet
        var (v1Id, v1Created) = await layoutManager.EnsureNamespaceSpreadsheetAsync(
            "root",
            "1.0.0",
            previousVersion: null,
            "Card",
            CancellationToken.None
        );
        Assert.That(v1Created, Is.True);
        Assert.That(v1Id, Is.Not.Empty);

        // 2. Next version copies from v1.0.0 -> v1.1.0/Card/Card
        var (v2Id, v2Created) = await layoutManager.EnsureNamespaceSpreadsheetAsync(
            "root",
            "1.1.0",
            previousVersion: "1.0.0",
            "Card",
            CancellationToken.None
        );
        Assert.That(v2Created, Is.False);
        Assert.That(v2Id, Is.Not.Empty);
        Assert.That(v2Id, Is.Not.EqualTo(v1Id));

        // 3. Re-running v1.1.0 finds the existing spreadsheet without creating or copying again
        var requestCountBeforeReuse = standIn.Requests.Count;
        var (reusedId, reusedCreated) = await layoutManager.EnsureNamespaceSpreadsheetAsync(
            "root",
            "1.1.0",
            previousVersion: "1.0.0",
            "Card",
            CancellationToken.None
        );
        Assert.That(reusedId, Is.EqualTo(v2Id));
        Assert.That(reusedCreated, Is.False);
        Assert.That(standIn.Requests.Skip(requestCountBeforeReuse).All(r => r.Method == HttpMethod.Get), Is.True);
    }

    private sealed class InMemoryDriveHttpBackend
    {
        private static readonly Regex _queryPattern = new(
            @"'(?<parent>[^']+)' in parents and name = '(?<name>[^']+)' and mimeType (?<op>=|!=) '(?<mime>[^']+)'",
            RegexOptions.Compiled
        );

        private readonly Dictionary<string, DriveEntry> _entries = new(StringComparer.Ordinal);
        private int _nextId = 1;

        public HttpResponseMessage Handle(RecordedHttpRequest req)
        {
            if (req.Method == HttpMethod.Get && string.Equals(req.Path, "/drive/v3/files", StringComparison.Ordinal))
            {
                return HandleList(req.UnescapedQuery);
            }

            if (req.Method == HttpMethod.Post && string.Equals(req.Path, "/drive/v3/files", StringComparison.Ordinal))
            {
                return HandleCreate(req.Body ?? "{}");
            }

            const string filesPrefix = "/drive/v3/files/";
            if (
                req.Method == HttpMethod.Post
                && req.Path.StartsWith(filesPrefix, StringComparison.Ordinal)
                && req.Path.EndsWith("/copy", StringComparison.Ordinal)
            )
            {
                var sourceId = req.Path.Substring(
                    filesPrefix.Length,
                    req.Path.Length - filesPrefix.Length - "/copy".Length
                );
                return HandleCopy(sourceId, req.Body ?? "{}");
            }

            return GoogleApiHttpStandIn.GoogleApiErrorResponse(
                HttpStatusCode.NotFound,
                $"Unexpected Drive API request: {req.Method} {req.Path}",
                "notFound"
            );
        }

        private HttpResponseMessage HandleList(string unescapedQuery)
        {
            var match = _queryPattern.Match(unescapedQuery);
            if (!match.Success)
            {
                return GoogleApiHttpStandIn.JsonResponse(new FileList { Files = new List<File>() });
            }

            var parent = match.Groups["parent"].Value;
            var name = match.Groups["name"].Value;
            var op = match.Groups["op"].Value;
            var mime = match.Groups["mime"].Value;

            var matched = _entries
                .Values.Where(e =>
                    !e.Trashed
                    && string.Equals(e.ParentId, parent, StringComparison.Ordinal)
                    && string.Equals(e.Name, name, StringComparison.Ordinal)
                    && (
                        op == "="
                            ? string.Equals(e.MimeType, mime, StringComparison.Ordinal)
                            : !string.Equals(e.MimeType, mime, StringComparison.Ordinal)
                    )
                )
                .Select(e => new File { Id = e.Id })
                .ToList();

            return GoogleApiHttpStandIn.JsonResponse(new FileList { Files = matched });
        }

        private HttpResponseMessage HandleCreate(string body)
        {
            using var doc = JsonDocument.Parse(body);
            var name = doc.RootElement.GetProperty("name").GetString() ?? string.Empty;
            var mimeType = doc.RootElement.GetProperty("mimeType").GetString() ?? string.Empty;
            var parent = doc.RootElement.GetProperty("parents")[0].GetString() ?? string.Empty;
            var id = $"drive-item-{_nextId++}";
            _entries[id] = new DriveEntry(id, parent, name, mimeType, Trashed: false);
            return GoogleApiHttpStandIn.JsonResponse(new File { Id = id });
        }

        private HttpResponseMessage HandleCopy(string sourceId, string body)
        {
            if (!_entries.TryGetValue(sourceId, out var source))
            {
                return GoogleApiHttpStandIn.GoogleApiErrorResponse(
                    HttpStatusCode.NotFound,
                    $"Source '{sourceId}' not found.",
                    "notFound"
                );
            }

            using var doc = JsonDocument.Parse(body);
            var name = doc.RootElement.GetProperty("name").GetString() ?? source.Name;
            var parent = doc.RootElement.GetProperty("parents")[0].GetString() ?? source.ParentId;
            var id = $"drive-copy-{_nextId++}";
            _entries[id] = new DriveEntry(id, parent, name, source.MimeType, Trashed: false);
            return GoogleApiHttpStandIn.JsonResponse(new File { Id = id });
        }

        private sealed record DriveEntry(string Id, string ParentId, string Name, string MimeType, bool Trashed);
    }
}
