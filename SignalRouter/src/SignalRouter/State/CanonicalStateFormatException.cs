using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class CanonicalStateFormatException : Exception
    {
        public CanonicalStateFormatException(string code, int offset, string message)
            : base(message)
        {
            Code = code ?? throw new ArgumentNullException(nameof(code));
            Offset = offset;
        }

        public string Code { get; }

        public int Offset { get; }
    }
}
