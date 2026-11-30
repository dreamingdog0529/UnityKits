using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using MasterSheet.GoogleDrive;

namespace MasterSheet.GoogleSync;

public static class GoogleSheetsAuth
{
    static readonly ConcurrentDictionary<string, Task<SheetsService>> SharedServices = new();

    public static async Task<SheetsService> CreateServiceAsync(
        GoogleAuthOptions options,
        CancellationToken cancellationToken
    )
    {
        var credential = await GoogleCredentialFactory
            .CreateAsync(options, GoogleOAuthClientAuth.SheetsAndDriveScopes, cancellationToken)
            .ConfigureAwait(false);

        return new SheetsService(
            new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = options.ApplicationName,
            }
        );
    }

    public static async Task<SheetsService> GetOrCreateSharedAsync(
        GoogleAuthOptions options,
        CancellationToken cancellationToken
    )
    {
        if (options == null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        if (SharedServices.TryGetValue(options.CacheKey, out var existing))
        {
            return await existing.ConfigureAwait(false);
        }

        var created = CreateServiceAsync(options, cancellationToken);
        if (!SharedServices.TryAdd(options.CacheKey, created))
        {
            return await SharedServices[options.CacheKey].ConfigureAwait(false);
        }

        try
        {
            return await created.ConfigureAwait(false);
        }
        catch
        {
            SharedServices.TryRemove(options.CacheKey, out _);
            throw;
        }
    }

    public static void ClearSharedCache() => SharedServices.Clear();
}
