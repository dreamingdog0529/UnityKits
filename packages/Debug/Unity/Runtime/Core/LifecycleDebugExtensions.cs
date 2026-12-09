using System;
using System.IO;
using System.Text.Json;
using UnityKits.Debug.Signals;

namespace UnityKits.Lifecycle.Debug
{
    /// <summary>
    /// <see cref="IAppLifecycle"/> を <see cref="SignalHost"/> へ接続するための拡張メソッド群
    /// </summary>
    public static class LifecycleDebugExtensions
    {
        /// <summary>
        /// <see cref="IAppLifecycle"/> のスナップショットセクションと操作コントロール群を <see cref="SignalHost"/> へ登録する拡張メソッド
        /// </summary>
        /// <remarks>
        /// <paramref name="lifecycle"/> が <see cref="AppLifecycle"/> の場合はポーズ・フォーカス切替および低メモリ・終了通知の操作コントロールも登録
        /// <see cref="AppLifecycle"/> 以外の読み取り専用 <see cref="IAppLifecycle"/> 実装ではスナップショットセクションのみ登録
        /// 終了通知コントロール（<c>{controlPrefix}.quit</c>）は不可逆であり、実行後は終了状態へ遷移し元に戻せない点に注意
        /// </remarks>
        /// <param name="lifecycle">接続対象の <see cref="IAppLifecycle"/></param>
        /// <param name="host">登録先の <see cref="SignalHost"/></param>
        /// <param name="sectionName">スナップショットのセクション名</param>
        /// <param name="controlPrefix">コントロール ID の接頭辞</param>
        /// <returns>破棄時にセクションとコントロール群の登録を解除するハンドル</returns>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="lifecycle"/>、<paramref name="host"/>、<paramref name="sectionName"/>、または <paramref name="controlPrefix"/> が <see langword="null"/> の場合
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="sectionName"/> または <paramref name="controlPrefix"/> が空文字または空白のみの場合
        /// </exception>
        public static IDisposable BindDebug(
            this IAppLifecycle lifecycle,
            SignalHost host,
            string sectionName = "lifecycle",
            string controlPrefix = "lifecycle"
        )
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (sectionName is null)
            {
                throw new ArgumentNullException(nameof(sectionName));
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            if (controlPrefix is null)
            {
                throw new ArgumentNullException(nameof(controlPrefix));
            }

            if (string.IsNullOrWhiteSpace(controlPrefix))
            {
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            }

            ISignalNode[] controls = lifecycle is AppLifecycle mutable
                ? new ISignalNode[]
                {
                    SignalNode.Toggle(
                        $"{controlPrefix}.paused",
                        () => mutable.IsPaused,
                        v => mutable.SetPaused(v),
                        label: "Paused"
                    ),
                    SignalNode.Toggle(
                        $"{controlPrefix}.focused",
                        () => mutable.IsFocused,
                        v => mutable.SetFocused(v),
                        label: "Focused"
                    ),
                    SignalNode.Button(
                        $"{controlPrefix}.lowMemory",
                        () => mutable.NotifyLowMemory(),
                        label: "Notify Low Memory",
                        isEnabled: () => !mutable.IsQuitting
                    ),
                    SignalNode.Button(
                        $"{controlPrefix}.quit",
                        () => mutable.NotifyQuitting(),
                        label: "Notify Quitting",
                        isEnabled: () => !mutable.IsQuitting
                    ),
                }
                : Array.Empty<ISignalNode>();

            return host.Register(new LifecycleDebugSection(lifecycle, sectionName), controls);
        }

        private sealed class LifecycleDebugSection : ISignalSection
        {
            private readonly IAppLifecycle _lifecycle;

            public LifecycleDebugSection(IAppLifecycle lifecycle, string name)
            {
                _lifecycle = lifecycle;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                using var stream = new MemoryStream(128);
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteBoolean("isPaused", _lifecycle.IsPaused);
                    writer.WriteBoolean("isFocused", _lifecycle.IsFocused);
                    writer.WriteBoolean("isQuitting", _lifecycle.IsQuitting);
                    writer.WriteBoolean("isActive", _lifecycle.IsActive);
                    writer.WriteEndObject();
                }

                stream.Position = 0;
                using var document = JsonDocument.Parse(stream);
                return document.RootElement.Clone();
            }
        }
    }
}
