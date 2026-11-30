using System;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.GoogleDrive;

namespace MasterSheet.GoogleSync;

public sealed class GoogleMasterWorkspace
{
    readonly GoogleAuthOptions _authOptions;
    readonly IDriveService _driveService;
    readonly DriveLayoutManager _layout;

    public GoogleMasterWorkspace(GoogleAuthOptions authOptions, IDriveService driveService)
    {
        this._authOptions = authOptions ?? throw new ArgumentNullException(nameof(authOptions));
        this._driveService = driveService ?? throw new ArgumentNullException(nameof(driveService));
        _layout = new DriveLayoutManager(driveService);
    }

    public DriveLayoutManager Layout => _layout;

    public IDriveService Drive => _driveService;

    public static async Task<GoogleMasterWorkspace> CreateAsync(
        GoogleAuthOptions authOptions,
        CancellationToken cancellationToken
    )
    {
        var drive = await GoogleDriveService
            .CreateAsync(authOptions, cancellationToken)
            .ConfigureAwait(false);
        return new GoogleMasterWorkspace(authOptions, drive);
    }

    public async Task<(
        string SpreadsheetId,
        bool WasNewlyCreated,
        GoogleSheetsStore Store
    )> EnsureNamespaceStoreAsync(
        string rootFolderId,
        string version,
        string? previousVersion,
        string namespaceName,
        CancellationToken cancellationToken
    )
    {
        var (spreadsheetId, wasNewlyCreated) = await _layout
            .EnsureNamespaceSpreadsheetAsync(
                rootFolderId,
                version,
                previousVersion,
                namespaceName,
                cancellationToken
            )
            .ConfigureAwait(false);

        return (spreadsheetId, wasNewlyCreated, new GoogleSheetsStore(_authOptions, spreadsheetId));
    }

    public async Task<(
        string SpreadsheetId,
        bool WasNewlyCreated,
        bool WasRecreatedBecauseSourceMissing,
        GoogleSheetsStore Store
    )> MigrateAndOpenAsync(
        string rootFolderId,
        string version,
        string namespaceName,
        string existingSpreadsheetId,
        CancellationToken cancellationToken
    )
    {
        var (spreadsheetId, wasNewlyCreated, wasRecreated) = await _layout
            .MigrateExistingSpreadsheetAsync(
                rootFolderId,
                version,
                namespaceName,
                existingSpreadsheetId,
                cancellationToken
            )
            .ConfigureAwait(false);

        return (
            spreadsheetId,
            wasNewlyCreated,
            wasRecreated,
            new GoogleSheetsStore(_authOptions, spreadsheetId)
        );
    }

    public GoogleSheetsStore OpenStore(string spreadsheetId) => new(_authOptions, spreadsheetId);
}
