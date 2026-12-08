using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

public sealed class GoogleSheetsWorkspace : IDisposable
{
    static readonly Action<ILogger, string, string, Exception?> _logNamespaceEnsured = LoggerMessage.Define<
        string,
        string
    >(
        LogLevel.Information,
        new EventId(1, "NamespaceEnsured"),
        "Ensured Google Sheets namespace '{Namespace}' (spreadsheetId={SpreadsheetId})."
    );

    readonly GoogleWorkspaceOptions _options;
    readonly IDriveService _driveService;
    readonly ISheetsService _sheetsService;
    readonly DriveLayoutManager _layout;
    readonly ILogger<GoogleSheetsWorkspace> _logger;
    readonly bool _ownsServices;
    bool _disposed;

    internal GoogleSheetsWorkspace(
        GoogleWorkspaceOptions options,
        IDriveService driveService,
        ISheetsService sheetsService,
        ILogger<GoogleSheetsWorkspace>? logger = null,
        bool ownsServices = false
    )
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _driveService = driveService ?? throw new ArgumentNullException(nameof(driveService));
        _sheetsService = sheetsService ?? throw new ArgumentNullException(nameof(sheetsService));
        _layout = new DriveLayoutManager(_driveService);
        _logger = logger ?? NullLogger<GoogleSheetsWorkspace>.Instance;
        _ownsServices = ownsServices;
    }

    public static async Task<GoogleSheetsWorkspace> CreateAsync(
        GoogleAuthOptions auth,
        GoogleWorkspaceOptions options,
        ILogger<GoogleSheetsWorkspace>? logger = null,
        CancellationToken cancellationToken = default
    )
    {
        if (auth == null)
        {
            throw new ArgumentNullException(nameof(auth));
        }

        if (options == null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        var authenticator = new GoogleAuthenticator(auth);
        var (driveService, sheetsService) = await authenticator
            .CreateWorkspaceServicesAsync(cancellationToken)
            .ConfigureAwait(false);
        return new GoogleSheetsWorkspace(
            options,
            new GoogleDriveService(driveService),
            new GoogleSheetsServiceAdapter(sheetsService, ownsService: true),
            logger,
            ownsServices: true
        );
    }

    public async Task<GoogleSheetsNamespaceInfo> EnsureNamespaceAsync(
        string @namespace,
        string? existingSpreadsheetId = null,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(@namespace))
        {
            throw new ArgumentException("Namespace must not be empty.", nameof(@namespace));
        }

        string spreadsheetId;
        if (!string.IsNullOrWhiteSpace(existingSpreadsheetId))
        {
            (spreadsheetId, _, _) = await _layout
                .MigrateExistingSpreadsheetAsync(
                    _options.RootFolderId,
                    _options.Version,
                    @namespace,
                    existingSpreadsheetId!,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        else
        {
            (spreadsheetId, _) = await _layout
                .EnsureNamespaceSpreadsheetAsync(
                    _options.RootFolderId,
                    _options.Version,
                    previousVersion: null,
                    @namespace,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        _logNamespaceEnsured(_logger, @namespace, spreadsheetId, null);
        return CreateNamespaceInfo(@namespace, spreadsheetId);
    }

    public GoogleSheetsTableStore OpenStore(string spreadsheetId, IReadOnlyList<MasterSchema>? relatedSchemas = null)
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(spreadsheetId))
        {
            throw new ArgumentException("Spreadsheet id must not be empty.", nameof(spreadsheetId));
        }

        return new GoogleSheetsTableStore(
            _sheetsService,
            spreadsheetId,
            _options.TemplateOptions,
            ownsService: false,
            relatedSchemas: GoogleSheetsTableStore.BuildRelatedSchemasMap(relatedSchemas)
        );
    }

    public async Task<IReadOnlyList<GoogleSheetsNamespaceInfo>> MigrateVersionAsync(
        string fromVersion,
        IReadOnlyList<string> namespaces,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(fromVersion))
        {
            throw new ArgumentException("Source version must not be empty.", nameof(fromVersion));
        }

        if (namespaces == null)
        {
            throw new ArgumentNullException(nameof(namespaces));
        }

        var results = new List<GoogleSheetsNamespaceInfo>(namespaces.Count);
        for (var i = 0; i < namespaces.Count; i++)
        {
            var ns = namespaces[i];
            if (string.IsNullOrWhiteSpace(ns))
            {
                throw new ArgumentException("Namespaces must not contain empty entries.", nameof(namespaces));
            }

            var (spreadsheetId, _) = await _layout
                .EnsureNamespaceSpreadsheetAsync(
                    _options.RootFolderId,
                    _options.Version,
                    fromVersion,
                    ns,
                    cancellationToken
                )
                .ConfigureAwait(false);
            _logNamespaceEnsured(_logger, ns, spreadsheetId, null);
            results.Add(CreateNamespaceInfo(ns, spreadsheetId));
        }

        return results;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsServices)
        {
            _driveService.Dispose();
            _sheetsService.Dispose();
        }
    }

    static GoogleSheetsNamespaceInfo CreateNamespaceInfo(string @namespace, string spreadsheetId) =>
        new(@namespace, spreadsheetId, $"https://docs.google.com/spreadsheets/d/{spreadsheetId}");

    void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(GoogleSheetsWorkspace));
        }
    }
}
