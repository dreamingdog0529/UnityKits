using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Core
{
    public static class FirebaseCore
    {
        public static IFirebaseCore Disabled => DisabledFirebaseCore.Instance;

        public static FirebaseCoreBuilder Create(IFirebaseBackend backend)
        {
            if (backend is null)
            {
                throw new ArgumentNullException(nameof(backend));
            }

            return new FirebaseCoreBuilder(backend);
        }

        public static async ValueTask<bool> ExecuteWhenReadyAsync(
            this IFirebaseCore core,
            Action action,
            CancellationToken cancellationToken = default
        )
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            if (action is null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (!await core.WaitUntilReadyAsync(cancellationToken))
            {
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
            action();
            return true;
        }

        public static async ValueTask<bool> ExecuteWhenReadyAsync(
            this IFirebaseCore core,
            Func<CancellationToken, ValueTask> action,
            CancellationToken cancellationToken = default
        )
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            if (action is null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (!await core.WaitUntilReadyAsync(cancellationToken))
            {
                return false;
            }

            await action(cancellationToken);
            return true;
        }
    }
}
