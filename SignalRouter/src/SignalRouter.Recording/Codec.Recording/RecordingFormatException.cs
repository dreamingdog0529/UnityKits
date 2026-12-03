using System;

namespace UnityKits.SignalRouter.Codec.Recording
{
    public sealed class RecordingFormatException : Exception
    {
        public RecordingFormatException(string code, int position, string message)
            : base(message)
        {
            Code = code;
            Position = position;
        }

        public string Code { get; }

        public int Position { get; }
    }
}
