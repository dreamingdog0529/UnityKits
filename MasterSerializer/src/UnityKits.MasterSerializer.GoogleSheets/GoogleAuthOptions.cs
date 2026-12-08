using System;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal enum GoogleAuthMode
{
    OAuthUser,
    ServiceAccount,
}

public sealed record GoogleAuthOptions
{
    GoogleAuthOptions(
        GoogleAuthMode mode,
        string? clientSecretPath,
        string? tokenStorePath,
        string? serviceAccountJsonPath,
        string userId,
        string applicationName
    )
    {
        Mode = mode;
        ClientSecretPath = clientSecretPath;
        TokenStorePath = tokenStorePath;
        ServiceAccountJsonPath = serviceAccountJsonPath;
        UserId = userId;
        ApplicationName = applicationName;
    }

    public GoogleAuthOptions(
        string clientSecretPath,
        string tokenStorePath,
        string? applicationName = null,
        string? userId = null
    )
        : this(
            GoogleAuthMode.OAuthUser,
            ValidateRequiredPath(
                clientSecretPath,
                nameof(clientSecretPath),
                "OAuth client secret path must not be empty."
            ),
            ValidateRequiredPath(tokenStorePath, nameof(tokenStorePath), "Token store path must not be empty."),
            serviceAccountJsonPath: null,
            userId ?? GoogleAuthenticator.DefaultUserId,
            applicationName ?? GoogleAuthenticator.DefaultApplicationName
        ) { }

    static string ValidateRequiredPath(string path, string paramName, string emptyMessage)
    {
        if (path == null)
        {
            throw new ArgumentNullException(paramName);
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException(emptyMessage, paramName);
        }

        return path;
    }

    public static GoogleAuthOptions FromOAuthUser(
        string clientSecretPath,
        string tokenStorePath,
        string? applicationName = null,
        string? userId = null
    ) => new(clientSecretPath, tokenStorePath, applicationName, userId);

    public static GoogleAuthOptions FromServiceAccount(string serviceAccountJsonPath, string? applicationName = null)
    {
        if (string.IsNullOrWhiteSpace(serviceAccountJsonPath))
        {
            throw new ArgumentException("Service account JSON path must not be empty.", nameof(serviceAccountJsonPath));
        }

        return new GoogleAuthOptions(
            GoogleAuthMode.ServiceAccount,
            clientSecretPath: null,
            tokenStorePath: null,
            serviceAccountJsonPath: serviceAccountJsonPath,
            userId: GoogleAuthenticator.DefaultUserId,
            applicationName: applicationName ?? GoogleAuthenticator.DefaultApplicationName
        );
    }

    internal GoogleAuthMode Mode { get; }

    public string? ClientSecretPath { get; }

    public string? TokenStorePath { get; }

    public string? ServiceAccountJsonPath { get; }

    public string UserId { get; }

    public string ApplicationName { get; }

    internal string CacheKey =>
        Mode switch
        {
            GoogleAuthMode.OAuthUser => $"oauth|{ClientSecretPath}|{TokenStorePath}|{UserId}|{ApplicationName}",
            GoogleAuthMode.ServiceAccount => $"sa|{ServiceAccountJsonPath}|{ApplicationName}",
            _ => ApplicationName,
        };
}
