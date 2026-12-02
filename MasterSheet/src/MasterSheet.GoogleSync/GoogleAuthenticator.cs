using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Google.Apis.Util.Store;

namespace UnityKits.MasterSheet.GoogleSync;

public sealed class GoogleAuthenticator
{
    public const string DefaultUserId = "mastersheet-user";
    public const string DefaultApplicationName = "MasterSheet";

    /// <summary>Google Spreadsheets API のスコープです。</summary>
    public const string SpreadsheetsScope = "https://www.googleapis.com/auth/spreadsheets";

    static readonly string[] _driveScopes = { DriveService.Scope.Drive };
    static readonly string[] _sheetsAndDriveScopes = { SpreadsheetsScope, DriveService.Scope.Drive };
    static readonly ConcurrentDictionary<string, Task<SheetsService>> _sharedSheetsServices = new();

    readonly GoogleAuthOptions _options;

    public GoogleAuthenticator(GoogleAuthOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public static void ClearSharedServiceCache() => _sharedSheetsServices.Clear();

    public async Task<SheetsService> GetOrCreateSharedSheetsServiceAsync(CancellationToken cancellationToken)
    {
        if (_sharedSheetsServices.TryGetValue(_options.CacheKey, out var existing))
        {
            return await existing.ConfigureAwait(false);
        }

        var created = CreateSheetsServiceAsync(cancellationToken);
        if (!_sharedSheetsServices.TryAdd(_options.CacheKey, created))
        {
            return await _sharedSheetsServices[_options.CacheKey].ConfigureAwait(false);
        }

        try
        {
            return await created.ConfigureAwait(false);
        }
        catch
        {
            _sharedSheetsServices.TryRemove(_options.CacheKey, out _);
            throw;
        }
    }

    public async Task<SheetsService> CreateSheetsServiceAsync(CancellationToken cancellationToken)
    {
        var credential = await CreateCredentialAsync(_sheetsAndDriveScopes, cancellationToken).ConfigureAwait(false);

        return new SheetsService(new BaseClientService.Initializer { HttpClientInitializer = credential, ApplicationName = _options.ApplicationName });
    }

    public async Task<DriveService> CreateDriveServiceAsync(CancellationToken cancellationToken)
    {
        var credential = await CreateCredentialAsync(_driveScopes, cancellationToken).ConfigureAwait(false);

        return new DriveService(new BaseClientService.Initializer { HttpClientInitializer = credential, ApplicationName = _options.ApplicationName });
    }

    public async Task<ICredential> CreateCredentialAsync(string[] scopes, CancellationToken cancellationToken)
    {
        if (scopes == null || scopes.Length == 0)
        {
            throw new ArgumentException("At least one OAuth scope is required.", nameof(scopes));
        }

        switch (_options.Mode)
        {
            case GoogleAuthMode.OAuthUser:
                return await CreateOAuthUserCredentialAsync(scopes, cancellationToken).ConfigureAwait(false);
            case GoogleAuthMode.ServiceAccount:
                return CreateServiceAccountCredential(scopes);
            default:
                throw new ArgumentOutOfRangeException(nameof(_options), _options.Mode, "Unknown auth mode.");
        }
    }

    async Task<ICredential> CreateOAuthUserCredentialAsync(string[] scopes, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.OAuthClientSecretPath))
        {
            throw new InvalidOperationException("OAuth client secret path is required for OAuthUser mode.");
        }

        if (string.IsNullOrWhiteSpace(_options.TokenStoreDirectory))
        {
            throw new InvalidOperationException("Token store directory is required for OAuthUser mode.");
        }

        var clientSecretPath = _options.OAuthClientSecretPath!;
        if (!File.Exists(clientSecretPath))
        {
            throw new FileNotFoundException("OAuth client secret file not found.", clientSecretPath);
        }

        using var stream = new FileStream(clientSecretPath, FileMode.Open, FileAccess.Read);
        var clientSecrets = (await GoogleClientSecrets.FromStreamAsync(stream, cancellationToken)).Secrets;

        return await GoogleWebAuthorizationBroker.AuthorizeAsync(clientSecrets, scopes, _options.UserId, cancellationToken, new FileDataStore(_options.TokenStoreDirectory, true));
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
