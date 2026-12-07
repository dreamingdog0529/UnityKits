using System;
using R3;

namespace UnityKits.SignalRouter
{
    public static class SignalRouterR3Extensions
    {
        public static Observable<SignalCommandResult> ObserveCommandCompleted(this SignalHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new CommandCompletedObservable(host);
        }

        public static Observable<SignalNodeSnapshot> ObserveNodeRegistered(this SignalHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new NodeRegisteredObservable(host);
        }

        public static Observable<string> ObserveNodeUnregistered(this SignalHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new NodeUnregisteredObservable(host);
        }

        public static Observable<long> ObserveRevision(this SignalHost host, bool replayCurrent = true)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new RevisionObservable(host, replayCurrent);
        }

        public static Observable<bool> ObserveIsRecording(this SignalHost host, bool replayCurrent = true)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new IsRecordingObservable(host, replayCurrent);
        }
    }
}
