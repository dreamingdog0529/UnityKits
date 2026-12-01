using System;

namespace SignalRouter.Kernel
{
    /// <summary>
    /// ホストが差し替えられるロガーの受け口。カーネルの失敗はプロトコルのイベントと
    /// 終端として表に出るのが本筋で、既定では何も出力しない。ここは、カーネル内部で
    /// 例外そのものが握り潰される箇所を、ホストへも知らせるための窓口。
    /// </summary>
    public interface IKernelLogger
    {
        void Info(string message);

        void Warning(string message);

        void Error(string message);

        void LogException(Exception exception);
    }

    /// <summary>何も出力しないロガー。<see cref="KernelOptions.Logger"/> の既定値。</summary>
    public sealed class NullKernelLogger : IKernelLogger
    {
        public static readonly NullKernelLogger Instance = new NullKernelLogger();

        private NullKernelLogger() { }

        public void Info(string message) { }

        public void Warning(string message) { }

        public void Error(string message) { }

        public void LogException(Exception exception) { }
    }
}
