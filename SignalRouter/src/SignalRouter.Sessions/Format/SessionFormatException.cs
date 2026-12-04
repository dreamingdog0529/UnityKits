using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions
{
    public sealed class SessionFormatException : Exception
    {
        public SessionFormatException(string code, int position, string message)
            : base(message)
        {
            Code = code;
            Position = position;
        }

        public string Code { get; }

        public int Position { get; }
    }
}
