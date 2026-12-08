using System;
using R3;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Provides R3 reactive observation extensions for <see cref="SignalHost"/>.
    /// </summary>
    public static class SignalRouterR3Extensions
    {
        /// <summary>
        /// Observes completed command results from the signal host.
        /// </summary>
        /// <param name="host">The signal host to observe.</param>
        /// <returns>An observable sequence of <see cref="SignalCommandResult"/>.</returns>
        public static Observable<SignalCommandResult> ObserveCommandCompleted(this SignalHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new HostEventObservable<SignalCommandResult>(
                host,
                static (h, handler) => h.CommandCompleted += handler,
                static (h, handler) => h.CommandCompleted -= handler
            );
        }

        /// <summary>
        /// Observes node registration notifications from the signal host.
        /// </summary>
        /// <param name="host">The signal host to observe.</param>
        /// <returns>An observable sequence of <see cref="SignalNodeSnapshot"/> for newly registered nodes.</returns>
        public static Observable<SignalNodeSnapshot> ObserveNodeRegistered(this SignalHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new HostEventObservable<SignalNodeSnapshot>(
                host,
                static (h, handler) => h.NodeRegistered += handler,
                static (h, handler) => h.NodeRegistered -= handler
            );
        }

        /// <summary>
        /// Observes node unregistration notifications from the signal host.
        /// </summary>
        /// <param name="host">The signal host to observe.</param>
        /// <returns>An observable sequence of unregistered node IDs.</returns>
        public static Observable<string> ObserveNodeUnregistered(this SignalHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new HostEventObservable<string>(
                host,
                static (h, handler) => h.NodeUnregistered += handler,
                static (h, handler) => h.NodeUnregistered -= handler
            );
        }

        /// <summary>
        /// Observes state revision changes on the signal host.
        /// </summary>
        /// <param name="host">The signal host to observe.</param>
        /// <param name="replayCurrent">Whether to emit the current revision immediately upon subscription.</param>
        /// <returns>An observable sequence of revision numbers.</returns>
        public static Observable<long> ObserveRevision(this SignalHost host, bool replayCurrent = true)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new HostEventObservable<long>(
                host,
                static (h, handler) => h.RevisionChanged += handler,
                static (h, handler) => h.RevisionChanged -= handler,
                static h => h.Revision,
                replayCurrent
            );
        }

        /// <summary>
        /// Observes recording state changes on the signal host.
        /// </summary>
        /// <param name="host">The signal host to observe.</param>
        /// <param name="replayCurrent">Whether to emit the current recording state immediately upon subscription.</param>
        /// <returns>An observable sequence indicating whether recording is active.</returns>
        public static Observable<bool> ObserveIsRecording(this SignalHost host, bool replayCurrent = true)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new HostEventObservable<bool>(
                host,
                static (h, handler) => h.IsRecordingChanged += handler,
                static (h, handler) => h.IsRecordingChanged -= handler,
                static h => h.IsRecording,
                replayCurrent
            );
        }
    }
}
