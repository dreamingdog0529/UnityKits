using System;

namespace MasterSheet.GoogleDrive;

public enum GoogleAuthMode
{
    OAuthUser,

    ServiceAccount,
}

public sealed class GoogleAuthOptions
{
    GoogleAuthOptions(
        GoogleAuthMode mode,
        string? oauthClientSecretPath,
        string? tokenStoreDirectory,
        string? serviceAccountJsonPath,
        string userId,
        string applicationName
    )
    {
        Mode = mode;
        OAuthClientSecretPath = oauthClientSecretPath;
        TokenStoreDirectory = tokenStoreDirectory;
        ServiceAccountJsonPath = serviceAccountJsonPath;
        UserId = userId;
        ApplicationName = applicationName;
    }

    public GoogleAuthOptions(
        string oauthClientSecretPath,
        string tokenStoreDirectory,
        string? userId = null,
        string? applicationName = null
    )
        : this(
            GoogleAuthMode.OAuthUser,
            oauthClientSecretPath ?? throw new ArgumentNullException(nameof(oauthClientSecretPath)),
            tokenStoreDirectory ?? throw new ArgumentNullException(nameof(tokenStoreDirectory)),
            serviceAccountJsonPath: null,
            userId ?? GoogleOAuthClientAuth.DefaultUserId,
            applicationName ?? GoogleOAuthClientAuth.DefaultApplicationName
        ) { }

    public static GoogleAuthOptions FromOAuthUser(
        string oauthClientSecretPath,
        string tokenStoreDirectory,
        string? userId = null,
        string? applicationName = null
    ) => new(oauthClientSecretPath, tokenStoreDirectory, userId, applicationName);

    public static GoogleAuthOptions FromServiceAccount(
        string serviceAccountJsonPath,
        string? applicationName = null
    )
    {
        if (string.IsNullOrWhiteSpace(serviceAccountJsonPath))
        {
            throw new ArgumentException(
                "Service account JSON path must not be empty.",
                nameof(serviceAccountJsonPath)
            );
        }

        return new GoogleAuthOptions(
            GoogleAuthMode.ServiceAccount,
            oauthClientSecretPath: null,
            tokenStoreDirectory: null,
            serviceAccountJsonPath: serviceAccountJsonPath,
            userId: GoogleOAuthClientAuth.DefaultUserId,
            applicationName: applicationName ?? GoogleOAuthClientAuth.DefaultApplicationName
        );
    }

    public GoogleAuthMode Mode { get; }

    public string? OAuthClientSecretPath { get; }

    public string? TokenStoreDirectory { get; }

    public string? ServiceAccountJsonPath { get; }

    public string UserId { get; }

    public string ApplicationName { get; }

    public string CacheKey =>
        Mode switch
        {
            GoogleAuthMode.OAuthUser =>
                $"oauth|{OAuthClientSecretPath}|{TokenStoreDirectory}|{UserId}|{ApplicationName}",
            GoogleAuthMode.ServiceAccount => $"sa|{ServiceAccountJsonPath}|{ApplicationName}",
            _ => ApplicationName,
        };
}
