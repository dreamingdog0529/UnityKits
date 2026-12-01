#nullable enable
using System;
using UnityEngine;

namespace UnityKits.Time
{
    /// <summary>
    /// ホストが差し替えられるロガーの受け口。既定では Unity のコンソールへ出す。
    /// 出力を差し替えるホストは <see cref="TimeLog.Current"/> に実装を設定する。
    /// </summary>
    public interface ITimeLogger
    {
        void Info(string message);

        void Warning(string message);

        void Error(string message);

        void LogException(Exception exception);
    }

    /// <summary>何も出力しないロガー</summary>
    public sealed class NullTimeLogger : ITimeLogger
    {
        public static readonly NullTimeLogger Instance = new NullTimeLogger();

        private NullTimeLogger() { }

        public void Info(string message) { }

        public void Warning(string message) { }

        public void Error(string message) { }

        public void LogException(Exception exception) { }
    }

    /// <summary>
    /// Time のロガーの差し替え点。既定は Unity のコンソール出力で、
    /// 差し替えなしでも従来どおり出力される。
    /// </summary>
    public static class TimeLog
    {
        private static ITimeLogger _current = new UnityTimeLogger();

        public static ITimeLogger Current
        {
            get => _current;
            set => _current = value ?? throw new ArgumentNullException(nameof(value));
        }

        public static void Info(string message) => _current.Info(message);

        public static void Warning(string message) => _current.Warning(message);

        public static void Error(string message) => _current.Error(message);

        public static void LogException(Exception exception) => _current.LogException(exception);

        private sealed class UnityTimeLogger : ITimeLogger
        {
            public void Info(string message) => Debug.Log(message);

            public void Warning(string message) => Debug.LogWarning(message);

            public void Error(string message) => Debug.LogError(message);

            public void LogException(Exception exception) => Debug.LogException(exception);
        }
    }
}
