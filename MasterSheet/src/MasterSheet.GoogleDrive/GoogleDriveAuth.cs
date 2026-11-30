using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Drive.v3;
using Google.Apis.Services;

namespace MasterSheet.GoogleDrive;

public static class GoogleDriveAuth
{
    public static async Task<DriveService> CreateServiceAsync(
        GoogleAuthOptions options,
        CancellationToken cancellationToken
    )
    {
        var credential = await GoogleCredentialFactory
            .CreateAsync(options, GoogleOAuthClientAuth.DriveScopes, cancellationToken)
            .ConfigureAwait(false);

        return new DriveService(
            new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = options.ApplicationName,
            }
        );
    }
}
