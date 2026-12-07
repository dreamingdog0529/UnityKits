using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Crashlytics
{
    public interface ICrashlyticsBackend
    {
        ValueTask<ICrashReporter?> InitializeAsync(CancellationToken cancellationToken = default);
    }
}
