using System;

namespace EaseChain
{
    /// <summary>
    /// ホストが差し替えられるロガーの受け口。EaseChain は既定では何も出力しない。
    /// 出力したいホストは <see cref="EaseChainLog.Current"/> に実装を設定する。
    /// </summary>
    public interface IEaseChainLogger
    {
        void Info(string message);

        void Warning(string message);

        void Error(string message);

        void LogException(Exception exception);
    }

    /// <summary>何も出力しないロガー。<see cref="EaseChainLog"/> の既定値。</summary>
    public sealed class NullEaseChainLogger : IEaseChainLogger
    {
        public static readonly NullEaseChainLogger Instance = new NullEaseChainLogger();

        private NullEaseChainLogger() { }

        public void Info(string message) { }

        public void Warning(string message) { }

        public void Error(string message) { }

        public void LogException(Exception exception) { }
    }

    /// <summary>
    /// EaseChain 全体のロガーの差し替え点。既定は <see cref="NullEaseChainLogger"/> で、
    /// ロガーが設定されていない経路では割り当ては発生しない。
    /// </summary>
    public static class EaseChainLog
    {
        private static IEaseChainLogger _current = NullEaseChainLogger.Instance;

        public static IEaseChainLogger Current
        {
            get => _current;
            set => _current = value ?? throw new ArgumentNullException(nameof(value));
        }

        public static void Info(string message) => _current.Info(message);

        public static void Warning(string message) => _current.Warning(message);

        public static void Error(string message) => _current.Error(message);

        public static void LogException(Exception exception) => _current.LogException(exception);
    }
}
