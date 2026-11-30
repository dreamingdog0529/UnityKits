using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Drive.v3;
using Google.Apis.Util.Store;

namespace MasterSheet.GoogleDrive;

public static class GoogleOAuthClientAuth
{
    public const string DefaultUserId = "mastersheet-user";
    public const string DefaultApplicationName = "MasterSheet";

    /// <summary>Google Spreadsheets API のスコープです（このパッケージが Sheets を参照しなくて済むように、文字列の定数にしています）。</summary>
    public const string SpreadsheetsScope = "https://www.googleapis.com/auth/spreadsheets";

    public static readonly string[] DriveScopes = { DriveService.Scope.Drive };

    public static readonly string[] SheetsAndDriveScopes =
    {
        SpreadsheetsScope,
        DriveService.Scope.Drive,
    };

    public static async Task<UserCredential> AuthorizeAsync(
        string clientSecretJsonPath,
        string tokenStoreDirectory,
        CancellationToken cancellationToken,
        string? userId = null,
        string[]? scopes = null
    )
    {
        if (string.IsNullOrWhiteSpace(clientSecretJsonPath))
        {
            throw new ArgumentException(
                "OAuth client secret path must not be empty.",
                nameof(clientSecretJsonPath)
            );
        }

        if (!File.Exists(clientSecretJsonPath))
        {
            throw new FileNotFoundException(
                "OAuth client secret file not found.",
                clientSecretJsonPath
            );
        }

        using var stream = new FileStream(clientSecretJsonPath, FileMode.Open, FileAccess.Read);
        var clientSecrets = (
            await GoogleClientSecrets.FromStreamAsync(stream, cancellationToken)
        ).Secrets;

        return await GoogleWebAuthorizationBroker.AuthorizeAsync(
            clientSecrets,
            scopes ?? DriveScopes,
            userId ?? DefaultUserId,
            cancellationToken,
            new FileDataStore(tokenStoreDirectory, true)
        );
    }

    public static Task<UserCredential> AuthorizeAsync(
        GoogleAuthOptions options,
        CancellationToken cancellationToken,
        string[]? scopes = null
    )
    {
        if (options.Mode != GoogleAuthMode.OAuthUser)
        {
            throw new System.InvalidOperationException(
                "AuthorizeAsync requires OAuthUser mode. Use GoogleCredentialFactory for service accounts."
            );
        }

        return AuthorizeAsync(
            options.OAuthClientSecretPath!,
            options.TokenStoreDirectory!,
            cancellationToken,
            options.UserId,
            scopes
        );
    }
}
