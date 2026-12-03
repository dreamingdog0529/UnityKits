using System;

namespace UnityKits.SignalRouter.Codec.Shared
{
    internal sealed class CodecFormatException : Exception
    {
        internal CodecFormatException(string code, int position, string message)
            : base(message)
        {
            Code = code;
            Position = position;
        }

        internal string Code { get; }

        internal int Position { get; }
    }
}
