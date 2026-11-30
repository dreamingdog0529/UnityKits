using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Auth.OAuth2;

namespace MasterSheet.GoogleDrive;

public static class GoogleCredentialFactory
{
    public static async Task<ICredential> CreateAsync(
        GoogleAuthOptions options,
        string[] scopes,
        CancellationToken cancellationToken
    )
    {
        if (options == null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        if (scopes == null || scopes.Length == 0)
        {
            throw new ArgumentException("At least one OAuth scope is required.", nameof(scopes));
        }

        switch (options.Mode)
        {
            case GoogleAuthMode.OAuthUser:
                return await CreateOAuthUserAsync(options, scopes, cancellationToken)
                    .ConfigureAwait(false);
            case GoogleAuthMode.ServiceAccount:
                return CreateServiceAccount(options, scopes);
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    options.Mode,
                    "Unknown auth mode."
                );
        }
    }

    static async Task<ICredential> CreateOAuthUserAsync(
        GoogleAuthOptions options,
        string[] scopes,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(options.OAuthClientSecretPath))
        {
            throw new InvalidOperationException(
                "OAuth client secret path is required for OAuthUser mode."
            );
        }

        if (string.IsNullOrWhiteSpace(options.TokenStoreDirectory))
        {
            throw new InvalidOperationException(
                "Token store directory is required for OAuthUser mode."
            );
        }

        return await GoogleOAuthClientAuth
            .AuthorizeAsync(
                options.OAuthClientSecretPath!,
                options.TokenStoreDirectory!,
                cancellationToken,
                options.UserId,
                scopes
            )
            .ConfigureAwait(false);
    }

    static ICredential CreateServiceAccount(GoogleAuthOptions options, string[] scopes)
    {
        if (string.IsNullOrWhiteSpace(options.ServiceAccountJsonPath))
        {
            throw new InvalidOperationException(
                "Service account JSON path is required for ServiceAccount mode."
            );
        }

        if (!File.Exists(options.ServiceAccountJsonPath))
        {
            throw new FileNotFoundException(
                "Service account JSON file not found.",
                options.ServiceAccountJsonPath
            );
        }

        using var stream = new FileStream(
            options.ServiceAccountJsonPath,
            FileMode.Open,
            FileAccess.Read
        );
        var serviceAccount = CredentialFactory.FromStream<ServiceAccountCredential>(stream);
        var credential = serviceAccount.ToGoogleCredential();
        if (credential.IsCreateScopedRequired)
        {
            credential = credential.CreateScoped(scopes);
        }

        return credential;
    }
}
