using System;
using System.Threading;
using System.Threading.Tasks;
using MasterSheet.GoogleDrive;

namespace MasterSheet.GoogleSync;

public sealed class GoogleMasterWorkspace
{
    readonly GoogleAuthOptions authOptions;
    readonly IDriveService driveService;
    readonly DriveLayoutManager layout;

    public GoogleMasterWorkspace(GoogleAuthOptions authOptions, IDriveService driveService)
    {
        this.authOptions = authOptions ?? throw new ArgumentNullException(nameof(authOptions));
        this.driveService = driveService ?? throw new ArgumentNullException(nameof(driveService));
        layout = new DriveLayoutManager(driveService);
    }

    public DriveLayoutManager Layout => layout;

    public IDriveService Drive => driveService;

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
        var (spreadsheetId, wasNewlyCreated) = await layout
            .EnsureNamespaceSpreadsheetAsync(
                rootFolderId,
                version,
                previousVersion,
                namespaceName,
                cancellationToken
            )
            .ConfigureAwait(false);

        return (spreadsheetId, wasNewlyCreated, new GoogleSheetsStore(authOptions, spreadsheetId));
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
        var (spreadsheetId, wasNewlyCreated, wasRecreated) = await layout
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
            new GoogleSheetsStore(authOptions, spreadsheetId)
        );
    }

    public GoogleSheetsStore OpenStore(string spreadsheetId) => new(authOptions, spreadsheetId);
}
