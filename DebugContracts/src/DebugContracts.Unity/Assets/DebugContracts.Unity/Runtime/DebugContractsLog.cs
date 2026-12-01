#nullable enable
using System;
using UnityEngine;

namespace DebugContracts
{
    /// <summary>
    /// ホストが差し替えられるロガーの受け口。既定では Unity のコンソールへ出す。
    /// 出力を差し替えるホストは <see cref="DebugContractsLog.Current"/> に実装を設定する。
    /// </summary>
    public interface IDebugContractsLogger
    {
        void Info(string message);

        void Warning(string message);

        void Error(string message);

        void LogException(Exception exception);
    }

    /// <summary>何も出力しないロガー</summary>
    public sealed class NullDebugContractsLogger : IDebugContractsLogger
    {
        public static readonly NullDebugContractsLogger Instance = new NullDebugContractsLogger();

        private NullDebugContractsLogger() { }

        public void Info(string message) { }

        public void Warning(string message) { }

        public void Error(string message) { }

        public void LogException(Exception exception) { }
    }

    /// <summary>
    /// DebugContracts のロガーの差し替え点。既定は Unity のコンソール出力で、
    /// 差し替えなしでも従来どおり出力される。
    /// </summary>
    public static class DebugContractsLog
    {
        private static IDebugContractsLogger _current = new UnityDebugContractsLogger();

        public static IDebugContractsLogger Current
        {
            get => _current;
            set => _current = value ?? throw new ArgumentNullException(nameof(value));
        }

        public static void Info(string message) => _current.Info(message);

        public static void Warning(string message) => _current.Warning(message);

        public static void Error(string message) => _current.Error(message);

        public static void LogException(Exception exception) => _current.LogException(exception);

        private sealed class UnityDebugContractsLogger : IDebugContractsLogger
        {
            public void Info(string message) => Debug.Log(message);

            public void Warning(string message) => Debug.LogWarning(message);

            public void Error(string message) => Debug.LogError(message);

            public void LogException(Exception exception) => Debug.LogException(exception);
        }
    }
}
