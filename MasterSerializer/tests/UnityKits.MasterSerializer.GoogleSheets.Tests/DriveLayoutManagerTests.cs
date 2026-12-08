using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Drive.v3;
using Google.Apis.Http;
using Google.Apis.Services;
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

    [Test]
    public async Task MigrateExistingSpreadsheetAsync_MissingSource_RecreatesAndFlagsMissing()
    {
        var drive = new FakeDriveService();
        var manager = new DriveLayoutManager(drive);

        var (fileId, wasNewlyCreated, wasRecreated) = await manager.MigrateExistingSpreadsheetAsync(
            Root,
            "v1.0.0",
            "Card",
            "nonexistent-id",
            CancellationToken.None
        );

        Assert.That(fileId, Is.Not.Empty);
        Assert.That(wasNewlyCreated, Is.True);
        Assert.That(wasRecreated, Is.True);
        Assert.That(await drive.FindChildFolderAsync(Root, "v1.0.0", CancellationToken.None), Is.Not.Null);
        Assert.That(await drive.FindChildFolderAsync(Root, "vv1.0.0", CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task GoogleDriveService_FindChildFolderAsync_EscapesQuotesInParentFolderIdAndName()
    {
        string? capturedQuery = null;
        using var handler = new CapturingHttpMessageHandler(req =>
        {
            capturedQuery = Uri.UnescapeDataString(req.RequestUri?.Query ?? string.Empty);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"files":[]}""", Encoding.UTF8, "application/json"),
            };
        });
        var factory = new StaticHttpClientFactory(handler);
        using var rawDrive = new DriveService(
            new BaseClientService.Initializer { HttpClientFactory = factory, ApplicationName = "Test" }
        );
        using var driveService = new GoogleDriveService(rawDrive);

        var found = await driveService.FindChildFolderAsync("parent'id", "Hero'sFolder", CancellationToken.None);

        Assert.That(found, Is.Null);
        Assert.That(capturedQuery, Is.Not.Null);
        Assert.That(capturedQuery, Does.Contain(@"'parent\'id' in parents"));
        Assert.That(capturedQuery, Does.Contain(@"name = 'Hero\'sFolder'"));
    }

    sealed class CapturingHttpMessageHandler : HttpMessageHandler
    {
        readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public CapturingHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
            _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(_responder(request));
    }

    sealed class StaticHttpClientFactory : IHttpClientFactory
    {
        readonly HttpMessageHandler _inner;

        public StaticHttpClientFactory(HttpMessageHandler inner) => _inner = inner;

        public ConfigurableHttpClient CreateHttpClient(CreateHttpClientArgs args) =>
            new(new ConfigurableMessageHandler(_inner));
    }
}
