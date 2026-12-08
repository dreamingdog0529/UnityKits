using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Google.Apis.Util.Store;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal sealed class GoogleAuthenticator
{
    public const string DefaultUserId = "masterserializer-user";
    public const string DefaultApplicationName = "MasterSerializer";
    public const string SpreadsheetsScope = "https://www.googleapis.com/auth/spreadsheets";

    static readonly string[] _driveScopes = { DriveService.Scope.Drive };
    static readonly string[] _sheetsAndDriveScopes = { SpreadsheetsScope, DriveService.Scope.Drive };

    readonly GoogleAuthOptions _options;

    public GoogleAuthenticator(GoogleAuthOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task<SheetsService> CreateSheetsServiceAsync(CancellationToken cancellationToken)
    {
        var credential = await CreateCredentialAsync(_sheetsAndDriveScopes, cancellationToken).ConfigureAwait(false);
        return new SheetsService(
            new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = _options.ApplicationName,
            }
        );
    }

    public async Task<DriveService> CreateDriveServiceAsync(CancellationToken cancellationToken)
    {
        var credential = await CreateCredentialAsync(_driveScopes, cancellationToken).ConfigureAwait(false);
        return new DriveService(
            new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = _options.ApplicationName,
            }
        );
    }

    public async Task<(DriveService DriveService, SheetsService SheetsService)> CreateWorkspaceServicesAsync(
        CancellationToken cancellationToken
    )
    {
        var credential = await CreateCredentialAsync(_sheetsAndDriveScopes, cancellationToken).ConfigureAwait(false);
        var driveService = new DriveService(
            new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = _options.ApplicationName,
            }
        );
        try
        {
            var sheetsService = new SheetsService(
                new BaseClientService.Initializer
                {
                    HttpClientInitializer = credential,
                    ApplicationName = _options.ApplicationName,
                }
            );
            return (driveService, sheetsService);
        }
        catch
        {
            driveService.Dispose();
            throw;
        }
    }

    public async Task<ICredential> CreateCredentialAsync(string[] scopes, CancellationToken cancellationToken)
    {
        if (scopes == null || scopes.Length == 0)
        {
            throw new ArgumentException("At least one OAuth scope is required.", nameof(scopes));
        }

        return _options.Mode switch
        {
            GoogleAuthMode.OAuthUser => await CreateOAuthUserCredentialAsync(scopes, cancellationToken)
                .ConfigureAwait(false),
            GoogleAuthMode.ServiceAccount => CreateServiceAccountCredential(scopes),
            _ => throw new InvalidOperationException($"Unknown auth mode: {_options.Mode}."),
        };
    }

    async Task<ICredential> CreateOAuthUserCredentialAsync(string[] scopes, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ClientSecretPath))
        {
            throw new InvalidOperationException("OAuth client secret path is required for OAuthUser mode.");
        }

        if (string.IsNullOrWhiteSpace(_options.TokenStorePath))
        {
            throw new InvalidOperationException("Token store path is required for OAuthUser mode.");
        }

        var clientSecretPath = _options.ClientSecretPath!;
        if (!File.Exists(clientSecretPath))
        {
            throw new FileNotFoundException("OAuth client secret file not found.", clientSecretPath);
        }

        using var stream = new FileStream(clientSecretPath, FileMode.Open, FileAccess.Read);
        var clientSecrets = (
            await GoogleClientSecrets.FromStreamAsync(stream, cancellationToken).ConfigureAwait(false)
        ).Secrets;
        return await GoogleWebAuthorizationBroker
            .AuthorizeAsync(
                clientSecrets,
                scopes,
                _options.UserId,
                cancellationToken,
                new FileDataStore(_options.TokenStorePath, true)
            )
            .ConfigureAwait(false);
    }

    GoogleCredential CreateServiceAccountCredential(string[] scopes)
    {
        if (string.IsNullOrWhiteSpace(_options.ServiceAccountJsonPath))
        {
            throw new InvalidOperationException("Service account JSON path is required for ServiceAccount mode.");
        }

        if (!File.Exists(_options.ServiceAccountJsonPath))
        {
            throw new FileNotFoundException("Service account JSON file not found.", _options.ServiceAccountJsonPath);
        }

        using var stream = new FileStream(_options.ServiceAccountJsonPath, FileMode.Open, FileAccess.Read);
        var serviceAccount = CredentialFactory.FromStream<ServiceAccountCredential>(stream);
        var credential = serviceAccount.ToGoogleCredential();
        if (credential.IsCreateScopedRequired)
        {
            credential = credential.CreateScoped(scopes);
        }

        return credential;
    }
}
