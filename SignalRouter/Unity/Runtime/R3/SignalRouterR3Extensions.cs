using System;
using R3;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// <see cref="SignalHost"/> 向けの R3 リアクティブ監視拡張を提供する。
    /// </summary>
    public static class SignalRouterR3Extensions
    {
        /// <summary>
        /// シグナルホストから完了したコマンド結果を監視する。
        /// </summary>
        /// <param name="host">監視するシグナルホスト。</param>
        /// <returns><see cref="SignalCommandResult"/> の監視可能なシーケンスを返す。</returns>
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
        /// シグナルホストからノード登録の通知を監視する。
        /// </summary>
        /// <param name="host">監視するシグナルホスト。</param>
        /// <returns>新しく登録されたノードの <see cref="SignalNodeSnapshot"/> の監視可能なシーケンスを返す。</returns>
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
        /// シグナルホストからノード登録解除の通知を監視する。
        /// </summary>
        /// <param name="host">監視するシグナルホスト。</param>
        /// <returns>登録解除されたノード ID の監視可能なシーケンスを返す。</returns>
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
        /// シグナルホストの状態リビジョンの変更を監視する。
        /// </summary>
        /// <param name="host">監視するシグナルホスト。</param>
        /// <param name="replayCurrent">購読時に現在のリビジョンを直ちに発行するかどうか。</param>
        /// <returns>リビジョン番号の監視可能なシーケンスを返す。</returns>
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
        /// シグナルホストの記録状態の変更を監視する。
        /// </summary>
        /// <param name="host">監視するシグナルホスト。</param>
        /// <param name="replayCurrent">購読時に現在の記録状態を直ちに発行するかどうか。</param>
        /// <returns>記録が有効かどうかを示す監視可能なシーケンスを返す。</returns>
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
